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
/// </para>
/// <para>
/// The verifier computes in <see cref="decimal"/>. The official rules sum some values as <c>xs:double</c>
/// (BR-CO-10, BR-CO-11, BR-CO-12, BR-CO-14), so for amounts with more than two decimals, which violate the BR-DEC
/// rules anyway, the verdicts may differ. Milestone M3 compares this class with the Schematron engine.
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
            var lineSum = Amounts.RoundAsSchematron(invoice.Lines.Sum(line => line.NetAmount));
            Check(issues, "BR-CO-10", totals.LineNetTotal == lineSum, "Sum of invoice line net amounts (BT-106)", lineSum, totals.LineNetTotal);
        }

        // BR-CO-11: Sum of allowances on document level (BT-107) = Σ Document level allowance amount (BT-92).
        CheckSum(issues, "BR-CO-11", "Sum of allowances on document level (BT-107)", totals.AllowanceTotal, invoice.Allowances);

        // BR-CO-12: Sum of charges on document level (BT-108) = Σ Document level charge amount (BT-99).
        CheckSum(issues, "BR-CO-12", "Sum of charges on document level (BT-108)", totals.ChargeTotal, invoice.Charges);

        // BR-CO-13: Invoice total amount without VAT (BT-109) = BT-106 - BT-107 + BT-108.
        if (totals.LineNetTotal is { } lineNetTotal && !minimum)
        {
            var taxExclusive = Amounts.RoundAsSchematron(lineNetTotal - (totals.AllowanceTotal ?? 0m) + (totals.ChargeTotal ?? 0m));
            Check(issues, "BR-CO-13", totals.TaxExclusiveTotal == taxExclusive, "Invoice total amount without VAT (BT-109)", taxExclusive, totals.TaxExclusiveTotal);
        }

        // BR-CO-14: Invoice total VAT amount (BT-110) = Σ VAT category tax amount (BT-117).
        if (!minimum && totals.VatTotal is { } vatTotal)
        {
            var vatSum = Amounts.RoundAsSchematron(invoice.VatBreakdown.Sum(entry => entry.TaxAmount ?? 0m));
            Check(issues, "BR-CO-14", vatTotal == vatSum, "Invoice total VAT amount (BT-110)", vatSum, vatTotal);
        }

        // BR-CO-15: Invoice total amount with VAT (BT-112) = BT-109 + BT-110.
        var taxInclusive = Amounts.RoundAsSchematron(totals.TaxExclusiveTotal + (totals.VatTotal ?? 0m));
        var br15 = (totals.VatTotal is not null && totals.TaxInclusiveTotal == taxInclusive)
            || totals.TaxInclusiveTotal == totals.TaxExclusiveTotal;
        Check(issues, "BR-CO-15", br15, "Invoice total amount with VAT (BT-112)", taxInclusive, totals.TaxInclusiveTotal);

        var outstanding = totals.TaxInclusiveTotal - (totals.PrepaidAmount ?? 0m);
        var rounding = totals.RoundingAmount ?? 0m;
        const string AmountDueTerm = "Amount due for payment (BT-115)";
        if (invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
        {
            // BR-DEX-09 compares both sides before BT-114, rounded to cents.
            var expected = Amounts.RoundAsSchematron(outstanding + invoice.ThirdPartyPayments.Sum(payment => payment.Amount ?? 0m));
            var actual = Amounts.RoundAsSchematron(totals.AmountDue - rounding);
            Check(issues, "BR-DEX-09", actual == expected, AmountDueTerm, expected + rounding, totals.AmountDue);
        }
        else
        {
            var amountDue = outstanding + rounding;
            Check(issues, "BR-CO-16", totals.AmountDue == amountDue, AmountDueTerm, amountDue, totals.AmountDue);
        }

        // BR-CO-17: VAT category tax amount (BT-117) = BT-116 × (BT-119 / 100), rounded to two decimals.
        foreach (var entry in invoice.VatBreakdown)
        {
            if (entry.TaxAmount is not { } tax)
            {
                continue;
            }

            bool holds;
            decimal expected;
            if (entry.Rate is { } rate && Amounts.XPathRound(rate) != 0m)
            {
                expected = Amounts.RoundAsSchematron(Math.Abs(entry.TaxableAmount ?? 0m) * (rate / 100m));
                holds = Math.Abs(tax) - 1m <= expected && Math.Abs(tax) + 1m >= expected;
            }
            else
            {
                expected = 0m;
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
        ValueList<DocumentAllowanceCharge> items)
    {
        if (items.Count == 0 && total is null)
        {
            return;
        }

        var sum = Amounts.RoundAsSchematron(items.Sum(item => item.Amount));
        Check(issues, ruleId, total == sum, term, sum, total);
    }

    private static void Check(List<ValidationIssue> issues, string ruleId, bool holds, string term, decimal expected, decimal? actual)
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
            Message = $"{term} is {Format(actual)}, expected {Format(expected)}.",
        });
    }

    private static string Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "missing";
}
