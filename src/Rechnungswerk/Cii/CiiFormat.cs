using System.Globalization;

namespace Rechnungswerk.Cii;

/// <summary>Formatting and parsing of CII values.</summary>
internal static class CiiFormat
{
    public const string DateFormatCode = "102";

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

    public static bool TryParseDecimal(string text, out decimal value) =>
        decimal.TryParse(
            text.Trim(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);

    public static bool TryParseDate(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text.Trim(), DatePattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    private static decimal WithoutNegativeZero(decimal value) =>
        value == 0m ? new decimal(0, 0, 0, isNegative: false, value.Scale) : value;
}
