using Raitung.CodeLists;

namespace Raitung;

/// <summary>
/// The values that a heading or information line of Factur-X EXTENDED leaves out. A detail line always has them.
/// See <see cref="InvoiceLine.OmittedValues"/>.
/// </summary>
[Flags]
public enum OmittedLineValues
{
    /// <summary>The line has every value.</summary>
    None = 0,

    /// <summary>BT-129 Invoiced quantity, with its unit (BT-130).</summary>
    Quantity = 1,

    /// <summary>BT-146 Item net price.</summary>
    NetPrice = 2,

    /// <summary>BT-131 Invoice line net amount.</summary>
    NetAmount = 4,

    /// <summary>
    /// BT-151 Invoiced item VAT category. Without a rate and an exemption reason too, the line has no VAT information
    /// (BG-30) at all.
    /// </summary>
    VatCategory = 8,
}

internal static class LineOmissions
{
    private const OmittedLineValues All =
        OmittedLineValues.Quantity | OmittedLineValues.NetPrice | OmittedLineValues.NetAmount | OmittedLineValues.VatCategory;

    public static bool Omits(this InvoiceLine line, OmittedLineValues value) => (line.OmittedValues & value) != 0;

    /// <summary>Whether the subtype (BT-X-8) lets a line leave out values. The FeRD rules require them only on a detail line.</summary>
    public static bool Permitted(string? subtype) => subtype is LineSubtypeCodes.Group or LineSubtypeCodes.Information;

    /// <summary>Whether the line has VAT information (BG-30). It can have a rate or a reason without a category.</summary>
    public static bool HasVat(this InvoiceLine line) => !line.Omits(OmittedLineValues.VatCategory)
        || line.VatRate is not null || line.VatExemptionReason is not null || line.VatExemptionReasonCode is not null;

    /// <summary>What keeps a writer from leaving out the values. Paths are relative to the line.</summary>
    public static IEnumerable<(string Path, string Term, string Reason)> Problems(InvoiceLine line)
    {
        if (line.OmittedValues == OmittedLineValues.None)
        {
            yield break;
        }

        if (!Permitted(line.SubtypeCode) || (line.OmittedValues & ~All) != 0)
        {
            yield return ("OmittedValues", "BT-X-8", "Only a GROUP or INFORMATION line can leave out values.");
        }

        const string reason = "The line has a value that OmittedValues marks as left out. Clear the mark or the value.";
        if (line.Omits(OmittedLineValues.Quantity) && (line.Quantity != 0m || line.UnitCode is not null))
        {
            yield return line.Quantity != 0m ? ("Quantity", "BT-129", reason) : ("UnitCode", "BT-130", reason);
        }

        var price = line.Price;
        if (line.Omits(OmittedLineValues.NetPrice))
        {
            if (price.NetPrice != 0m)
            {
                yield return ("Price.NetPrice", "BT-146", reason);
            }

            if (price.NetPriceVat is not null)
            {
                yield return ("Price.NetPriceVat", "BG-X-4", reason);
            }

            if (price.GrossPrice is null && price.BaseQuantity is not null)
            {
                yield return ("Price.BaseQuantity", "BT-149", "The price base has no price. Clear the mark or the base.");
            }
        }

        if (line.Omits(OmittedLineValues.NetAmount) && line.NetAmount != 0m)
        {
            yield return ("NetAmount", "BT-131", reason);
        }

        if (line.Omits(OmittedLineValues.VatCategory) && line.VatCategoryCode.Length != 0)
        {
            yield return ("VatCategoryCode", "BT-151", reason);
        }
    }
}
