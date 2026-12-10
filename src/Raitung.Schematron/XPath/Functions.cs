using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Raitung.Schematron.XPath;

internal delegate Sequence BuiltinBody(FunctionCallExpr call, Focus focus, DynamicContext context, Sequence[] arguments);

internal sealed class BuiltinFunction(string name, BuiltinBody body) : IFunction
{
    public string Name { get; } = name;

    public Sequence Invoke(FunctionCallExpr call, Focus focus, DynamicContext context, Sequence[] arguments) => body(call, focus, context, arguments);
}

/// <summary>
/// The built-in functions of F&amp;O and XSLT that the engine supports. Arguments follow the function conversion rules:
/// atomize, cast untyped values to the expected type, check the cardinality; anything else is a type error.
/// </summary>
internal static class Functions
{
    private static readonly IFunction Matches = new BuiltinFunction("fn:matches", (call, _, context, a) =>
        Result(RegexTranslator.IsMatch(Regex(call, context, a, 1, 2, "matches"), Str(a[0], "matches"))));

    private static readonly IFunction ReplaceFunction = new BuiltinFunction("fn:replace", (call, _, context, a) =>
        Result(RegexTranslator.Replace(Regex(call, context, a, 1, 3, "replace"), Str(a[0], "replace"), Str(a[2], "replace"))));

    private static readonly IFunction TokenizeFunction = new BuiltinFunction("fn:tokenize", (call, _, context, a) =>
        Strings(RegexTranslator.Tokenize(Regex(call, context, a, 1, 2, "tokenize"), Str(a[0], "tokenize"))));

    // Peppol 3.1 pads a Luxembourg VAT checksum with a literal decimal digit picture.
    private static readonly IFunction FormatInteger = new BuiltinFunction("fn:format-integer", (_, _, _, a) =>
    {
        if (a[0].IsEmpty)
        {
            return Result(string.Empty);
        }

        var integer = RequiredInteger(a[0], "format-integer");
        var width = Str(a[1], "format-integer").Length;
        var digits = BigInteger.Abs(integer).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        return Result(integer.Sign < 0 ? "-" + digits : digits);
    });

    /// <summary>The standard library. Shared and read-only; schemas add their functions to a copy.</summary>
    public static FunctionLibrary Standard { get; } = CreateStandard();

    /// <summary>Creates the call; a regular expression given as literal is compiled now, so a bad one is a load error.</summary>
    public static FunctionCallExpr Bind(IFunction function, List<Expr> arguments, int position, string? baseUri)
    {
        if (ReferenceEquals(function, FormatInteger)
            && (arguments[1] is not LiteralExpr { Value: StringValue picture } || picture.Value.Length == 0 || !picture.Value.All(char.IsAsciiDigit)))
        {
            throw new XPathStaticException(ErrorCodes.Unsupported, "format-integer() supports literal pictures consisting of ASCII decimal digits.", arguments[1].Position);
        }

        var flagsIndex = ReferenceEquals(function, Matches) || ReferenceEquals(function, TokenizeFunction) ? 2
            : ReferenceEquals(function, ReplaceFunction) ? 3
            : -1;
        Regex? regex = null;
        if (flagsIndex > 0
            && arguments[1] is LiteralExpr { Value: StringValue pattern }
            && (arguments.Count <= flagsIndex || arguments[flagsIndex] is LiteralExpr { Value: StringValue }))
        {
            var flags = arguments.Count > flagsIndex ? ((StringValue)((LiteralExpr)arguments[flagsIndex]).Value).Value : string.Empty;
            try
            {
                regex = RegexTranslator.Compile(pattern.Value, flags);
            }
            catch (XPathException e)
            {
                throw new XPathStaticException(e.Code, e.Message, arguments[1].Position);
            }
        }

        return new FunctionCallExpr(function, arguments, position) { Regex = regex, BaseUri = baseUri };
    }

    private static Regex Regex(FunctionCallExpr call, DynamicContext context, Sequence[] arguments, int patternIndex, int flagsIndex, string function) =>
        call.Regex ?? context.GetRegex(Str(arguments[patternIndex], function), arguments.Length > flagsIndex ? Str(arguments[flagsIndex], function) : string.Empty);

    private static Sequence Result(string value) => Sequence.Of(StringValue.Of(value));

    private static Sequence Result(bool value) => Sequence.Of(value);

    private static Sequence Result(BigInteger value) => Sequence.Of(IntegerValue.Of(value));

