using System.Globalization;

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

    public static bool TryParseDecimal(string text, out decimal value)
    {
        var number = text.AsSpan().Trim();
        if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        // Decimal.TryParse can succeed by rounding a fractional digit. Accept redundant trailing zeros,
        // but never turn a supplied amount into a different number (including a tiny price into zero).
        var point = number.IndexOf('.');
        return point < 0 || number[(point + 1)..].TrimEnd('0').Length <= value.Scale;
    }

    public static bool TryParseDate(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text.Trim(), DatePattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    private static decimal WithoutNegativeZero(decimal value) =>
        value == 0m ? new decimal(0, 0, 0, isNegative: false, value.Scale) : value;
}
