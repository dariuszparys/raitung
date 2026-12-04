using System.Globalization;
using System.Numerics;

namespace Rechnungswerk.Schematron.XPath;

internal enum ComparisonOperator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

internal enum ArithmeticOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    IntegerDivide,
    Modulo,
}

/// <summary>Comparison and arithmetic with the promotion rules of XPath 2.0, and Saxon's departures where they matter.</summary>
internal static class Operators
{
    public static string Symbol(ComparisonOperator op, bool general) => (op, general) switch
    {
        (ComparisonOperator.Equal, true) => "=",
        (ComparisonOperator.NotEqual, true) => "!=",
        (ComparisonOperator.Less, true) => "<",
        (ComparisonOperator.LessOrEqual, true) => "<=",
        (ComparisonOperator.Greater, true) => ">",
        (ComparisonOperator.GreaterOrEqual, true) => ">=",
        (ComparisonOperator.Equal, false) => "eq",
        (ComparisonOperator.NotEqual, false) => "ne",
        (ComparisonOperator.Less, false) => "lt",
        (ComparisonOperator.LessOrEqual, false) => "le",
        (ComparisonOperator.Greater, false) => "gt",
        _ => "ge",
    };

    public static bool Apply(ComparisonOperator op, int? ordering) => op switch
    {
        ComparisonOperator.Equal => ordering == 0,
        ComparisonOperator.NotEqual => ordering != 0,
        ComparisonOperator.Less => ordering < 0,
        ComparisonOperator.LessOrEqual => ordering <= 0,
        ComparisonOperator.Greater => ordering > 0,
        _ => ordering >= 0,
    };

    /// <summary>Compares two values of comparable types. <see langword="null"/> means "unordered" (NaN).</summary>
    public static int? Compare(AtomicValue a, AtomicValue b)
    {
        if (a.IsNumeric && b.IsNumeric)
        {
            if (a is DoubleValue || b is DoubleValue)
            {
                var x = Values.ToDouble(a);
                var y = Values.ToDouble(b);
                // IEEE: -0 equals +0.
                return double.IsNaN(x) || double.IsNaN(y) ? null : x == y ? 0 : x < y ? -1 : 1;
            }

            if (a is IntegerValue ia && b is IntegerValue ib)
            {
                return ia.Value.CompareTo(ib.Value);
            }

            return Values.ToDecimal(a).CompareTo(Values.ToDecimal(b));
        }

        if (a.IsStringLike && b.IsStringLike)
        {
            return Math.Sign(string.CompareOrdinal(((StringValue)a).Value, ((StringValue)b).Value));
        }

        if (a is BooleanValue ba && b is BooleanValue bb)
        {
            return ba.Value.CompareTo(bb.Value);
        }

        if (a is DateValue da && b is DateValue db)
        {
            return da.Utc.CompareTo(db.Utc);
        }

        throw new XPathException(ErrorCodes.XPTY0004, $"{AtomicValue.TypeName(a.Type)} and {AtomicValue.TypeName(b.Type)} cannot be compared.");
    }

    /// <summary>Value comparison (eq, ne, ...): untyped operands are compared as strings.</summary>
    public static bool ValueCompare(ComparisonOperator op, AtomicValue a, AtomicValue b) => Apply(op, Compare(a, b));

    /// <summary>
    /// General comparison of one pair (XPath 2.0, 3.5.2): untyped against untyped as strings, untyped against a number
    /// as <c>xs:double</c>, otherwise untyped is cast to the type of the other operand. Untyped against a number is
    /// where Saxon-HE 12 departs from the specification; see <see cref="SaxonUntypedNumericOrder"/>.
    /// </summary>
    public static bool GeneralComparePair(ComparisonOperator op, AtomicValue a, AtomicValue b, DynamicContext context)
    {
        if (a.Type == AtomicType.UntypedAtomic && b.Type == AtomicType.UntypedAtomic)
        {
            return Apply(op, Math.Sign(string.CompareOrdinal(((StringValue)a).Value, ((StringValue)b).Value)));
        }

        if (a.Type == AtomicType.UntypedAtomic)
        {
            return b.IsNumeric ? UntypedAgainstNumber(op, ((StringValue)a).Value, b, reversed: false, context) : Apply(op, Compare(Values.Cast(a, b.Type), b));
        }

        if (b.Type == AtomicType.UntypedAtomic)
        {
            return a.IsNumeric ? UntypedAgainstNumber(op, ((StringValue)b).Value, a, reversed: true, context) : Apply(op, Compare(a, Values.Cast(b, a.Type)));
        }

        return Apply(op, Compare(a, b));
    }

