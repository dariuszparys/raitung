using Raitung.CodeLists;

namespace Raitung.Calculation;

/// <summary>A contradiction between supplied VAT amounts, independent of the XML validation verdict.</summary>
public enum VatConsistencyKind
{
    /// <summary>A positive rate (BT-119) accompanies taxable and tax amounts (BT-116 and BT-117) of opposite sign.</summary>
    OppositeTaxSign,

    /// <summary>Gross (BT-112) equals net (BT-109) despite a nonzero declared VAT total (BT-110).</summary>
    VatOmittedFromGross,
}

/// <summary>One contradiction with references to the original model values. It has no published rule ID or severity.</summary>
/// <param name="Kind">The relationship to inspect.</param>
/// <param name="Field">The affected amount, BT-117 or BT-112.</param>
/// <param name="Inputs">The two related fields, BT-116 and BT-119 or BT-109 and BT-110.</param>
/// <param name="BreakdownIndex">Zero-based BG-23 occurrence for a group finding, or null for a document finding.</param>
public sealed record VatConsistencyFinding(
    VatConsistencyKind Kind, InvoiceField Field, ValueList<InvoiceField> Inputs, int? BreakdownIndex);

/// <summary>Supplementary arithmetic checks on stored VAT figures, including on invoices that pass validation.</summary>
public static class VatConsistency
{
    /// <summary>Checks VAT signs per breakdown, then whether gross omits the declared VAT total.</summary>
    /// <param name="invoice">The supplied invoice, before recalculation.</param>
    /// <returns>Contradictions in occurrence order. Missing amounts or rates do not establish a contradiction.</returns>
    /// <remarks>
    /// Checks signs for positive-rate S, L and M groups without choosing a VAT rounding method.
    /// No amount is changed. Empty findings do not establish that the amounts or XML are correct.
    /// </remarks>
    public static ValueList<VatConsistencyFinding> Check(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var findings = new List<VatConsistencyFinding>();
        for (var index = 0; index < invoice.VatBreakdown.Count; index++)
        {
            var group = invoice.VatBreakdown[index];
            if (group.Rate is > 0m && VatCategories.IsSplitByRate(group.CategoryCode)
                && (group.TaxableAmount, group.TaxAmount) is (> 0m, < 0m) or (< 0m, > 0m))
            {
                var path = FormattableString.Invariant($"VatBreakdown[{index}].");
                findings.Add(new VatConsistencyFinding(
                    VatConsistencyKind.OppositeTaxSign, new(path + "TaxAmount", "BT-117"),
                    [new(path + "TaxableAmount", "BT-116"), new(path + "Rate", "BT-119")], index));
            }
        }

        var totals = invoice.Totals;
        if (totals.VatTotal is not null and not 0m && totals.TaxInclusiveTotal == totals.TaxExclusiveTotal)
        {
            findings.Add(new VatConsistencyFinding(
                VatConsistencyKind.VatOmittedFromGross, new("Totals.TaxInclusiveTotal", "BT-112"),
                [new("Totals.TaxExclusiveTotal", "BT-109"), new("Totals.VatTotal", "BT-110")], null));
        }

        return findings.ToValueList();
    }
}
