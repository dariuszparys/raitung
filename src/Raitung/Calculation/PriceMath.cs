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

    public static decimal Product(decimal price, decimal quantity, decimal basis, decimal adjustment = 0m, int? digits = 2)
    {
        if (basis == 1m && adjustment == 0m && digits == 2)
        {
            var product = price * quantity;
            if (product.Scale == price.Scale + quantity.Scale)
            {
                return Amounts.Round(product);
            }
        }

        var divisor = Scaled(basis);
        var numerator = (Scaled(price) * Scaled(quantity)) + (Scaled(adjustment) * divisor);
        var negative = numerator.Sign != divisor.Sign;
        numerator = BigInteger.Abs(numerator);
        divisor = BigInteger.Abs(divisor);

        // A unit price (digits == null) uses the greatest available precision. Always round from
        // the original fraction so that an intermediate result cannot tip a value over a half-cent.
        Span<int> bits = stackalloc int[4];
        for (var scale = digits ?? Precision; scale >= 0; scale--)
        {
            var denominator = divisor * s_powers[Precision - scale];
            var coefficient = Round(numerator, denominator);

            if (coefficient <= s_max)
            {
                decimal.GetBits((decimal)coefficient, bits);
                return new decimal(bits[0], bits[1], bits[2], negative && !coefficient.IsZero, (byte)scale);
            }

            if (digits.HasValue && coefficient % 10 != 0)
            {
                break;
            }
        }

        throw new OverflowException("The invoice price calculation exceeds the decimal range.");
    }

    // Compare scaled coefficients directly. A rounded expected price at the *supplied* precision
    // can exceed 96 bits even when both input prices are small and representable.
    public static bool Matches(decimal supplied, decimal price, decimal quantity, decimal basis, int digits)
    {
        var numerator = Scaled(price) * Scaled(quantity);
        var unit = s_powers[Precision - digits];
        var denominator = Scaled(basis) * unit;
        var coefficient = Round(BigInteger.Abs(numerator), BigInteger.Abs(denominator));
        return Scaled(supplied) == (numerator.Sign == denominator.Sign ? coefficient : -coefficient) * unit;
    }

    private static BigInteger Round(BigInteger numerator, BigInteger denominator)
    {
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        return remainder * 2 >= denominator ? quotient + 1 : quotient;
    }

    // Exact sums and differences of prices can have more significant digits than any single operand.
    public static BigInteger Scaled(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var coefficient = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
        return (value < 0m ? -coefficient : coefficient) * s_powers[Precision - value.Scale];
    }
}
