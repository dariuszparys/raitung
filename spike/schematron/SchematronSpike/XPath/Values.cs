using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SchematronSpike.XPath;

/// <summary>The atomic types the rule files need.</summary>
public enum XsType { UntypedAtomic, String, Boolean, Integer, Decimal, Double, Date }

/// <summary>An atomic value. Nodes are <see cref="XObject"/>; a sequence is <c>List&lt;object&gt;</c>.</summary>
public sealed class Atomic(XsType type, object value)
{
    public XsType Type { get; } = type;
    public object Value { get; } = value;

    public bool IsNumeric => Type is XsType.Integer or XsType.Decimal or XsType.Double;
    public bool IsStringLike => Type is XsType.String or XsType.UntypedAtomic;

    public static Atomic Str(string s) => new(XsType.String, s);
    public static Atomic Untyped(string s) => new(XsType.UntypedAtomic, s);
    public static Atomic Bool(bool b) => b ? True : False;
    public static Atomic Int(BigInteger i) => new(XsType.Integer, i);
    public static Atomic Dec(decimal d) => new(XsType.Decimal, d);
    public static Atomic Dbl(double d) => new(XsType.Double, d);

    public static readonly Atomic True = new(XsType.Boolean, true);
    public static readonly Atomic False = new(XsType.Boolean, false);

    public override string ToString() => $"{TypeName(Type)}:{Conv.Lexical(this)}";

    public static string TypeName(XsType t) => t switch
    {
        XsType.UntypedAtomic => "untypedAtomic",
        XsType.String => "string",
        XsType.Boolean => "boolean",
        XsType.Integer => "integer",
        XsType.Decimal => "decimal",
        XsType.Double => "double",
        XsType.Date => "date",
        _ => t.ToString(),
    };
}

/// <summary>xs:date without time zone arithmetic: a date plus an optional offset in minutes.</summary>
public readonly record struct XsDate(DateOnly Date, int? OffsetMinutes)
{
    public DateTime Utc => Date.ToDateTime(TimeOnly.MinValue).AddMinutes(-(OffsetMinutes ?? 0));
}

/// <summary>Error while evaluating an expression (the third outcome besides "holds" and "violated").</summary>
public sealed class XPathDynamicException(string code, string message) : Exception($"{code}: {message}")
{
    public string Code { get; } = code;
}

/// <summary>Syntax error or unsupported construct. Reported at load time, never swallowed.</summary>
public sealed class XPathStaticException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>
/// xs:decimal on top of <see cref="decimal"/>. All arithmetic runs exactly on <see cref="BigInteger"/> and is only
/// squeezed into the 96 bits / 28 decimal places of System.Decimal at the end. When that needs rounding,
/// <see cref="PrecisionLossCount"/> counts it, so the spike can show whether it ever happens.
/// </summary>
public static class Dec
{
    private static readonly BigInteger Limit = BigInteger.One << 96;

    public static int PrecisionLossCount;
    public static int PrecisionLossFromDoubleCount;

