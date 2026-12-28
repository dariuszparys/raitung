using Raitung.CodeLists;

namespace Raitung;

/// <summary>The values that every billed line needs. A heading or information line of Factur-X EXTENDED can leave them out.</summary>
internal static class LineOmissions
{
    /// <summary>Whether the subtype (BT-X-8) lets a line leave out values. The FeRD rules require them only on a detail line.</summary>
    public static bool Permitted(string? subtype) => subtype is LineSubtypeCodes.Group or LineSubtypeCodes.Information;

    /// <summary>Whether the line has VAT information (BG-30). It can have a rate or a reason without a category.</summary>
    public static bool HasVat(this InvoiceLine line) => !string.IsNullOrWhiteSpace(line.VatCategoryCode)
        || line.VatRate is not null || line.VatExemptionReason is not null || line.VatExemptionReasonCode is not null;

    /// <summary>The billed lines whose net amount (BT-131) is missing.</summary>
    public static IEnumerable<InvoiceLine> WithoutNetAmount(Invoice invoice) =>
        invoice.Lines.Where(line => line.NetAmount is null && !Permitted(line.SubtypeCode));

    /// <summary>The values that are missing. A blank category is none. Paths are relative to the line.</summary>
    public static IEnumerable<(string Path, string Term)> Missing(InvoiceLine line)
    {
        if (line.Quantity is null)
        {
            yield return ("Quantity", "BT-129");
        }

        if (line.Price.NetPrice is null)
        {
            yield return ("Price.NetPrice", "BT-146");
        }

        if (line.NetAmount is null)
        {
            yield return ("NetAmount", "BT-131");
        }

        if (string.IsNullOrWhiteSpace(line.VatCategoryCode))
        {
            yield return ("VatCategoryCode", "BT-151");
        }
    }

    /// <summary>What keeps the CII writer from leaving out the values. Paths are relative to the line.</summary>
    public static IEnumerable<(string Path, string Term, string Reason)> Problems(InvoiceLine line)
    {
        if (!Permitted(line.SubtypeCode))
        {
            foreach (var (path, term) in Missing(line))
            {
                yield return (path, term, path == "NetAmount"
                    ? "The line has no net amount. Set it, or use InvoiceCalculator for a profile with invoice lines."
                    : "Only a GROUP or INFORMATION line can leave out this value.");
            }
        }

        if (line.Quantity is null && line.UnitCode is not null)
        {
            yield return ("UnitCode", "BT-130", "A quantity unit requires a quantity.");
        }

        if (line.Price is { NetPrice: null } price)
        {
            if (price.NetPriceVat is not null)
            {
                yield return ("Price.NetPriceVat", "BG-X-4", "The VAT of the net price requires the net price.");
            }

            if (price.GrossPrice is null && price.BaseQuantity is not null)
            {
                yield return ("Price.BaseQuantity", "BT-149", "A price base quantity requires a price.");
            }
        }
    }
}
