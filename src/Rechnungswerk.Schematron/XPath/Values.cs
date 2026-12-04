using System.Globalization;
using System.Numerics;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>Atomization, casting and the effective boolean value (XPath 2.0 and F&amp;O).</summary>
internal static class Values
{
    public static AtomicValue Atomize(Item item) => item switch
    {
        XdmNode node => StringValue.Untyped(node.StringValue),
        AtomicValue atomic => atomic,
        _ => throw new InvalidOperationException(),
    };

    public static List<AtomicValue> Atomize(Sequence sequence)
    {
        var result = new List<AtomicValue>(sequence.Count);
        foreach (var item in sequence)
        {
            result.Add(Atomize(item));
        }

        return result;
    }

    /// <summary>Atomizes and requires at most one value; several are a type error (XPTY0004), not "take the first".</summary>
    public static AtomicValue? SingleAtomic(Sequence sequence, string what) => sequence.Count switch
    {
        0 => null,
        1 => Atomize(sequence[0]),
        _ => throw new XPathException(ErrorCodes.XPTY0004, $"{what} expects at most one item, got {sequence.Count}."),
    };

    /// <summary>Effective boolean value (XPath 2.0, 2.4.3).</summary>
    public static bool EffectiveBoolean(Sequence sequence)
    {
        if (sequence.Count == 0)
        {
            return false;
        }

        if (sequence[0] is XdmNode)
        {
            return true;
        }

        if (sequence.Count > 1)
        {
            throw new XPathException(ErrorCodes.FORG0006, "The effective boolean value of a sequence of several atomic values is not defined.");
        }

        var value = (AtomicValue)sequence[0];
        return value switch
        {
            BooleanValue b => b.Value,
            StringValue s => s.Value.Length > 0,
            IntegerValue i => !i.Value.IsZero,
            DecimalValue d => !d.Value.IsZero,
            DoubleValue d => d.Value != 0 && !double.IsNaN(d.Value),
            _ => throw new XPathException(ErrorCodes.FORG0006, $"The effective boolean value of {AtomicValue.TypeName(value.Type)} is not defined."),
        };
    }

    public static string TrimXml(string s) => s.Trim(' ', '\t', '\r', '\n');

