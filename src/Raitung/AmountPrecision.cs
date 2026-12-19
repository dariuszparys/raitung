using System.Runtime.CompilerServices;
using Raitung.CodeLists;

namespace Raitung;

/// <summary>An amount whose precision exceeds a rule of the target binding.</summary>
public sealed record AmountPrecisionFinding
{
    internal AmountPrecisionFinding(InvoiceField field, decimal value, ValueList<string> ruleIds)
    {
        Field = field;
        Value = value;
        EmittedDecimalPlaces = value.Scale;
        RuleIds = ruleIds;
    }

    /// <summary>The affected property, including its zero-based occurrence and business term.</summary>
    public InvoiceField Field { get; }

    /// <summary>The supplied value, including its decimal scale. Treat it as invoice data.</summary>
    public decimal Value { get; }

    /// <summary>Number of fractional digits the writer emits, including trailing zeros.</summary>
    public int EmittedDecimalPlaces { get; }

    /// <summary>Maximum number of decimal places for the amount under these rules.</summary>
    public int AllowedDecimalPlaces { get; } = AmountPrecision.Limit;

    /// <summary>Applicable EN 16931 or UBL data type rule identifiers.</summary>
    public ValueList<string> RuleIds { get; }

    /// <summary>Describes the occurrence and rules without printing the supplied amount.</summary>
    public override string ToString() => FormattableString.Invariant($"{Field.Path} ({Field.Term}) {EmittedDecimalPlaces} decimal places, limit {AllowedDecimalPlaces} {RuleIds}");
}

/// <summary>Checks stored amounts for excess precision without changing the model, writing XML or validating it.</summary>
/// <remarks>
/// Checks totals, VAT breakdowns, line net amounts and allowance and charge amounts and bases.
/// Quantities, prices, price discounts, percentages and Factur-X extension amounts are outside these rules.
/// A result assumes the writer can emit the field. Check export restrictions and validate the XML separately.
/// </remarks>
public static class AmountPrecision
{
    internal const int Limit = 2;

    /// <summary>Checks the CII decimal rules for the profile in BT-24.</summary>
    /// <param name="invoice">The model to write.</param>
    /// <returns>Amount findings in model traversal order.</returns>
    /// <remarks>
    /// Factur-X 1.09.2 and 1.10 use the same decimal rules. MINIMUM checks BT-109, 110, 112 and 115 only.
    /// BASIC WL excludes lines. Other identifiers use the EN 16931 terms. BT-110 and BT-111 are checked
    /// numerically, independently of other currencies. Remaining rules count fractional digits.
    /// </remarks>
    public static ValueList<AmountPrecisionFinding> CheckCii(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new Checker(ubl: false).Check(invoice);
    }

    /// <summary>Checks EN 16931 UBL Invoice and CreditNote amounts including trailing zeros.</summary>
    /// <param name="invoice">The model to write.</param>
    /// <returns>Amount findings in model traversal order.</returns>
    /// <remarks>Includes UBL-DT-01 for XRechnung extension sub-lines and third party payments.</remarks>
    /// <exception cref="InvalidOperationException">The line hierarchy exceeds 256 levels or the available stack.</exception>
    public static ValueList<AmountPrecisionFinding> CheckUbl(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new Checker(ubl: true).Check(invoice);
    }

    private sealed class Checker(bool ubl)
    {
        private const string DataTypeRule = "UBL-DT-01";
        private readonly List<AmountPrecisionFinding> _findings = [];

        public ValueList<AmountPrecisionFinding> Check(Invoice invoice)
        {
            var minimum = !ubl && InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier);
            var totals = invoice.Totals;
            if (!minimum)
            {
                for (var i = 0; i < invoice.Allowances.Count; i++)
                {
                    var item = invoice.Allowances[i];
                    var path = At("Allowances", i);
                    Amount(item.Amount, path + ".Amount", "BT-92", "BR-DEC-01");
                    Amount(item.BaseAmount, path + ".BaseAmount", "BT-93", "BR-DEC-02");
                }

                for (var i = 0; i < invoice.Charges.Count; i++)
                {
                    var item = invoice.Charges[i];
                    var path = At("Charges", i);
                    Amount(item.Amount, path + ".Amount", "BT-99", "BR-DEC-05");
                    Amount(item.BaseAmount, path + ".BaseAmount", "BT-100", "BR-DEC-06");
                }

                Amount(totals.LineNetTotal, "Totals.LineNetTotal", "BT-106", "BR-DEC-09");
                Amount(totals.AllowanceTotal, "Totals.AllowanceTotal", "BT-107", "BR-DEC-10");
                Amount(totals.ChargeTotal, "Totals.ChargeTotal", "BT-108", "BR-DEC-11");
            }