    public static (BigInteger Unscaled, int Scale) Split(decimal d)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(d, bits);
        var unscaled = new BigInteger((uint)bits[0]) | (new BigInteger((uint)bits[1]) << 32) | (new BigInteger((uint)bits[2]) << 64);
        var scale = (bits[3] >> 16) & 0xFF;
        return ((bits[3] & int.MinValue) != 0 ? -unscaled : unscaled, scale);
    }

    public static decimal Make(BigInteger unscaled, int scale, bool fromDouble = false)
    {
        while (scale > 0 && !unscaled.IsZero && unscaled % 10 == 0)
        {
            unscaled /= 10;
            scale--;
        }

        if (unscaled.IsZero)
        {
            return 0m;
        }

        var drop = Math.Max(0, scale - 28);
        var abs = BigInteger.Abs(unscaled);
        while (BigInteger.Divide(abs, BigInteger.Pow(10, drop)) >= Limit)
        {
            drop++;
        }

        if (drop > scale)
        {
            throw new XPathDynamicException("FOAR0002", "Decimal value does not fit System.Decimal (more than 96 bits before the decimal point).");
        }

        if (drop > 0)
        {
            // Round once, half to even; Saxon carries on with arbitrary precision here.
            var divisor = BigInteger.Pow(10, drop);
            var quotient = BigInteger.DivRem(abs, divisor, out var remainder);
            var twice = remainder * 2;
            if (twice > divisor || (twice == divisor && !quotient.IsEven))
            {
                quotient++;
            }

            if (quotient >= Limit)
            {
                throw new XPathDynamicException("FOAR0002", "Decimal value does not fit System.Decimal.");
            }

            abs = quotient;
            scale -= drop;
            Interlocked.Increment(ref PrecisionLossCount);
            if (fromDouble)
            {
                Interlocked.Increment(ref PrecisionLossFromDoubleCount);
            }
        }

        var lo = (int)(uint)(abs & uint.MaxValue);
        var mid = (int)(uint)((abs >> 32) & uint.MaxValue);
        var hi = (int)(uint)((abs >> 64) & uint.MaxValue);
        return new decimal(lo, mid, hi, unscaled.Sign < 0, (byte)scale);
    }

    /// <summary>The exact value of the double, not the 15-digit approximation of <c>(decimal)d</c>.</summary>
    public static decimal FromDouble(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d))
        {
            throw new XPathDynamicException("FOCA0002", $"{Conv.DoubleToString(d)} cannot be converted to xs:decimal.");
        }

        var bits = BitConverter.DoubleToInt64Bits(d);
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
            return 0m;
        }

        while ((mantissa & 1) == 0)
        {
            mantissa >>= 1;
            exponent++;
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

        return Make(negative ? -unscaled : unscaled, scale, fromDouble: true);
    }

    public static decimal FromInteger(BigInteger i) => Make(i, 0);

    public static decimal Add(decimal a, decimal b)
    {
        var (ua, sa) = Split(a);
        var (ub, sb) = Split(b);
        var scale = Math.Max(sa, sb);
        return Make(ua * BigInteger.Pow(10, scale - sa) + ub * BigInteger.Pow(10, scale - sb), scale);
    }

    public static decimal Multiply(decimal a, decimal b)
    {
        var (ua, sa) = Split(a);
        var (ub, sb) = Split(b);
        return Make(ua * ub, sa + sb);
    }

    /// <summary>
    /// The value without trailing zeros, as Saxon keeps it in BigDecimalValue. The scale can become
    /// negative (100 = 1E+2), and exactly this scale feeds into the precision of a division.
    /// </summary>
    public static (BigInteger Unscaled, int Scale) Stripped(decimal d)
    {
        var (unscaled, scale) = Split(d);
        while (!unscaled.IsZero && unscaled % 10 == 0)
        {
            unscaled /= 10;
            scale--;
        }

        return unscaled.IsZero ? (unscaled, 0) : (unscaled, scale);
    }

    /// <summary>
    /// Division as in Saxon-HE 12: scale max(18, scale(a) - scale(b) + 18), rounding HALF_DOWN.
    /// The specification leaves the precision open; the formula was measured at the oracle (numerics/cases.txt),
    /// not derived from documentation.
    /// </summary>
    public static decimal Divide(BigInteger ua, int sa, BigInteger ub, int sb)
    {
        if (ub.IsZero)
        {
            throw new XPathDynamicException("FOAR0001", "Division by zero.");
        }

        var scale = Math.Max(18, sa - sb + 18);
        var numerator = ua * BigInteger.Pow(10, scale - sa + sb);
        var quotient = BigInteger.DivRem(numerator, ub, out var remainder);
        if (BigInteger.Abs(remainder) * 2 > BigInteger.Abs(ub))
        {
            quotient += numerator.Sign * ub.Sign;
        }

        return Make(quotient, scale);
    }

    public static BigInteger Truncate(decimal d)
    {
        var (unscaled, scale) = Split(d);
        return BigInteger.Divide(unscaled, BigInteger.Pow(10, scale));
    }

    public static BigInteger Floor(decimal d)
    {
        var (unscaled, scale) = Split(d);
        var divisor = BigInteger.Pow(10, scale);
        var quotient = BigInteger.DivRem(unscaled, divisor, out var remainder);
        return remainder.Sign < 0 ? quotient - 1 : quotient;
    }

    public static decimal Parse(string text)
    {
        var s = Conv.TrimXml(text);
        if (!DecimalPattern.IsMatch(s))
        {
            throw new XPathDynamicException("FORG0001", $"\"{text}\" is not a valid xs:decimal.");
        }

        var negative = s[0] == '-';
        if (s[0] is '+' or '-')
        {
            s = s[1..];
        }

        var point = s.IndexOf('.');
        var digits = point < 0 ? s : string.Concat(s.AsSpan(0, point), s.AsSpan(point + 1));
        var scale = point < 0 ? 0 : s.Length - point - 1;
        var unscaled = BigInteger.Parse(digits.Length == 0 ? "0" : digits, CultureInfo.InvariantCulture);
        return Make(negative ? -unscaled : unscaled, scale);
    }

    public static string Format(decimal d)
    {
        var (unscaled, scale) = Split(d);
        while (scale > 0 && unscaled % 10 == 0)
        {
            unscaled /= 10;
            scale--;
        }

        if (unscaled.IsZero)
        {
            return "0";
        }

        var digits = BigInteger.Abs(unscaled).ToString(CultureInfo.InvariantCulture);
        if (scale > 0)
        {
            if (digits.Length <= scale)
            {
                digits = new string('0', scale - digits.Length + 1) + digits;
            }

            digits = digits.Insert(digits.Length - scale, ".");
        }

        return unscaled.Sign < 0 ? "-" + digits : digits;
    }

    private static readonly Regex DecimalPattern = new(@"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)$", RegexOptions.CultureInvariant);
}

