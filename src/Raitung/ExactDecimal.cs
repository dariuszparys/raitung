using System.Globalization;

namespace Raitung;

/// <summary>
/// Parses an <c>xs:decimal</c> without ever rounding it. Linked into the packages that read numbers from XML, because
/// they don't see each other's internals.
/// </summary>
internal static class ExactDecimal
{
    /// <summary>Parses a number; fails when it has more digits than a <see cref="decimal"/> can hold.</summary>
    /// <param name="text">The text; white space around the number is ignored.</param>
    /// <param name="value">The number.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is exactly the number in the text.</returns>
    public static bool TryParse(string text, out decimal value)
    {
        var number = text.AsSpan().Trim();
        if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        // Decimal.TryParse can succeed by rounding a fractional digit. Accept redundant trailing zeros,
        // but never turn a supplied number into a different one (including a tiny price into zero).
        var point = number.IndexOf('.');
        return point < 0 || number[(point + 1)..].TrimEnd('0').Length <= value.Scale;
    }
}