    private static bool UntypedAgainstNumber(ComparisonOperator op, string untyped, AtomicValue number, bool reversed, DynamicContext context)
    {
        var left = Values.ToDouble(StringValue.Untyped(untyped));
        var right = Values.ToDouble(number);
        int? specification = double.IsNaN(left) || double.IsNaN(right) ? null : left == right ? 0 : left < right ? -1 : 1;
        if (reversed)
        {
            specification = -specification;
        }

        var bySpecification = Apply(op, specification);
        if (!context.SaxonCompatible)
        {
            return bySpecification;
        }

        var saxon = SaxonUntypedNumericOrder(untyped, number, left, right);
        if (reversed)
        {
            saxon = -saxon;
        }

        var bySaxon = Apply(op, saxon);
        if (bySaxon != bySpecification)
        {
            var text = reversed
                ? $"{number.Lexical} {Symbol(op, true)} '{untyped}'"
                : $"'{untyped}' {Symbol(op, true)} {number.Lexical}";
            context.NoteSaxonDeparture(
                $"The comparison {text} of an untyped value with a number was taken as {(bySaxon ? "true" : "false")}, as Saxon "
                + $"(the KoSIT validator and Mustang) evaluates it; by the XPath specification it is {(bySpecification ? "true" : "false")}. "
                + "Saxon does not treat a negative zero such as -0.00 as equal to 0.");
        }

        return bySaxon;
    }

    /// <summary>
    /// Saxon-HE 12.8's ordering for "untyped against a number", measured at the oracle
    /// (numerics/negative-zero-cases.txt): the values are compared as <c>xs:double</c> in Java's total order (-0 sorts
    /// before +0, NaN after everything) instead of by IEEE. If the number is an <c>xs:integer</c> and the text an
    /// integer of at most 15 digits, the comparison is integral, where "-0" equals 0. A NaN number is unordered.
    /// </summary>
    private static int? SaxonUntypedNumericOrder(string untyped, AtomicValue number, double left, double right)
    {
        if (double.IsNaN(right))
        {
            return null;
        }

        var text = Values.TrimXml(untyped);
        if (number is IntegerValue integer && IsShortInteger(text))
        {
            return BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture).CompareTo(integer.Value);
        }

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

    private static bool IsShortInteger(string text)
    {
        var start = text.Length > 0 && text[0] is '+' or '-' ? 1 : 0;
        var digits = text.Length - start;
        return digits is >= 1 and <= 15 && Values.IsIntegerLexical(text);
    }

    /// <summary>Untyped operands of arithmetic become <c>xs:double</c> (XPath 2.0, 3.4): the core of the number semantics.</summary>
    public static AtomicValue NumericOperand(AtomicValue value, string what)
    {
        if (value.Type == AtomicType.UntypedAtomic)
        {
            return new DoubleValue(Values.ToDouble(value));
        }

        return value.IsNumeric ? value : throw new XPathException(ErrorCodes.XPTY0004, $"{what} is not defined for {AtomicValue.TypeName(value.Type)}.");
    }

    public static AtomicValue Negate(AtomicValue value) => value switch
    {
        IntegerValue i => IntegerValue.Of(-i.Value),
        DecimalValue d => new DecimalValue(-d.Value),
        DoubleValue d => new DoubleValue(-d.Value),
        _ => throw new XPathException(ErrorCodes.XPTY0004, $"Unary minus is not defined for {AtomicValue.TypeName(value.Type)}."),
    };

