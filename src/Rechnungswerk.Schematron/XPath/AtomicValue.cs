using System.Globalization;
using System.Numerics;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>The atomic types the engine supports.</summary>
internal enum AtomicType
{
    UntypedAtomic,
    String,
    Boolean,
    Integer,
    Decimal,
    Double,
    Date,
}

/// <summary>An atomic value.</summary>
internal abstract class AtomicValue : Item
{
    public abstract AtomicType Type { get; }

    public bool IsNumeric => Type is AtomicType.Integer or AtomicType.Decimal or AtomicType.Double;

    public bool IsStringLike => Type is AtomicType.String or AtomicType.UntypedAtomic;

    /// <summary>The canonical lexical form (the result of casting to <c>xs:string</c>).</summary>
    public abstract string Lexical { get; }

    public static string TypeName(AtomicType type) => type switch
    {
        AtomicType.UntypedAtomic => "xs:untypedAtomic",
        AtomicType.String => "xs:string",
        AtomicType.Boolean => "xs:boolean",
        AtomicType.Integer => "xs:integer",
        AtomicType.Decimal => "xs:decimal",
        AtomicType.Double => "xs:double",
        _ => "xs:date",
    };

    public override string ToString() => $"{TypeName(Type)}({Lexical})";
}

/// <summary><c>xs:string</c> or <c>xs:untypedAtomic</c>.</summary>
internal sealed class StringValue : AtomicValue
{
    public static readonly StringValue Empty = new(string.Empty, untyped: false);

    private readonly bool _untyped;

    public StringValue(string value, bool untyped)
    {
        Value = value;
        _untyped = untyped;
    }

    public string Value { get; }

    public override AtomicType Type => _untyped ? AtomicType.UntypedAtomic : AtomicType.String;

    public override string Lexical => Value;

    public static StringValue Of(string value) => value.Length == 0 ? Empty : new StringValue(value, untyped: false);

    public static StringValue Untyped(string value) => new(value, untyped: true);
}

internal sealed class BooleanValue : AtomicValue
{
    public static readonly BooleanValue True = new(true);
    public static readonly BooleanValue False = new(false);

    private BooleanValue(bool value) => Value = value;

    public bool Value { get; }

    public override AtomicType Type => AtomicType.Boolean;

    public override string Lexical => Value ? "true" : "false";

    public static BooleanValue Of(bool value) => value ? True : False;
}

internal sealed class IntegerValue : AtomicValue
{
    private static readonly IntegerValue[] s_small = CreateSmall();

    private IntegerValue(BigInteger value) => Value = value;

    public BigInteger Value { get; }

    public override AtomicType Type => AtomicType.Integer;

    public override string Lexical => Value.ToString(CultureInfo.InvariantCulture);

    public static IntegerValue Of(BigInteger value) =>
        value >= -1 && value < s_small.Length - 1 ? s_small[(int)value + 1] : new IntegerValue(value);

    public static IntegerValue Of(long value) => Of(new BigInteger(value));

    private static IntegerValue[] CreateSmall()
    {
        var values = new IntegerValue[258];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = new IntegerValue(i - 1);
        }

        return values;
    }
}

internal sealed class DecimalValue : AtomicValue
{
    public DecimalValue(BigDecimal value) => Value = value;

    public BigDecimal Value { get; }

    public override AtomicType Type => AtomicType.Decimal;

    public override string Lexical => Value.ToString();
}

internal sealed class DoubleValue : AtomicValue
{
    public static readonly DoubleValue NaN = new(double.NaN);

    public DoubleValue(double value) => Value = value;

    public double Value { get; }

    public override AtomicType Type => AtomicType.Double;

    public override string Lexical => DoubleFormat.ToXPathString(Value);
}

/// <summary><c>xs:date</c>: a date with an optional time zone offset in minutes.</summary>
internal sealed class DateValue : AtomicValue
{
    public DateValue(DateOnly date, int? offsetMinutes)
    {
        Date = date;
        OffsetMinutes = offsetMinutes;
    }

    public DateOnly Date { get; }

    public int? OffsetMinutes { get; }

    public override AtomicType Type => AtomicType.Date;

    /// <summary>The start of the day in UTC; a date without zone is taken as UTC (the implicit time zone).</summary>
    public DateTime Utc => Date.ToDateTime(TimeOnly.MinValue).AddMinutes(-(OffsetMinutes ?? 0));

    public override string Lexical
    {
        get
        {
            var text = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return OffsetMinutes switch
            {
                null => text,
                0 => text + "Z",
                var offset => text + (offset < 0 ? "-" : "+") + TimeSpan.FromMinutes(Math.Abs(offset.Value)).ToString(@"hh\:mm", CultureInfo.InvariantCulture),
            };
        }
    }
}
