using System.Numerics;

namespace Raitung.Calculation;

/// <summary>Round a price times a quantity divided by its basis, including any adjustment before rounding.</summary>
internal static class PriceMath
{
    // A decimal has at most 28 fractional digits and a 96-bit coefficient. Scaling all three inputs
    // alike lets the numerator include an adjustment without rounding the price or the product.
    private const int Precision = 28;
    private static readonly BigInteger[] s_powers = Enumerable.Range(0, Precision + 1).Select(i => BigInteger.Pow(10, i)).ToArray();
    private static readonly BigInteger s_max = (BigInteger)decimal.MaxValue;

    public static decimal Product(decimal price, decimal quantity, decimal basis, int? digits = 2)
    {
        if (digits == 2)
        {
            if (basis == 1m)
            {
                var product = price * quantity;
                if (product.Scale == price.Scale + quantity.Scale)
                {
                    return Amounts.Round(product);
                }
            }

            return CentProduct(price, quantity, new AmountSum(basis)).ToDecimal();
        }

        var divisor = Scaled(basis);
        var numerator = Scaled(price) * Scaled(quantity);

        // A unit price (digits == null) uses the greatest available precision. Always round from
        // the original fraction so that an intermediate result cannot tip a value over a half-cent.
        for (var scale = digits ?? Precision; scale >= 0; scale--)
        {
            var denominator = divisor * s_powers[Precision - scale];
            var coefficient = Round(numerator, denominator);

            if (digits.HasValue || BigInteger.Abs(coefficient) <= s_max)
            {
                return ToDecimal(coefficient, scale);
            }
        }

        throw new OverflowException("The invoice price calculation exceeds the decimal range.");
    }

    // A rounded product can still be an intermediate operand, e.g. before line allowances.
    public static AmountSum CentProduct(decimal price, decimal quantity, AmountSum basis,
        AmountSum adjustment = default, bool tiesToPositive = false)
    {
        var scale = Math.Max(Math.Max(price.Scale, quantity.Scale), Math.Max(basis.Scale, adjustment.Scale));
        var divisor = basis.AtScale(scale);
        var numerator = (Scaled(price, scale) * Scaled(quantity, scale)) + (adjustment.AtScale(scale) * divisor);
        return AmountSum.FromCents(Round(numerator, divisor * s_powers[scale - 2], tiesToPositive));
    }

    // Compare scaled coefficients directly. A rounded expected price at the *supplied* precision
    // can exceed 96 bits even when both input prices are small and representable.
    public static bool Matches(decimal supplied, decimal price, decimal quantity, AmountSum basis, int digits)
    {
        var numerator = Scaled(price) * Scaled(quantity);
        var unit = s_powers[Precision - digits];
        var denominator = basis.AtScale(Precision) * unit;
        return Scaled(supplied) == Round(numerator, denominator) * unit;
    }

    public static BigInteger Round(BigInteger numerator, BigInteger denominator, bool tiesToPositive = false)
    {
        var negative = numerator.Sign != denominator.Sign;
        denominator = BigInteger.Abs(denominator);
        var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var remainder);
        var comparison = (remainder * 2).CompareTo(denominator);
        if (comparison > 0 || (comparison == 0 && (!negative || !tiesToPositive)))
        {
            quotient++;
        }

        return negative ? -quotient : quotient;
    }

    public static BigInteger PowerOfTen(int digits) => s_powers[digits];

    // Exact sums and differences of prices can have more significant digits than any single operand.
    public static BigInteger Scaled(decimal value, int scale = Precision)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var coefficient = (BigInteger)(uint)bits[0];
        if ((bits[2] | bits[1]) != 0)
        {
            coefficient |= ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32);
        }

        var signed = value < 0m ? -coefficient : coefficient;
        return scale == value.Scale ? signed : signed * s_powers[scale - value.Scale];
    }

    // Keep the requested scale where possible. Only trailing zeros can be removed
    // to fit the 96-bit decimal coefficient without changing the amount.
    public static decimal ToDecimal(BigInteger units, int scale) =>
        TryToDecimal(units, scale, out var amount) ? amount
            : throw new OverflowException("The invoice amount cannot be represented exactly as a decimal.");

    public static bool TryToDecimal(BigInteger units, int scale, out decimal amount)
    {
        var magnitude = BigInteger.Abs(units);
        while (magnitude > s_max)
        {
            magnitude = BigInteger.DivRem(magnitude, 10, out var remainder);
            if (scale == 0 || !remainder.IsZero)
            {
                amount = default;
                return false;
            }

            scale--;
        }

        Span<int> bits = stackalloc int[4];
        decimal.GetBits((decimal)magnitude, bits);
        amount = new decimal(bits[0], bits[1], bits[2], units.Sign < 0, (byte)scale);
        return true;
    }
}