    public static AtomicValue Arithmetic(ArithmeticOperator op, AtomicValue a, AtomicValue b)
    {
        if (a is DoubleValue || b is DoubleValue)
        {
            var x = Values.ToDouble(a);
            var y = Values.ToDouble(b);
            switch (op)
            {
                case ArithmeticOperator.Add: return new DoubleValue(x + y);
                case ArithmeticOperator.Subtract: return new DoubleValue(x - y);
                case ArithmeticOperator.Multiply: return new DoubleValue(x * y);
                case ArithmeticOperator.Divide: return new DoubleValue(x / y);
                case ArithmeticOperator.Modulo: return new DoubleValue(x % y);
                default:
                    if (y == 0)
                    {
                        throw new XPathException(ErrorCodes.FOAR0001, "Integer division by zero.");
                    }

                    var quotient = x / y;
                    if (double.IsNaN(quotient) || double.IsInfinity(quotient))
                    {
                        throw new XPathException(ErrorCodes.FOAR0002, "idiv with NaN or INF.");
                    }

                    return IntegerValue.Of(new BigInteger(Math.Truncate(quotient)));
            }
        }

        if (a is DecimalValue || b is DecimalValue)
        {
            var x = Values.ToDecimal(a);
            var y = Values.ToDecimal(b);
            switch (op)
            {
                case ArithmeticOperator.Add: return new DecimalValue(x + y);
                case ArithmeticOperator.Subtract: return new DecimalValue(x - y);
                case ArithmeticOperator.Multiply: return new DecimalValue(x * y);
                case ArithmeticOperator.Divide:
                    {
                        // Saxon divides integer operands unnormalised (scale 0) and decimals without trailing zeros.
                        var (ua, sa) = a is IntegerValue ia ? (ia.Value, 0) : (x.Unscaled, x.Scale);
                        var (ub, sb) = b is IntegerValue ib ? (ib.Value, 0) : (y.Unscaled, y.Scale);
                        return new DecimalValue(BigDecimal.Divide(ua, sa, ub, sb));
                    }

                default:
                    {
                        if (y.IsZero)
                        {
                            throw new XPathException(ErrorCodes.FOAR0001, "Division by zero.");
                        }

                        var scale = Math.Max(Math.Max(x.Scale, y.Scale), 0);
                        var dividend = x.Rescale(scale);
                        var divisor = y.Rescale(scale);
                        return op == ArithmeticOperator.IntegerDivide
                            ? IntegerValue.Of(BigInteger.Divide(dividend, divisor))
                            : new DecimalValue(BigDecimal.Create(BigInteger.Remainder(dividend, divisor), scale));
                    }
            }
        }

        var m = ((IntegerValue)a).Value;
        var n = ((IntegerValue)b).Value;
        switch (op)
        {
            case ArithmeticOperator.Add: return IntegerValue.Of(m + n);
            case ArithmeticOperator.Subtract: return IntegerValue.Of(m - n);
            case ArithmeticOperator.Multiply: return IntegerValue.Of(m * n);
            case ArithmeticOperator.Divide:
                {
                    if (n.IsZero)
                    {
                        throw new XPathException(ErrorCodes.FOAR0001, "Division by zero.");
                    }

                    // Within 64 bits Saxon returns an xs:integer when the division is exact (10 div 5 is the integer 2),
                    // beyond that it works with BigDecimal values without trailing zeros.
                    var small = m >= long.MinValue && m <= long.MaxValue && n >= long.MinValue && n <= long.MaxValue;
                    if (small && BigInteger.Remainder(m, n).IsZero)
                    {
                        return IntegerValue.Of(BigInteger.Divide(m, n));
                    }

                    if (small)
                    {
                        return new DecimalValue(BigDecimal.Divide(m, 0, n, 0));
                    }

                    var left = BigDecimal.FromInteger(m);
                    var right = BigDecimal.FromInteger(n);
                    return new DecimalValue(BigDecimal.Divide(left.Unscaled, left.Scale, right.Unscaled, right.Scale));
                }

            default:
                if (n.IsZero)
                {
                    throw new XPathException(ErrorCodes.FOAR0001, "Division by zero.");
                }

                return IntegerValue.Of(op == ArithmeticOperator.IntegerDivide ? BigInteger.Divide(m, n) : BigInteger.Remainder(m, n));
        }
    }
}
