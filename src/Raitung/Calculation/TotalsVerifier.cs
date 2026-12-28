using System.Globalization;
using Raitung.XRechnung;

namespace Raitung.Calculation;

/// <summary>
/// Checks the document totals and the VAT breakdown of an invoice against the EN 16931 rules BR-CO-10 to BR-CO-17.
/// For Factur-X BASIC WL it skips BR-CO-10 and uses the declared line total (BT-106) in BR-CO-13.
/// For the XRechnung extension it checks the amount due against BR-DEX-09.
/// </summary>
/// <remarks>
/// <para>
/// Each check reproduces the condition of the official Schematron rule (Factur-X 1.09.2, EN 16931 profile) on the
/// model, including its tolerances: XPath <c>round</c> (halves towards positive infinity), the tolerance of one unit
/// in BR-CO-17, and the alternative in BR-CO-15 that accepts a grand total equal to the total without VAT.
/// Neither exception masks an expected amount that cannot be represented exactly in the model.
/// </para>
/// <para>
/// The verifier sums decimal inputs exactly. Official rules that sum values as <c>xs:double</c>
/// (BR-CO-10, BR-CO-11, BR-CO-12, BR-CO-14) can give different verdicts for very large or sub-cent amounts.
/// </para>
/// <para>
/// Line allowances and charges (BT-136, BT-141) are not part of these rules. The preview of a writer names one without an amount.
/// </para>
/// </remarks>
public static class TotalsVerifier
{
    /// <summary>Checks BR-CO-10 to BR-CO-17, using BR-DEX-09 for the amount due on an XRechnung extension invoice.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The violations, as business-rule errors; empty when all rules hold.</returns>
    public static ValueList<ValidationIssue> Verify(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var issues = new List<ValidationIssue>();
        var totals = invoice.Totals;
        var minimum = CodeLists.InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier);

        // BR-CO-10: Sum of Invoice line net amount (BT-106) = Σ Invoice line net amount (BT-131).
        if (!minimum && !CodeLists.InvoiceProfiles.BasicWl.Matches(invoice.SpecificationIdentifier))
        {
            var complete = true;
            foreach (var line in LineOmissions.WithoutNetAmount(invoice))
            {
                complete = false;
                issues.Add(new ValidationIssue
                {
                    Kind = IssueKind.BusinessRule,
                    Severity = IssueSeverity.Error,
                    RuleId = "BR-CO-10",
                    Message = $"Line '{line.Id}' has no net amount (BT-131), so its share of BT-106 is unknown.",
                });
            }

            if (complete)
            {
                // Only a heading is left without an amount here. It adds nothing.
                var lineSum = AmountSum.Sum(invoice.Lines, line => line.NetAmount ?? 0m).RoundAsSchematron();
                Check(issues, "BR-CO-10", lineSum.Matches(totals.LineNetTotal), "Sum of invoice line net amounts (BT-106)", lineSum, totals.LineNetTotal);
            }
        }

        // BR-CO-11: Sum of allowances on document level (BT-107) = Σ Document level allowance amount (BT-92).
        CheckSum(issues, "BR-CO-11", "Sum of allowances on document level (BT-107)", totals.AllowanceTotal, invoice.Allowances, charge: false);

        // BR-CO-12: Sum of charges on document level (BT-108) = Σ Document level charge amount (BT-99).
        CheckSum(issues, "BR-CO-12", "Sum of charges on document level (BT-108)", totals.ChargeTotal, invoice.Charges, charge: true);

        // BR-CO-13: Invoice total amount without VAT (BT-109) = BT-106 - BT-107 + BT-108.
        if (totals.LineNetTotal is { } lineNetTotal && !minimum)
        {
            var taxExclusive = (new AmountSum(lineNetTotal) - (totals.AllowanceTotal ?? 0m) + (totals.ChargeTotal ?? 0m)).RoundAsSchematron();
            Check(issues, "BR-CO-13", taxExclusive.Matches(totals.TaxExclusiveTotal), "Invoice total amount without VAT (BT-109)", taxExclusive, totals.TaxExclusiveTotal);
        }