    public static double ToDouble(AtomicValue value) => value switch
    {
        DoubleValue d => d.Value,
        DecimalValue d => d.Value.ToDouble(),
        IntegerValue i => double.Parse(i.Lexical, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
        BooleanValue b => b.Value ? 1d : 0d,
        StringValue s => DoubleFormat.TryParse(s.Value, out var parsed)
            ? parsed
            : throw new XPathException(ErrorCodes.FORG0001, $"\"{s.Value}\" is not a valid xs:double."),
        _ => throw CastError(value, AtomicType.Double),
    };

    public static BigDecimal ToDecimal(AtomicValue value) => value switch
    {
        DecimalValue d => d.Value,
        IntegerValue i => BigDecimal.FromInteger(i.Value),
        DoubleValue d => BigDecimal.FromDouble(d.Value),
        BooleanValue b => b.Value ? BigDecimal.One : BigDecimal.Zero,
        StringValue s => BigDecimal.TryParse(s.Value, out var parsed)
            ? parsed
            : throw new XPathException(ErrorCodes.FORG0001, $"\"{s.Value}\" is not a valid xs:decimal."),
        _ => throw CastError(value, AtomicType.Decimal),
    };

    public static BigInteger ToInteger(AtomicValue value)
    {
        switch (value)
        {
            case IntegerValue i:
                return i.Value;
            case DecimalValue d:
                return d.Value.Truncate();
            case DoubleValue d:
                if (double.IsNaN(d.Value) || double.IsInfinity(d.Value))
                {
                    throw new XPathException(ErrorCodes.FOCA0002, $"{DoubleFormat.ToXPathString(d.Value)} cannot be converted to xs:integer.");
                }

                return new BigInteger(Math.Truncate(d.Value));
            case BooleanValue b:
                return b.Value ? BigInteger.One : BigInteger.Zero;
            case StringValue s:
                {
                    var text = TrimXml(s.Value);
                    if (!IsIntegerLexical(text))
                    {
                        throw new XPathException(ErrorCodes.FORG0001, $"\"{s.Value}\" is not a valid xs:integer.");
                    }

                    return BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                }

            default:
                throw CastError(value, AtomicType.Integer);
        }
    }

    public static bool IsIntegerLexical(string text)
    {
        var start = text.Length > 0 && text[0] is '+' or '-' ? 1 : 0;
        if (start == text.Length)
        {
            return false;
        }

        for (var i = start; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool ToBoolean(AtomicValue value)
    {
        switch (value)
        {
            case BooleanValue b:
                return b.Value;
            case IntegerValue i:
                return !i.Value.IsZero;
            case DecimalValue d:
                return !d.Value.IsZero;
            case DoubleValue d:
                return d.Value != 0 && !double.IsNaN(d.Value);
            case StringValue s:
                return TrimXml(s.Value) switch
                {
                    "true" or "1" => true,
                    "false" or "0" => false,
                    _ => throw new XPathException(ErrorCodes.FORG0001, $"\"{s.Value}\" is not a valid xs:boolean."),
                };
            default:
                throw CastError(value, AtomicType.Boolean);
        }
    }

    public static DateValue ToDate(AtomicValue value)
    {
        if (value is DateValue date)
        {
            return date;
        }

        if (value is not StringValue s)
        {
            throw CastError(value, AtomicType.Date);
        }

        return TryParseDate(TrimXml(s.Value)) ?? throw new XPathException(ErrorCodes.FORG0001, $"\"{s.Value}\" is not a valid xs:date.");
    }

    private static DateValue? TryParseDate(string text)
    {
        // yyyy-mm-dd with an optional zone Z or ±hh:mm; years beyond 9999 and before 1 are not supported.
        if (text.Length < 10 || text[4] != '-' || text[7] != '-')
        {
            return null;
        }

        if (!DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return null;
        }

        var zone = text.AsSpan(10);
        if (zone.Length == 0)
        {
            return new DateValue(day, null);
        }

        if (zone is "Z")
        {
            return new DateValue(day, 0);
        }

        if (zone.Length == 6 && zone[0] is '+' or '-' && zone[3] == ':'
            && int.TryParse(zone.Slice(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            && int.TryParse(zone.Slice(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            && minutes < 60 && (hours < 14 || (hours == 14 && minutes == 0)))
        {
            return new DateValue(day, (zone[0] == '-' ? -1 : 1) * ((hours * 60) + minutes));
        }

        return null;
    }

    /// <summary>Casts an atomic value (XPath 2.0, 17.1 Casting from primitive types to primitive types).</summary>
    public static AtomicValue Cast(AtomicValue value, AtomicType target)
    {
        if (value.Type == target)
        {
            return value;
        }

        return target switch
        {
            AtomicType.String => StringValue.Of(value.Lexical),
            AtomicType.UntypedAtomic => StringValue.Untyped(value.Lexical),
            AtomicType.Double => new DoubleValue(ToDouble(value)),
            AtomicType.Decimal => new DecimalValue(ToDecimal(value)),
            AtomicType.Integer => IntegerValue.Of(ToInteger(value)),
            AtomicType.Boolean => BooleanValue.Of(ToBoolean(value)),
            AtomicType.Date => ToDate(value),
            _ => throw CastError(value, target),
        };
    }

    public static bool Castable(AtomicValue value, AtomicType target)
    {
        try
        {
            Cast(value, target);
            return true;
        }
        catch (XPathException)
        {
            return false;
        }
    }

    public static XPathException CastError(AtomicValue value, AtomicType target) =>
        new(ErrorCodes.XPTY0004, $"Casting {AtomicValue.TypeName(value.Type)} to {AtomicValue.TypeName(target)} is not allowed.");
}