    private static Sequence Result(AtomicValue? value) => value is null ? Sequence.Empty : Sequence.Of(value);

    private static Sequence Strings(List<string> values)
    {
        var items = new Item[values.Count];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = StringValue.Of(values[i]);
        }

        return Sequence.Of(items);
    }

    private static XPathException TypeError(string function, string message) => new(ErrorCodes.XPTY0004, $"{function}(): {message}");

    /// <summary>A parameter of type <c>xs:string?</c>: empty stays empty, untyped is accepted, anything else is a type error.</summary>
    private static string? OptString(Sequence argument, string function)
    {
        var value = Values.SingleAtomic(argument, function + "()");
        if (value is null)
        {
            return null;
        }

        return value is StringValue s ? s.Value : throw TypeError(function, $"expected xs:string, got {AtomicValue.TypeName(value.Type)}.");
    }

    private static string Str(Sequence argument, string function) => OptString(argument, function) ?? string.Empty;

    /// <summary>A parameter of a numeric type: untyped becomes <c>xs:double</c>.</summary>
    private static AtomicValue? OptNumeric(Sequence argument, string function)
    {
        var value = Values.SingleAtomic(argument, function + "()");
        if (value is null)
        {
            return null;
        }

        if (value.Type == AtomicType.UntypedAtomic)
        {
            return new DoubleValue(Values.ToDouble(value));
        }

        return value.IsNumeric ? value : throw TypeError(function, $"expected a number, got {AtomicValue.TypeName(value.Type)}.");
    }

    private static double RequiredDouble(Sequence argument, string function)
    {
        var value = OptNumeric(argument, function) ?? throw TypeError(function, "expected a number, got the empty sequence.");
        return Values.ToDouble(value);
    }

    private static BigInteger RequiredInteger(Sequence argument, string function)
    {
        var value = Values.SingleAtomic(argument, function + "()") ?? throw TypeError(function, "expected xs:integer, got the empty sequence.");
        return value switch
        {
            IntegerValue i => i.Value,
            StringValue { Type: AtomicType.UntypedAtomic } => Values.ToInteger(value),
            _ => throw TypeError(function, $"expected xs:integer, got {AtomicValue.TypeName(value.Type)}."),
        };
    }

    private static Sequence ContextOr(Focus focus, Sequence[] arguments) => arguments.Length == 0 ? Sequence.Of(focus.RequireItem()) : arguments[0];

    private static XdmNode? OptNode(Focus focus, Sequence[] arguments, string function)
    {
        if (arguments.Length == 0)
        {
            return focus.RequireItem() as XdmNode ?? throw TypeError(function, "the context item is not a node.");
        }

        return arguments[0].Count switch
        {
            0 => null,
            1 when arguments[0][0] is XdmNode node => node,
            _ => throw TypeError(function, "expected at most one node."),
        };
    }

    /// <summary>The string value of the context item, for the zero-argument forms of string functions.</summary>
    private static string ContextString(Focus focus) => Values.Atomize(focus.RequireItem()).Lexical;

    private static int[] CodePoints(string s)
    {
        var result = new List<int>(s.Length);
        foreach (var rune in s.EnumerateRunes())
        {
            result.Add(rune.Value);
        }

        return [.. result];
    }

    private static string FromCodePoints(IEnumerable<int> codePoints)
    {
        var builder = new StringBuilder();
        foreach (var codePoint in codePoints)
        {
            if (!(codePoint is 0x9 or 0xA or 0xD or (>= 0x20 and <= 0xD7FF) or (>= 0xE000 and <= 0xFFFD) or (>= 0x10000 and <= 0x10FFFF)))
            {
                throw new XPathException(ErrorCodes.FOCH0001, $"Code point {codePoint} is not a valid XML character.");
            }

            builder.Append(char.ConvertFromUtf32(codePoint));
        }

        return builder.ToString();
    }

    public static string NormalizeSpace(string s)
    {
        var builder = new StringBuilder(s.Length);
        var pendingSpace = false;
        foreach (var c in s)
        {
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                pendingSpace = builder.Length > 0;
            }
            else
            {
                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// fn:upper-case with the full Unicode case mapping. .NET only has the simple 1:1 mapping; the difference that
    /// occurs in invoices (ß becomes SS) is added. Other special cases of SpecialCasing.txt are not.
    /// </summary>
    private static string UpperCase(string s) => s.ToUpperInvariant().Replace("ß", "SS", StringComparison.Ordinal);

    private static string NodeName(XdmNode node, bool local) => node.Kind switch
    {
        XdmNodeKind.Element or XdmNodeKind.Attribute => local ? node.LocalName : node.QualifiedName,
        XdmNodeKind.ProcessingInstruction => node.LocalName,
        _ => string.Empty,
    };

    /// <summary>fn:round: halves go towards positive infinity, so round(-2.5) is -2 and round(2.5) is 3.</summary>
    public static AtomicValue Round(AtomicValue value)
    {
        switch (value)
        {
            case IntegerValue:
                return value;
            case DecimalValue d:
                return new DecimalValue(BigDecimal.FromInteger((d.Value + BigDecimal.Create(5, 1)).Floor()));
            default:
                {
                    var x = ((DoubleValue)value).Value;
                    if (double.IsNaN(x) || double.IsInfinity(x) || x == 0 || Math.Abs(x) >= 4503599627370496d)
                    {
                        return value;
                    }

                    if (x is >= -0.5 and < 0)
                    {
                        return new DoubleValue(-0.0);
                    }

                    // Not floor(x + 0.5): for 0.49999999999999994 the addition alone already rounds up to 1.
                    var floor = Math.Floor(x);
                    return new DoubleValue(x - floor >= 0.5 ? floor + 1 : floor);
                }
        }
    }

    private static AtomicValue RoundHalfToEven(AtomicValue value, int precision)
    {
        switch (value)
        {
            case IntegerValue i when precision >= 0:
                return i;
            case DoubleValue d:
                {
                    if (double.IsNaN(d.Value) || double.IsInfinity(d.Value) || d.Value == 0)
                    {
                        return d;
                    }

                    var rounded = RoundHalfToEven(BigDecimal.FromDouble(d.Value), precision);
                    return new DoubleValue(rounded.ToDouble());
                }

            default:
                {
                    var rounded = RoundHalfToEven(Values.ToDecimal(value), precision);
                    return value is IntegerValue ? IntegerValue.Of(rounded.Truncate()) : new DecimalValue(rounded);
                }
        }
    }

    private static BigDecimal RoundHalfToEven(BigDecimal value, int precision)
    {
        if (value.Scale <= precision)
        {
            return value;
        }

        var divisor = BigInteger.Pow(10, value.Scale - precision);
        var quotient = BigInteger.DivRem(value.Unscaled, divisor, out var remainder);
        var twice = BigInteger.Abs(remainder) * 2;
        var comparison = twice.CompareTo(divisor);
        if (comparison > 0 || (comparison == 0 && !quotient.IsEven))
        {
            quotient += value.Sign;
        }

        return BigDecimal.Create(quotient, precision);
    }

    private static AtomicValue? Sum(Sequence sequence, string function)
    {
        AtomicValue? total = null;
        foreach (var item in sequence)
        {
            var value = Values.Atomize(item);

            // Untyped values become xs:double: sum() over amounts from the document computes in binary, not in decimal.
            var number = value.Type == AtomicType.UntypedAtomic ? new DoubleValue(Values.ToDouble(value)) : value;
            if (!number.IsNumeric)
            {
                throw new XPathException(ErrorCodes.FORG0006, $"{function}() over {AtomicValue.TypeName(number.Type)} is not supported.");
            }

            total = total is null ? number : Operators.Arithmetic(ArithmeticOperator.Add, total, number);
        }

        return total;
    }

    private static Sequence MinMax(Sequence sequence, bool max, string function)
    {
        var values = new List<AtomicValue>(sequence.Count);
        var anyDouble = false;
        foreach (var item in sequence)
        {
            var value = Values.Atomize(item);
            if (value.Type == AtomicType.UntypedAtomic)
            {
                value = new DoubleValue(Values.ToDouble(value));
            }

            anyDouble |= value is DoubleValue;
            values.Add(value);
        }

        if (values.Count == 0)
        {
            return Sequence.Empty;
        }

        if (anyDouble)
        {
            for (var i = 0; i < values.Count; i++)
            {
                if (!values[i].IsNumeric)
                {
                    throw new XPathException(ErrorCodes.FORG0006, $"{function}() over mixed types.");
                }

                values[i] = values[i] is DoubleValue ? values[i] : new DoubleValue(Values.ToDouble(values[i]));
                if (double.IsNaN(((DoubleValue)values[i]).Value))
                {
                    return Sequence.Of(DoubleValue.NaN);
                }
            }
        }

        var best = values[0];
        for (var i = 1; i < values.Count; i++)
        {
            int? ordering;
            try
            {
                ordering = Operators.Compare(values[i], best);
            }
            catch (XPathException)
            {
                throw new XPathException(ErrorCodes.FORG0006, $"{function}() over values that cannot be compared.");
            }

            if (max ? ordering > 0 : ordering < 0)
            {
                best = values[i];
            }
        }

        if (best.Type is AtomicType.Boolean)
        {
            throw new XPathException(ErrorCodes.FORG0006, $"{function}() over xs:boolean is not defined.");
        }

        return Sequence.Of(best);
    }

    /// <summary>The equality of distinct-values and index-of: untyped as string, NaN equal to itself, incomparable types unequal.</summary>
    private static bool AtomicEqual(AtomicValue a, AtomicValue b)
    {
        a = a.Type == AtomicType.UntypedAtomic ? StringValue.Of(((StringValue)a).Value) : a;
        b = b.Type == AtomicType.UntypedAtomic ? StringValue.Of(((StringValue)b).Value) : b;
        if (a.IsNumeric != b.IsNumeric || (!a.IsNumeric && a.Type != b.Type))
        {
            return false;
        }

        if (a is DoubleValue da && b is DoubleValue db && double.IsNaN(da.Value) && double.IsNaN(db.Value))
        {
            return true;
        }

        return Operators.Compare(a, b) == 0;
    }

    private static Sequence Constructor(Sequence argument, AtomicType target, string name)
    {
        var value = Values.SingleAtomic(argument, name + "()");
        return value is null ? Sequence.Empty : Sequence.Of(Values.Cast(value, target));
    }

    private static Sequence Document(FunctionCallExpr call, DynamicContext context, Sequence argument, string function)
    {
        var documents = context.Documents ?? throw new XPathException(ErrorCodes.FODC0002, $"{function}(): no documents are available.");
        var result = new List<Item>();
        foreach (var item in argument)
        {
            var uri = Values.Atomize(item);
            if (!uri.IsStringLike)
            {
                throw TypeError(function, $"expected a URI, got {AtomicValue.TypeName(uri.Type)}.");
            }

            result.Add(documents.Load(call.BaseUri, ((StringValue)uri).Value).Root);
        }

        return NodeOrder.Sort(result);
    }

    private static Sequence Subsequence(Sequence sequence, double start, double length)
    {
        var first = RoundDouble(start);
        var end = double.IsPositiveInfinity(length) ? double.PositiveInfinity : first + RoundDouble(length);
        var result = new List<Item>();
        for (var p = 1; p <= sequence.Count; p++)
        {
            if (p >= first && p < end)
            {
                result.Add(sequence[p - 1]);
            }
        }

        return Sequence.Of(result);
    }

    private static double RoundDouble(double value) => ((DoubleValue)Round(new DoubleValue(value))).Value;

    private static FunctionLibrary CreateStandard()
    {
        var library = new FunctionLibrary();
        void Fn(string name, int min, int max, BuiltinBody body) =>
            library.Add(StaticContext.FunctionNamespace, name, min, max, new BuiltinFunction("fn:" + name, body));

        // Booleans and cardinality
        Fn("true", 0, 0, (_, _, _, _) => Sequence.True);
        Fn("false", 0, 0, (_, _, _, _) => Sequence.False);
        Fn("not", 1, 1, (_, _, _, a) => Result(!Values.EffectiveBoolean(a[0])));
        Fn("boolean", 1, 1, (_, _, _, a) => Result(Values.EffectiveBoolean(a[0])));
        Fn("exists", 1, 1, (_, _, _, a) => Result(!a[0].IsEmpty));
        Fn("empty", 1, 1, (_, _, _, a) => Result(a[0].IsEmpty));
        Fn("count", 1, 1, (_, _, _, a) => Result(new BigInteger(a[0].Count)));
        Fn("last", 0, 0, (_, f, _, _) => Result(new BigInteger(f.RequireItem() is not null ? f.Size : 0)));
        Fn("position", 0, 0, (_, f, _, _) => Result(new BigInteger(f.RequireItem() is not null ? f.Position : 0)));
        Fn("exactly-one", 1, 1, (_, _, _, a) => a[0].Count == 1 ? a[0] : throw new XPathException(ErrorCodes.FORG0005, $"exactly-one() got {a[0].Count} items."));
        Fn("zero-or-one", 1, 1, (_, _, _, a) => a[0].Count <= 1 ? a[0] : throw new XPathException(ErrorCodes.FORG0003, $"zero-or-one() got {a[0].Count} items."));
        Fn("one-or-more", 1, 1, (_, _, _, a) => a[0].Count >= 1 ? a[0] : throw new XPathException(ErrorCodes.FORG0004, "one-or-more() got the empty sequence."));

        // Numbers
        library.Add(StaticContext.FunctionNamespace, "format-integer", 2, 2, FormatInteger);
        Fn("sum", 1, 2, (_, _, _, a) => Sum(a[0], "sum") is { } total ? Sequence.Of(total) : a.Length > 1 ? a[1] : Result(BigInteger.Zero));
        Fn("avg", 1, 1, (_, _, _, a) => Sum(a[0], "avg") is { } total
            ? Sequence.Of(Operators.Arithmetic(ArithmeticOperator.Divide, total, IntegerValue.Of(a[0].Count)))
            : Sequence.Empty);
        Fn("min", 1, 1, (_, _, _, a) => MinMax(a[0], max: false, "min"));
        Fn("max", 1, 1, (_, _, _, a) => MinMax(a[0], max: true, "max"));
        Fn("round", 1, 1, (_, _, _, a) => Result(OptNumeric(a[0], "round") is { } v ? Round(v) : null));
        Fn("round-half-to-even", 1, 2, (_, _, _, a) =>
        {
            var precision = a.Length > 1 ? (int)RequiredInteger(a[1], "round-half-to-even") : 0;
            return Result(OptNumeric(a[0], "round-half-to-even") is { } v ? RoundHalfToEven(v, precision) : null);
        });
        Fn("abs", 1, 1, (_, _, _, a) => Result(OptNumeric(a[0], "abs") switch
        {
            null => null,
            IntegerValue i => IntegerValue.Of(BigInteger.Abs(i.Value)),
            DecimalValue d => new DecimalValue(d.Value.Sign < 0 ? -d.Value : d.Value),
            var d => new DoubleValue(Math.Abs(((DoubleValue)d).Value)),
        }));
        Fn("floor", 1, 1, (_, _, _, a) => Result(OptNumeric(a[0], "floor") switch
        {
            null => null,
            IntegerValue i => i,
            DecimalValue d => new DecimalValue(BigDecimal.FromInteger(d.Value.Floor())),
            var d => new DoubleValue(Math.Floor(((DoubleValue)d).Value)),
        }));
        Fn("ceiling", 1, 1, (_, _, _, a) => Result(OptNumeric(a[0], "ceiling") switch
        {
            null => null,
            IntegerValue i => i,
            DecimalValue d => new DecimalValue(BigDecimal.FromInteger(d.Value.Ceiling())),
            var d => new DoubleValue(Math.Ceiling(((DoubleValue)d).Value)),
        }));
        Fn("number", 0, 1, (_, f, _, a) =>
        {
            var value = Values.SingleAtomic(ContextOr(f, a), "number()");
            if (value is null)
            {
                return Sequence.Of(DoubleValue.NaN);
            }

            try
            {
                return Sequence.Of(new DoubleValue(Values.ToDouble(value)));
            }
            catch (XPathException)
            {
                return Sequence.Of(DoubleValue.NaN);
            }
        });

        // Strings
        Fn("string", 0, 1, (_, f, _, a) =>
        {
            var value = Values.SingleAtomic(ContextOr(f, a), "string()");
            return Result(value is null ? string.Empty : value.Lexical);
        });
        Fn("concat", 2, int.MaxValue, (_, _, _, a) =>
        {
            var builder = new StringBuilder();
            foreach (var argument in a)
            {
                if (Values.SingleAtomic(argument, "concat()") is { } value)
                {
                    builder.Append(value.Lexical);
                }
            }

            return Result(builder.ToString());
        });
        Fn("string-length", 0, 1, (_, f, _, a) =>
            Result(new BigInteger(CodePoints(a.Length == 0 ? ContextString(f) : Str(a[0], "string-length")).Length)));
        Fn("normalize-space", 0, 1, (_, f, _, a) => Result(NormalizeSpace(a.Length == 0 ? ContextString(f) : Str(a[0], "normalize-space"))));
        Fn("upper-case", 1, 1, (_, _, _, a) => Result(UpperCase(Str(a[0], "upper-case"))));
        Fn("lower-case", 1, 1, (_, _, _, a) => Result(Str(a[0], "lower-case").ToLowerInvariant()));
        Fn("contains", 2, 2, (_, _, _, a) => Result(Str(a[0], "contains").Contains(Str(a[1], "contains"), StringComparison.Ordinal)));
        Fn("starts-with", 2, 2, (_, _, _, a) => Result(Str(a[0], "starts-with").StartsWith(Str(a[1], "starts-with"), StringComparison.Ordinal)));
        Fn("ends-with", 2, 2, (_, _, _, a) => Result(Str(a[0], "ends-with").EndsWith(Str(a[1], "ends-with"), StringComparison.Ordinal)));
        Fn("substring-before", 2, 2, (_, _, _, a) =>
        {
            var text = Str(a[0], "substring-before");
            var index = text.IndexOf(Str(a[1], "substring-before"), StringComparison.Ordinal);
            return Result(index < 0 ? string.Empty : text[..index]);
        });
        Fn("substring-after", 2, 2, (_, _, _, a) =>
        {
            var text = Str(a[0], "substring-after");
            var search = Str(a[1], "substring-after");
            var index = text.IndexOf(search, StringComparison.Ordinal);
            return Result(index < 0 ? string.Empty : text[(index + search.Length)..]);
        });
        Fn("substring", 2, 3, (_, _, _, a) =>
        {
            var points = CodePoints(Str(a[0], "substring"));
            var start = RoundDouble(RequiredDouble(a[1], "substring"));
            var end = a.Length > 2 ? start + RoundDouble(RequiredDouble(a[2], "substring")) : double.PositiveInfinity;
            var selected = new List<int>();
            for (var p = 1; p <= points.Length; p++)
            {
                if (p >= start && p < end)
                {
                    selected.Add(points[p - 1]);
                }
            }

            return Result(FromCodePoints(selected));
        });
        Fn("translate", 3, 3, (_, _, _, a) =>
        {
            var from = CodePoints(Str(a[1], "translate"));
            var to = CodePoints(Str(a[2], "translate"));
            var result = new List<int>();
            foreach (var codePoint in CodePoints(Str(a[0], "translate")))
            {
                var index = Array.IndexOf(from, codePoint);
                if (index < 0)
                {
                    result.Add(codePoint);
                }
                else if (index < to.Length)
                {
                    result.Add(to[index]);
                }
            }

            return Result(FromCodePoints(result));
        });
        Fn("string-join", 2, 2, (_, _, _, a) =>
        {
            var parts = new List<string>(a[0].Count);
            foreach (var item in a[0])
            {
                parts.Add(Values.Atomize(item) is StringValue s ? s.Value : throw TypeError("string-join", "expected xs:string*."));
            }

            return Result(string.Join(Str(a[1], "string-join"), parts));
        });
        Fn("compare", 2, 2, (_, _, _, a) =>
        {
            var left = OptString(a[0], "compare");
            var right = OptString(a[1], "compare");
            return left is null || right is null ? Sequence.Empty : Result(new BigInteger(Math.Sign(string.CompareOrdinal(left, right))));
        });
        Fn("string-to-codepoints", 1, 1, (_, _, _, a) =>
        {
            var points = CodePoints(Str(a[0], "string-to-codepoints"));
            var items = new Item[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                items[i] = IntegerValue.Of(points[i]);
            }

            return Sequence.Of(items);
        });
        Fn("codepoints-to-string", 1, 1, (_, _, _, a) =>
        {
            var points = new List<int>(a[0].Count);
            foreach (var item in a[0])
            {
                var value = Values.Atomize(item);
                var number = value is IntegerValue i ? i.Value : value.Type == AtomicType.UntypedAtomic ? Values.ToInteger(value) : throw TypeError("codepoints-to-string", "expected xs:integer*.");
                points.Add(number >= 0 && number <= 0x10FFFF ? (int)number : throw new XPathException(ErrorCodes.FOCH0001, $"Code point {number} is not valid."));
            }

            return Result(FromCodePoints(points));
        });

        // Regular expressions
        library.Add(StaticContext.FunctionNamespace, "matches", 2, 3, Matches);
        library.Add(StaticContext.FunctionNamespace, "replace", 3, 4, ReplaceFunction);
        library.Add(StaticContext.FunctionNamespace, "tokenize", 2, 3, TokenizeFunction);

        // Sequences
        Fn("distinct-values", 1, 1, (_, _, _, a) =>
        {
            var result = new List<Item>();
            foreach (var item in a[0])
            {
                var value = Values.Atomize(item);
                if (!result.Exists(existing => AtomicEqual((AtomicValue)existing, value)))
                {
                    result.Add(value);
                }
            }

            return Sequence.Of(result);
        });
        Fn("index-of", 2, 2, (_, _, _, a) =>
        {
            var search = Values.SingleAtomic(a[1], "index-of()") ?? throw TypeError("index-of", "the search value is empty.");
            var result = new List<Item>();
            var values = Values.Atomize(a[0]);
            for (var i = 0; i < values.Count; i++)
            {
                if (AtomicEqual(values[i], search))
                {
                    result.Add(IntegerValue.Of(i + 1));
                }
            }

            return Sequence.Of(result);
        });
        Fn("reverse", 1, 1, (_, _, _, a) =>
        {
            var items = a[0].ToList();
            items.Reverse();
            return Sequence.Of(items);
        });
        Fn("subsequence", 2, 3, (_, _, _, a) =>
            Subsequence(a[0], RequiredDouble(a[1], "subsequence"), a.Length > 2 ? RequiredDouble(a[2], "subsequence") : double.PositiveInfinity));
        Fn("data", 1, 1, (_, _, _, a) =>
        {
            var values = Values.Atomize(a[0]);
            return Sequence.Of(values.ConvertAll(v => (Item)v));
        });

        // Nodes
        Fn("name", 0, 1, (_, f, _, a) => Result(OptNode(f, a, "name") is { } node ? NodeName(node, local: false) : string.Empty));
        Fn("local-name", 0, 1, (_, f, _, a) => Result(OptNode(f, a, "local-name") is { } node ? NodeName(node, local: true) : string.Empty));
        Fn("namespace-uri", 0, 1, (_, f, _, a) => Result(OptNode(f, a, "namespace-uri") is { Kind: XdmNodeKind.Element or XdmNodeKind.Attribute } node ? node.NamespaceUri : string.Empty));
        Fn("root", 0, 1, (_, f, _, a) => OptNode(f, a, "root") is { } node ? Sequence.Of(node.TreeRoot) : Sequence.Empty);

        // Dates
        Fn("year-from-date", 1, 1, (_, _, _, a) => Values.SingleAtomic(a[0], "year-from-date()") is { } v ? Result(new BigInteger(Values.ToDate(DateArgument(v, "year-from-date")).Date.Year)) : Sequence.Empty);
        Fn("month-from-date", 1, 1, (_, _, _, a) => Values.SingleAtomic(a[0], "month-from-date()") is { } v ? Result(new BigInteger(Values.ToDate(DateArgument(v, "month-from-date")).Date.Month)) : Sequence.Empty);
        Fn("day-from-date", 1, 1, (_, _, _, a) => Values.SingleAtomic(a[0], "day-from-date()") is { } v ? Result(new BigInteger(Values.ToDate(DateArgument(v, "day-from-date")).Date.Day)) : Sequence.Empty);

        // Documents supplied with the rules (code lists). The document source decides what is reachable.
        Fn("doc", 1, 1, (call, _, context, a) => a[0].IsEmpty ? Sequence.Empty : Document(call, context, Sequence.Of(Values.SingleAtomic(a[0], "doc()")!), "doc"));
        Fn("document", 1, 1, (call, _, context, a) => Document(call, context, a[0], "document"));

        // Constructor functions xs:T($arg) are "$arg cast as xs:T?".
        foreach (var (name, type) in new[]
                 {
                     ("string", AtomicType.String), ("untypedAtomic", AtomicType.UntypedAtomic), ("boolean", AtomicType.Boolean),
                     ("integer", AtomicType.Integer), ("decimal", AtomicType.Decimal), ("double", AtomicType.Double), ("date", AtomicType.Date),
                 })
        {
            library.Add(StaticContext.SchemaNamespace, name, 1, 1, new BuiltinFunction("xs:" + name, (_, _, _, a) => Constructor(a[0], type, "xs:" + name)));
        }

        return library;
    }

    private static AtomicValue DateArgument(AtomicValue value, string function) =>
        value is DateValue || value.Type == AtomicType.UntypedAtomic ? value : throw TypeError(function, $"expected xs:date, got {AtomicValue.TypeName(value.Type)}.");
}