            Amount(totals.TaxExclusiveTotal, "Totals.TaxExclusiveTotal", "BT-109", "BR-DEC-12");
            VatTotal(totals.VatTotal, "Totals.VatTotal", "BT-110", "BR-DEC-13");
            Amount(totals.TaxInclusiveTotal, "Totals.TaxInclusiveTotal", "BT-112", "BR-DEC-14");
            if (!minimum)
            {
                VatTotal(totals.VatTotalInAccountingCurrency, "Totals.VatTotalInAccountingCurrency", "BT-111", "BR-DEC-15");
                Amount(totals.PrepaidAmount, "Totals.PrepaidAmount", "BT-113", "BR-DEC-16");
                Amount(totals.RoundingAmount, "Totals.RoundingAmount", "BT-114", "BR-DEC-17");
            }

            Amount(totals.AmountDue, "Totals.AmountDue", "BT-115", "BR-DEC-18");
            if (minimum)
            {
                return _findings.ToValueList();
            }

            for (var i = 0; i < invoice.VatBreakdown.Count; i++)
            {
                var item = invoice.VatBreakdown[i];
                var path = At("VatBreakdown", i);
                Amount(item.TaxableAmount, path + ".TaxableAmount", "BT-116", "BR-DEC-19");
                Amount(item.TaxAmount, path + ".TaxAmount", "BT-117", "BR-DEC-20");
            }

            if (ubl || !InvoiceProfiles.BasicWl.Matches(invoice.SpecificationIdentifier))
            {
                for (var i = 0; i < invoice.Lines.Count; i++)
                {
                    Line(invoice.Lines[i], At("Lines", i), 1);
                }
            }

            if (ubl)
            {
                for (var i = 0; i < invoice.ThirdPartyPayments.Count; i++)
                {
                    Amount(invoice.ThirdPartyPayments[i].Amount, At("ThirdPartyPayments", i) + ".Amount", "BT-DEX-002", null);
                }
            }

            return _findings.ToValueList();
        }

        private void Line(InvoiceLineBase line, string path, int depth)
        {
            // CEN's line rules address the top-level line elements. UBL-DT-01 also reaches SubInvoiceLine.
            Amount(line.NetAmount, path + ".NetAmount", "BT-131", depth == 1 ? "BR-DEC-23" : null);
            for (var i = 0; i < line.Allowances.Count; i++)
            {
                var item = line.Allowances[i];
                var prefix = At(path + ".Allowances", i);
                Amount(item.Amount, prefix + ".Amount", "BT-136", depth == 1 ? "BR-DEC-24" : null);
                Amount(item.BaseAmount, prefix + ".BaseAmount", "BT-137", depth == 1 ? "BR-DEC-25" : null);
            }

            for (var i = 0; i < line.Charges.Count; i++)
            {
                var item = line.Charges[i];
                var prefix = At(path + ".Charges", i);
                Amount(item.Amount, prefix + ".Amount", "BT-141", depth == 1 ? "BR-DEC-27" : null);
                Amount(item.BaseAmount, prefix + ".BaseAmount", "BT-142", depth == 1 ? "BR-DEC-28" : null);
            }

            if (ubl && line.SubLines.Count > 0)
            {
                if (depth >= 256 || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                {
                    throw new InvalidOperationException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to check amount precision.");
                }

                for (var i = 0; i < line.SubLines.Count; i++)
                {
                    Line(line.SubLines[i], At(path + ".SubLines", i), depth + 1);
                }
            }
        }

        private static string At(string path, int index) => FormattableString.Invariant($"{path}[{index}]");

        private void VatTotal(decimal? value, string path, string term, string rule)
        {
            // CII evaluates VAT totals numerically. CEN 1.3.16 UBL reports the lexical excess via UBL-DT-01.
            if (value is { } amount && (ubl || amount % 0.01m != 0m))
            {
                Amount(amount, path, term, ubl ? null : rule);
            }
        }

        private void Amount(decimal? value, string path, string term, string? rule)
        {
            // Both Amount formatters preserve all fractional digits beyond the two-place minimum.
            if (value is not { Scale: > Limit } amount)
            {
                return;
            }

            ValueList<string> rules = rule is null ? [DataTypeRule] : ubl ? [rule, DataTypeRule] : [rule];
            _findings.Add(new(new(path, term), amount, rules));
        }
    }
}
