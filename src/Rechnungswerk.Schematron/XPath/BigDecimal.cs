using System.Globalization;
using System.Numerics;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>
/// An arbitrary-precision decimal for <c>xs:decimal</c>: <c>Unscaled × 10^-Scale</c>. Always normalised: the unscaled
/// value has no trailing zeros (the scale may become negative, 100 is 1 × 10^2) and zero is (0, 0). System.Decimal
/// carries 28 digits; an exact <c>xs:decimal(xs:double)</c> needs up to about 55 and Saxon computes without a limit.
/// </summary>
internal readonly struct BigDecimal : IEquatable<BigDecimal>, IComparable<BigDecimal>
{
    private BigDecimal(BigInteger unscaled, int scale)
    {
        Unscaled = unscaled;
        Scale = scale;
    }

    public BigInteger Unscaled { get; }

    public int Scale { get; }

    public static BigDecimal Zero => default;

    public static BigDecimal One => new(BigInteger.One, 0);

    public bool IsZero => Unscaled.IsZero;

    public int Sign => Unscaled.Sign;

    public static BigDecimal Create(BigInteger unscaled, int scale)
    {
        if (unscaled.IsZero)
        {
            return Zero;
        }

        while (true)
        {
            var quotient = BigInteger.DivRem(unscaled, 10, out var remainder);
            if (!remainder.IsZero)
            {
                break;
            }

            unscaled = quotient;
            scale--;
        }

        return new BigDecimal(unscaled, scale);
    }

    public static BigDecimal FromInteger(BigInteger value) => Create(value, 0);

    /// <summary>The exact value of a double (not the 15-digit approximation <c>(decimal)d</c> gives).</summary>
    public static BigDecimal FromDouble(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new XPathException(ErrorCodes.FOCA0002, $"{DoubleFormat.ToXPathString(value)} cannot be converted to xs:decimal.");
        }

        var bits = BitConverter.DoubleToInt64Bits(value);
        var negative = bits < 0;
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0)
        {
            exponent++;
        }
        else
        {
            mantissa |= 1L << 52;
        }

        exponent -= 1075;
        if (mantissa == 0)
        {
            return Zero;
        }

        BigInteger unscaled = mantissa;
        var scale = 0;
        if (exponent >= 0)
        {
            unscaled <<= exponent;
        }
        else
        {
            unscaled *= BigInteger.Pow(5, -exponent);
            scale = -exponent;
        }

        return Create(negative ? -unscaled : unscaled, scale);
    }

    /// <summary>Parses the lexical form of <c>xs:decimal</c> (no exponent) after trimming XML white space.</summary>
    public static bool TryParse(string text, out BigDecimal value)
    {
        value = Zero;
        var s = text.AsSpan().Trim(" \t\r\n");
        if (s.Length == 0)
        {
            return false;
        }

        var negative = false;
        if (s[0] is '+' or '-')
        {
            negative = s[0] == '-';
            s = s[1..];
        }

        var digits = 0;
        var point = -1;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '.')
            {
                if (point >= 0)
                {
                    return false;
                }

                point = i;
            }
            else if (char.IsAsciiDigit(s[i]))
            {
                digits++;
            }
            else
            {
                return false;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        var all = point < 0 ? s.ToString() : string.Concat(s[..point], s[(point + 1)..]);
        var scale = point < 0 ? 0 : s.Length - point - 1;
        var unscaled = BigInteger.Parse(all, NumberStyles.None, CultureInfo.InvariantCulture);
        value = Create(negative ? -unscaled : unscaled, scale);
        return true;
    }

    public static BigDecimal operator -(BigDecimal value) => new(-value.Unscaled, value.Scale);

    public static BigDecimal operator +(BigDecimal left, BigDecimal right)
    {
        var scale = Math.Max(left.Scale, right.Scale);
        return Create(left.Rescale(scale) + right.Rescale(scale), scale);
    }

    public static BigDecimal operator -(BigDecimal left, BigDecimal right) => left + -right;

    public static BigDecimal operator *(BigDecimal left, BigDecimal right) =>
        Create(left.Unscaled * right.Unscaled, left.Scale + right.Scale);

    public static bool operator ==(BigDecimal left, BigDecimal right) => left.Equals(right);

    public static bool operator !=(BigDecimal left, BigDecimal right) => !left.Equals(right);

    public static bool operator <(BigDecimal left, BigDecimal right) => left.CompareTo(right) < 0;

    public static bool operator >(BigDecimal left, BigDecimal right) => left.CompareTo(right) > 0;

    public static bool operator <=(BigDecimal left, BigDecimal right) => left.CompareTo(right) <= 0;

    public static bool operator >=(BigDecimal left, BigDecimal right) => left.CompareTo(right) >= 0;

    /// <summary>The unscaled value at a scale at least as large as this value's scale.</summary>
    public BigInteger Rescale(int scale) => scale >= Scale ? Unscaled * BigInteger.Pow(10, scale - Scale) : throw new ArgumentOutOfRangeException(nameof(scale));

    /// <summary>
    /// Division as Saxon-HE 12 does it: scale max(18, scale(a) − scale(b) + 18), rounding half down. The specification
    /// leaves the precision open; the rule was measured at the oracle. The operands are given as (unscaled, scale)
    /// because Saxon uses integer operands unnormalised (scale 0).
    /// </summary>
    public static BigDecimal Divide(BigInteger leftUnscaled, int leftScale, BigInteger rightUnscaled, int rightScale)
    {
        if (rightUnscaled.IsZero)
        {
            throw new XPathException(ErrorCodes.FOAR0001, "Division by zero.");
        }

        var scale = Math.Max(18, leftScale - rightScale + 18);
        var shift = scale - leftScale + rightScale;
        BigInteger numerator;
        BigInteger denominator = rightUnscaled;
        if (shift >= 0)
        {
            numerator = leftUnscaled * BigInteger.Pow(10, shift);
        }
        else
        {
            numerator = leftUnscaled;
            denominator = rightUnscaled * BigInteger.Pow(10, -shift);
        }

        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        if (BigInteger.Abs(remainder) * 2 > BigInteger.Abs(denominator))
        {
            quotient += numerator.Sign * denominator.Sign;
        }

        return Create(quotient, scale);
    }

    public BigInteger Truncate()
    {
        if (Scale <= 0)
        {
            return Unscaled * BigInteger.Pow(10, -Scale);
        }

        return BigInteger.Divide(Unscaled, BigInteger.Pow(10, Scale));
    }

    public BigInteger Floor()
    {
        if (Scale <= 0)
        {
            return Unscaled * BigInteger.Pow(10, -Scale);
        }

        var quotient = BigInteger.DivRem(Unscaled, BigInteger.Pow(10, Scale), out var remainder);
        return remainder.Sign < 0 ? quotient - 1 : quotient;
    }

    public BigInteger Ceiling() => -(-this).Floor();

    public double ToDouble() => double.Parse(ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);

    public int CompareTo(BigDecimal other)
    {
        if (Sign != other.Sign)
        {
            return Sign.CompareTo(other.Sign);
        }

        var scale = Math.Max(Scale, other.Scale);
        return Rescale(scale).CompareTo(other.Rescale(scale));
    }

    public bool Equals(BigDecimal other) => Unscaled == other.Unscaled && Scale == other.Scale;

    public override bool Equals(object? obj) => obj is BigDecimal other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Unscaled, Scale);

    /// <summary>The canonical lexical form of <c>xs:decimal</c>: no exponent, no trailing zeros, no trailing point.</summary>
    public override string ToString()
    {
        if (Unscaled.IsZero)
        {
            return "0";
        }

        var digits = BigInteger.Abs(Unscaled).ToString(CultureInfo.InvariantCulture);
        if (Scale < 0)
        {
            digits += new string('0', -Scale);
        }
        else if (Scale > 0)
        {
            if (digits.Length <= Scale)
            {
                digits = new string('0', Scale - digits.Length + 1) + digits;
            }

            digits = digits.Insert(digits.Length - Scale, ".");
        }

        return Unscaled.Sign < 0 ? "-" + digits : digits;
    }
}
