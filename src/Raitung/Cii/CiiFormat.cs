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
    /// Parses a date with a time in one of the UNTDID 2379 formats 203, 204, 205 and 208. The date is the one written,
    /// without a time zone conversion. The whole text must be valid, although only the date is returned.
    /// UNTDID 2379 defines 205 with an offset, but rule BR-FXEXT-CII-DT-097a of Factur-X EXTENDED defines it without one,
    /// so the offset is optional there.
    /// </summary>
    public static bool TryParseDateWithTime(string? format, string text, out DateOnly value)
    {
        value = default;
        var local = text.AsSpan().Trim();
        var (pattern, hasOffset) = format switch
        {
            "203" => (DatePattern + "HHmm", false),
            "204" => (DatePattern + "HHmmss", false),
            "205" => (DatePattern + "HHmm", local.Length != (DatePattern + "HHmm").Length),
            "208" => (DatePattern + "HHmmss", true),
            _ => (null, false),
        };
        if (pattern is null || (hasOffset && !TryRemoveOffset(ref local)))
        {
            return false;
        }

        if (IsHour24(local[Math.Min(DatePattern.Length, local.Length)..])
            || !DateTime.TryParseExact(local, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime))
        {
            return false;
        }

        value = DateOnly.FromDateTime(dateTime);
        return true;
    }

    public static bool IsDateWithTimeFormat(string? format) => format is "203" or "204" or "205" or "208";

    /// <summary>
    /// .NET 10 refuses 2400. .NET 11 reads it as midnight, which moves a date to the next day and turns an offset of 24
    /// hours into none, so that it would pass the 14-hour limit.
    /// </summary>
    private static bool IsHour24(ReadOnlySpan<char> time) => time.StartsWith("24", StringComparison.Ordinal);

    /// <summary>Removes an offset from UTC such as +0100. XML Schema limits offsets to 14 hours too.</summary>
    private static bool TryRemoveOffset(ref ReadOnlySpan<char> text)
    {
        if (text.Length < 5 || text[^5] is not ('+' or '-')
            || IsHour24(text[^4..])
            || !TimeOnly.TryParseExact(text[^4..], "HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset)
            || offset > new TimeOnly(14, 0))
        {
            return false;
        }

        text = text[..^5];
        return true;
    }

    /// <summary>
    /// Tells whether a line's VAT exemption reason (BT-X-96, BT-X-97) belongs to the profile. EXTENDED defines it, and the
    /// D16B schema and rules of XRechnung permit it. The other Factur-X profiles mark it as not used.
    /// </summary>
    public static bool CarriesLineExemption(string? specificationIdentifier) =>
        InvoiceProfiles.Extended.Matches(specificationIdentifier) || XRechnungInvoice.IsXRechnung(specificationIdentifier);

    private static decimal WithoutNegativeZero(decimal value) =>
        value == 0m ? new decimal(0, 0, 0, isNegative: false, value.Scale) : value;
}
