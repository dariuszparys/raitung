using System.Globalization;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Cii;

/// <summary>Formatting and parsing of CII values.</summary>
internal static class CiiFormat
{
    public const string DateFormatCode = "102";

    public const string NonVatTaxList = "5153";

    private const string DatePattern = "yyyyMMdd";

    /// <summary>An amount: at least two decimals, never a negative zero.</summary>
    public static string Amount(decimal value)
    {
        value = WithoutNegativeZero(value);
        if (value.Scale < 2)
        {
            value += 0.00m;
        }

        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A quantity, price or percentage: exactly as given, never a negative zero.</summary>
    public static string Decimal(decimal value) => WithoutNegativeZero(value).ToString(CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString(DatePattern, CultureInfo.InvariantCulture);

    public static bool TryParseDate(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text.Trim(), DatePattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>
    /// Tells whether a line's VAT exemption reason (BT-X-96, BT-X-97) belongs to the profile. EXTENDED defines it, and the
    /// D16B schema and rules of XRechnung permit it. The other Factur-X profiles mark it as not used.
    /// </summary>
    public static bool CarriesLineExemption(string? specificationIdentifier) =>
        InvoiceProfiles.Extended.Matches(specificationIdentifier) || XRechnungInvoice.IsXRechnung(specificationIdentifier);

    private static decimal WithoutNegativeZero(decimal value) =>
        value == 0m ? new decimal(0, 0, 0, isNegative: false, value.Scale) : value;
}