/// <summary>Conversion and comparison rules of XPath 2.0 / XQuery 1.0 and XPath 2.0 Functions and Operators.</summary>
public static partial class Conv
{
    public static readonly List<object> Empty = [];

    public static List<object> One(object item) => [item];

    public static string TrimXml(string s) => s.Trim(' ', '\t', '\r', '\n');

    public static string StringValue(XObject node) => node switch
    {
        XElement e => e.Value,
        XAttribute a => a.Value,
        XText t => t.Value,
        XDocument d => string.Concat(d.DescendantNodes().OfType<XText>().Select(t => t.Value)),
        XComment c => c.Value,
        XProcessingInstruction p => p.Data,
        _ => throw new XPathDynamicException("XPTY0004", $"Unknown node type {node.GetType().Name}."),
    };

    public static Atomic AtomizeItem(object item) => item is XObject node ? Atomic.Untyped(StringValue(node)) : (Atomic)item;

    public static List<Atomic> Atomize(List<object> sequence)
    {
        var result = new List<Atomic>(sequence.Count);
        foreach (var item in sequence)
        {
            result.Add(AtomizeItem(item));
        }

        return result;
    }

    public static string Lexical(Atomic a) => a.Type switch
    {
        XsType.String or XsType.UntypedAtomic => (string)a.Value,
        XsType.Boolean => (bool)a.Value ? "true" : "false",
        XsType.Integer => ((BigInteger)a.Value).ToString(CultureInfo.InvariantCulture),
        XsType.Decimal => Dec.Format((decimal)a.Value),
        XsType.Double => DoubleToString((double)a.Value),
        XsType.Date => DateToString((XsDate)a.Value),
        _ => throw new InvalidOperationException(),
    };

    /// <summary>Canonical representation of xs:double per F&amp;O 17.1.2: scientific below 1e-6 and from 1e6 on.</summary>
    public static string DoubleToString(double d)
    {
        if (double.IsNaN(d))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(d))
        {
            return "INF";
        }

        if (double.IsNegativeInfinity(d))
        {
            return "-INF";
        }

        if (d == 0)
        {
            return double.IsNegative(d) ? "-0" : "0";
        }

        // Take the shortest round-tripping digits and lay them out here, because .NET switches notations differently.
        var roundTrip = Math.Abs(d).ToString("R", CultureInfo.InvariantCulture);
        string digits;
        int exponent;
        var e = roundTrip.IndexOf('E');
        var mantissa = e < 0 ? roundTrip : roundTrip[..e];
        exponent = e < 0 ? 0 : int.Parse(roundTrip[(e + 1)..], CultureInfo.InvariantCulture);
        var point = mantissa.IndexOf('.');
        if (point >= 0)
        {
            exponent += point - 1;
            digits = mantissa.Remove(point, 1);
        }
        else
        {
            exponent += mantissa.Length - 1;
            digits = mantissa;
        }

        var leading = digits.Length - digits.TrimStart('0').Length;
        digits = digits.TrimStart('0');
        exponent -= leading;
        digits = digits.TrimEnd('0');
        if (digits.Length == 0)
        {
            digits = "0";
        }