        // BR-CO-14: Invoice total VAT amount (BT-110) = Σ VAT category tax amount (BT-117).
        if (!minimum && totals.VatTotal is { } vatTotal)
        {
            var vatSum = AmountSum.Sum(invoice.VatBreakdown, entry => entry.TaxAmount ?? 0m).RoundAsSchematron();
            Check(issues, "BR-CO-14", vatSum.Matches(vatTotal), "Invoice total VAT amount (BT-110)", vatSum, vatTotal);
        }

        // BR-CO-15: Invoice total amount with VAT (BT-112) = BT-109 + BT-110.
        var taxInclusive = (new AmountSum(totals.TaxExclusiveTotal) + (totals.VatTotal ?? 0m)).RoundAsSchematron();
        var br15 = (totals.VatTotal is not null && taxInclusive.Matches(totals.TaxInclusiveTotal))
            || (totals.TaxInclusiveTotal == totals.TaxExclusiveTotal && taxInclusive.FitsDecimal);
        Check(issues, "BR-CO-15", br15, "Invoice total amount with VAT (BT-112)", taxInclusive, totals.TaxInclusiveTotal);

        var outstanding = new AmountSum(totals.TaxInclusiveTotal) - (totals.PrepaidAmount ?? 0m);
        var rounding = totals.RoundingAmount ?? 0m;
        const string AmountDueTerm = "Amount due for payment (BT-115)";
        if (invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
        {
            // BR-DEX-09 compares both sides before BT-114, rounded to cents.
            outstanding += AmountSum.Sum(invoice.ThirdPartyPayments, payment => payment.Amount ?? 0m);
            var expected = outstanding.RoundAsSchematron();
            var actual = (new AmountSum(totals.AmountDue) - rounding).RoundAsSchematron();
            Check(issues, "BR-DEX-09", actual.Matches(expected), AmountDueTerm, expected + rounding, totals.AmountDue);
        }
        else
        {
            var amountDue = outstanding + rounding;
            Check(issues, "BR-CO-16", amountDue.Matches(totals.AmountDue), AmountDueTerm, amountDue, totals.AmountDue);
        }

        // BR-CO-17: VAT category tax amount (BT-117) = BT-116 × (BT-119 / 100), rounded to two decimals.
        foreach (var entry in invoice.VatBreakdown)
        {
            if (entry.TaxAmount is not { } tax)
            {
                continue;
            }

            bool holds;
            AmountSum expected;
            if (entry.Rate is { } rate && Amounts.XPathRound(rate) != 0m)
            {
                expected = PriceMath.CentProduct(Math.Abs(entry.TaxableAmount ?? 0m), rate, new AmountSum(100m), tiesToPositive: true);
                holds = expected.Matches(Math.Abs(tax), toleranceCents: 100);
            }
            else
            {
                expected = new AmountSum();
                holds = Amounts.XPathRound(tax) == 0m;
            }

            Check(issues, "BR-CO-17", holds, $"VAT category tax amount (BT-117) of category {entry.CategoryCode} at {Format(entry.Rate)} %", expected, tax);
        }

        return issues.ToValueList();
    }

    private static void CheckSum(
        List<ValidationIssue> issues,
        string ruleId,
        string term,
        decimal? total,
        ValueList<DocumentAllowanceCharge> items,
        bool charge)
    {
        if (items.Count == 0 && total is null)
        {
            return;
        }

        if (items.Any(item => item.Amount is null))
        {
            issues.Add(new ValidationIssue
            {
                Kind = IssueKind.BusinessRule,
                Severity = IssueSeverity.Error,
                RuleId = ruleId,
                Message = $"{(charge ? "A charge" : "An allowance")} has no amount ({AdjustmentAmounts.DocumentTerm(charge)}), so the {term[..1].ToLowerInvariant()}{term[1..]} is unknown.",
            });
            return;
        }

        var sum = AmountSum.Sum(items, item => item.Amount!.Value).RoundAsSchematron();
        Check(issues, ruleId, sum.Matches(total), term, sum, total);
    }

    private static void Check(List<ValidationIssue> issues, string ruleId, bool holds, string term, AmountSum expected, decimal? actual)
    {
        if (holds)
        {
            return;
        }

        issues.Add(new ValidationIssue
        {
            Kind = IssueKind.BusinessRule,
            Severity = IssueSeverity.Error,
            RuleId = ruleId,
            Message = $"{term} is {Format(actual)}, expected {expected}.",
        });
    }

    private static string Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "missing";
}