        var abs = Math.Abs(d);
        var sign = d < 0 ? "-" : "";
        if (abs >= 1e-6 && abs < 1e6)
        {
            string text;
            if (exponent < 0)
            {
                text = "0." + new string('0', -exponent - 1) + digits;
            }
            else if (digits.Length <= exponent + 1)
            {
                text = digits + new string('0', exponent + 1 - digits.Length);
            }
            else
            {
                text = digits.Insert(exponent + 1, ".");
            }

            return sign + text;
        }

        var fraction = digits.Length > 1 ? digits[1..] : "0";
        return $"{sign}{digits[0]}.{fraction}E{exponent.ToString(CultureInfo.InvariantCulture)}";
    }

    public static double ParseDouble(string text, bool nanOnError)
    {
        var s = TrimXml(text);
        switch (s)
        {
            case "INF" or "+INF": return double.PositiveInfinity;
            case "-INF": return double.NegativeInfinity;
            case "NaN": return double.NaN;
        }

        if (DoublePattern().IsMatch(s))
        {
            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        return nanOnError ? double.NaN : throw new XPathDynamicException("FORG0001", $"\"{text}\" is not a valid xs:double.");
    }

    public static double DecimalToDouble(decimal d) => double.Parse(Dec.Format(d), NumberStyles.Float, CultureInfo.InvariantCulture);

    public static double IntegerToDouble(BigInteger i) => double.Parse(i.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    public static double ToDouble(Atomic a) => a.Type switch
    {
        XsType.Double => (double)a.Value,
        XsType.Decimal => DecimalToDouble((decimal)a.Value),
        XsType.Integer => IntegerToDouble((BigInteger)a.Value),
        XsType.Boolean => (bool)a.Value ? 1d : 0d,
        XsType.String or XsType.UntypedAtomic => ParseDouble((string)a.Value, nanOnError: false),
        _ => throw CastError(a, XsType.Double),
    };

    public static decimal ToDecimal(Atomic a) => a.Type switch
    {
        XsType.Decimal => (decimal)a.Value,
        XsType.Integer => Dec.FromInteger((BigInteger)a.Value),
        XsType.Double => Dec.FromDouble((double)a.Value),
        XsType.Boolean => (bool)a.Value ? 1m : 0m,
        XsType.String or XsType.UntypedAtomic => Dec.Parse((string)a.Value),
        _ => throw CastError(a, XsType.Decimal),
    };

    public static BigInteger ToInteger(Atomic a)
    {
        switch (a.Type)
        {
            case XsType.Integer:
                return (BigInteger)a.Value;
            case XsType.Decimal:
                return Dec.Truncate((decimal)a.Value);
            case XsType.Double:
                var d = (double)a.Value;
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    throw new XPathDynamicException("FOCA0002", $"{DoubleToString(d)} cannot be converted to xs:integer.");
                }

                return new BigInteger(Math.Truncate(d));
            case XsType.Boolean:
                return (bool)a.Value ? BigInteger.One : BigInteger.Zero;
            case XsType.String or XsType.UntypedAtomic:
                var s = TrimXml((string)a.Value);
                if (!IntegerPattern().IsMatch(s))
                {
                    throw new XPathDynamicException("FORG0001", $"\"{a.Value}\" is not a valid xs:integer.");
                }

                return BigInteger.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            default:
                throw CastError(a, XsType.Integer);
        }
    }

    public static bool ToBoolean(Atomic a)
    {
        switch (a.Type)
        {
            case XsType.Boolean:
                return (bool)a.Value;
            case XsType.Integer:
                return !((BigInteger)a.Value).IsZero;
            case XsType.Decimal:
                return (decimal)a.Value != 0m;
            case XsType.Double:
                var d = (double)a.Value;
                return d != 0 && !double.IsNaN(d);
            case XsType.String or XsType.UntypedAtomic:
                return TrimXml((string)a.Value) switch
                {
                    "true" or "1" => true,
                    "false" or "0" => false,
                    _ => throw new XPathDynamicException("FORG0001", $"\"{a.Value}\" is not a valid xs:boolean."),
                };
            default:
                throw CastError(a, XsType.Boolean);
        }
    }

    public static XsDate ToDate(Atomic a)
    {
        if (a.Type == XsType.Date)
        {
            return (XsDate)a.Value;
        }

        if (!a.IsStringLike)
        {
            throw CastError(a, XsType.Date);
        }

        var match = DatePattern().Match(TrimXml((string)a.Value));
        if (match.Success
            && DateOnly.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            int? offset = null;
            var zone = match.Groups[2].Value;
            if (zone == "Z")
            {
                offset = 0;
            }
            else if (zone.Length > 0)
            {
                offset = (zone[0] == '-' ? -1 : 1) * (int.Parse(zone.AsSpan(1, 2), CultureInfo.InvariantCulture) * 60 + int.Parse(zone.AsSpan(4, 2), CultureInfo.InvariantCulture));
            }

            return new XsDate(date, offset);
        }

        throw new XPathDynamicException("FORG0001", $"\"{a.Value}\" is not a valid xs:date.");
    }

    public static string DateToString(XsDate d)
    {
        var text = d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return d.OffsetMinutes switch
        {
            null => text,
            0 => text + "Z",
            var o => text + (o < 0 ? "-" : "+") + TimeSpan.FromMinutes(Math.Abs(o.Value)).ToString(@"hh\:mm", CultureInfo.InvariantCulture),
        };
    }

    public static Atomic Cast(Atomic a, XsType target)
    {
        if (a.Type == target)
        {
            return a;
        }

        return target switch
        {
            XsType.String => Atomic.Str(Lexical(a)),
            XsType.UntypedAtomic => Atomic.Untyped(Lexical(a)),
            XsType.Double => Atomic.Dbl(ToDouble(a)),
            XsType.Decimal => Atomic.Dec(ToDecimal(a)),
            XsType.Integer => Atomic.Int(ToInteger(a)),
            XsType.Boolean => Atomic.Bool(ToBoolean(a)),
            XsType.Date => new Atomic(XsType.Date, ToDate(a)),
            _ => throw CastError(a, target),
        };
    }

    private static XPathDynamicException CastError(Atomic a, XsType target) =>
        new("XPTY0004", $"Casting xs:{Atomic.TypeName(a.Type)} to xs:{Atomic.TypeName(target)} is not allowed.");

    /// <summary>Effective boolean value (XPath 2.0, 2.4.3).</summary>
    public static bool EffectiveBoolean(List<object> sequence)
    {
        if (sequence.Count == 0)
        {
            return false;
        }

        if (sequence[0] is XObject)
        {
            return true;
        }

        if (sequence.Count > 1)
        {
            throw new XPathDynamicException("FORG0006", "The effective boolean value of a sequence of several atomic values is not defined.");
        }

        var a = (Atomic)sequence[0];
        return a.Type switch
        {
            XsType.Boolean => (bool)a.Value,
            XsType.String or XsType.UntypedAtomic => ((string)a.Value).Length > 0,
            XsType.Integer or XsType.Decimal or XsType.Double => ToBoolean(a),
            _ => throw new XPathDynamicException("FORG0006", $"The effective boolean value of xs:{Atomic.TypeName(a.Type)} is not defined."),
        };
    }

    /// <summary>Compares two values that are already of matching type. A null result means "unordered" (NaN).</summary>
    public static int? Compare(Atomic a, Atomic b)
    {
        if (a.IsNumeric && b.IsNumeric)
        {
            if (a.Type == XsType.Double || b.Type == XsType.Double)
            {
                var x = ToDouble(a);
                var y = ToDouble(b);
                return double.IsNaN(x) || double.IsNaN(y) ? null : x.CompareTo(y);
            }

            if (a.Type == XsType.Integer && b.Type == XsType.Integer)
            {
                return ((BigInteger)a.Value).CompareTo((BigInteger)b.Value);
            }

            return ToDecimal(a).CompareTo(ToDecimal(b));
        }

        if (a.Type == XsType.String && b.Type == XsType.String)
        {
            return Math.Sign(string.CompareOrdinal((string)a.Value, (string)b.Value));
        }

        if (a.Type == XsType.Boolean && b.Type == XsType.Boolean)
        {
            return ((bool)a.Value).CompareTo((bool)b.Value);
        }

        if (a.Type == XsType.Date && b.Type == XsType.Date)
        {
            return ((XsDate)a.Value).Utc.CompareTo(((XsDate)b.Value).Utc);
        }

        throw new XPathDynamicException("XPTY0004", $"xs:{Atomic.TypeName(a.Type)} and xs:{Atomic.TypeName(b.Type)} are not comparable.");
    }

    public static bool ApplyComparison(string op, int? ordering) => op switch
    {
        "=" or "eq" => ordering == 0,
        "!=" or "ne" => ordering != 0,
        "<" or "lt" => ordering < 0,
        "<=" or "le" => ordering <= 0,
        ">" or "gt" => ordering > 0,
        ">=" or "ge" => ordering >= 0,
        _ => throw new InvalidOperationException(op),
    };

    /// <summary>
    /// General comparison of one pair of values (XPath 2.0, 3.5.2): untyped against untyped as strings,
    /// untyped against a number as xs:double, otherwise cast to the type of the other operand.
    /// </summary>
    public static bool GeneralComparePair(string op, Atomic a, Atomic b)
    {
        if (a.Type == XsType.UntypedAtomic && b.Type == XsType.UntypedAtomic)
        {
            a = Atomic.Str((string)a.Value);
            b = Atomic.Str((string)b.Value);
        }
        else if (a.Type == XsType.UntypedAtomic)
        {
            if (b.IsNumeric && SaxonCompatible)
            {
                return ApplyComparison(op, SaxonUntypedNumericOrder((string)a.Value, b));
            }

            a = b.IsNumeric ? Atomic.Dbl(ToDouble(a)) : Cast(a, b.Type);
        }
        else if (b.Type == XsType.UntypedAtomic)
        {
            if (a.IsNumeric && SaxonCompatible)
            {
                return ApplyComparison(op, -SaxonUntypedNumericOrder((string)b.Value, a));
            }

            b = a.IsNumeric ? Atomic.Dbl(ToDouble(b)) : Cast(b, a.Type);
        }

        return ApplyComparison(op, Compare(a, b));
    }

    /// <summary>
    /// Switch for the one place where Saxon-HE 12.8 measurably departs from the specification: comparing an
    /// untyped value with a number. Turn it off with the environment variable SPIKE_STRICT_SPEC=1.
    /// </summary>
    public static bool SaxonCompatible { get; set; } = Environment.GetEnvironmentVariable("SPIKE_STRICT_SPEC") != "1";

    /// <summary>
    /// Saxon's ordering for "untyped against a number", measured at the oracle (numerics/negative-zero-cases.txt):
    /// the comparison is done as xs:double in Java's total order (-0 sorts before +0, NaN above everything), not per IEEE.
    /// If the number is an xs:integer and the text is an integer of at most 15 digits, the comparison is integral;
    /// there "-0" equals 0. If the number is NaN the result is "unordered" (only != is true).
    /// </summary>
    private static int? SaxonUntypedNumericOrder(string untyped, Atomic number)
    {
        var right = ToDouble(number);
        if (double.IsNaN(right))
        {
            return null;
        }

        var text = TrimXml(untyped);
        if (number.Type == XsType.Integer && ShortIntegerPattern().IsMatch(text))
        {
            return BigInteger.Parse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture)
                .CompareTo((BigInteger)number.Value);
        }

        var left = ToDouble(Atomic.Untyped(text));
        if (double.IsNaN(left))
        {
            return 1;
        }

        if (left != right)
        {
            return left < right ? -1 : 1;
        }

        return double.IsNegative(right).CompareTo(double.IsNegative(left));
    }

    [GeneratedRegex(@"^[+-]?[0-9]{1,15}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortIntegerPattern();

    [GeneratedRegex(@"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DoublePattern();

    [GeneratedRegex(@"^[+-]?[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^(-?[0-9]{4,}-[0-9]{2}-[0-9]{2})(Z|[+-][0-9]{2}:[0-9]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    public static string Describe(List<object> sequence)
    {
        var builder = new StringBuilder();
        foreach (var item in sequence)
        {
            if (builder.Length > 0)
            {
                builder.Append(" | ");
            }

            builder.Append(item switch
            {
                XElement e => $"element({e.Name.LocalName})={e.Value}",
                XAttribute a => $"attribute({a.Name.LocalName})={a.Value}",
                XText t => $"text()={t.Value}",
                XDocument => "document()",
                XObject o => $"node({o.NodeType})",
                Atomic a => a.ToString(),
                _ => item.ToString(),
            });
        }

        return builder.ToString();
    }
}
