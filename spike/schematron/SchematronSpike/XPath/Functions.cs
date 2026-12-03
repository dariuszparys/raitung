using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace SchematronSpike.XPath;

public sealed class FunctionDefinition(string namespaceUri, string localName, int minArguments, int maxArguments, Func<Focus, List<object>[], List<object>> implementation)
{
    public string NamespaceUri { get; } = namespaceUri;
    public string LocalName { get; } = localName;
    public int MinArguments { get; } = minArguments;
    public int MaxArguments { get; } = maxArguments;
    public Func<Focus, List<object>[], List<object>> Implementation { get; } = implementation;
}

/// <summary>
/// The functions found in the inventory of the rule files. Arguments are handled by the "function conversion rules":
/// atomize, cast untyped values to the expected type, check the cardinality.
/// </summary>
public sealed class FunctionLibrary
{
    private readonly List<FunctionDefinition> _functions = [];

    public FunctionDefinition? Find(string namespaceUri, string localName, int arity) =>
        _functions.FirstOrDefault(f => f.NamespaceUri == namespaceUri && f.LocalName == localName && arity >= f.MinArguments && arity <= f.MaxArguments);

    public void Add(FunctionDefinition function) => _functions.Add(function);

    public IEnumerable<string> Names => _functions.Select(f => (f.NamespaceUri == StaticContext.SchemaNamespace ? "xs:" : "") + f.LocalName).Distinct();

    private void Fn(string name, int min, int max, Func<Focus, List<object>[], List<object>> implementation) =>
        _functions.Add(new FunctionDefinition(StaticContext.FunctionNamespace, name, min, max, implementation));

    private static List<object> Result(string s) => Conv.One(Atomic.Str(s));

    private static List<object> Result(bool b) => Conv.One(Atomic.Bool(b));

    private static List<object> Result(BigInteger i) => Conv.One(Atomic.Int(i));

    private static XPathDynamicException TypeError(string function, string message) => new("XPTY0004", $"{function}(): {message}");

    /// <summary>Parameter of type xs:string?: empty stays empty, several values or numbers are a type error.</summary>
    private static string? OptString(List<object> argument, string function)
    {
        var value = Evaluator.SingleAtomic(argument, function + "()");
        if (value is null)
        {
            return null;
        }

        return value.IsStringLike ? (string)value.Value : throw TypeError(function, $"expected xs:string, got xs:{Atomic.TypeName(value.Type)}.");
    }

    private static string Str(List<object> argument, string function) => OptString(argument, function) ?? "";

    /// <summary>Parameter of type numeric?: untyped becomes xs:double.</summary>
    private static Atomic? OptNumeric(List<object> argument, string function)
    {
        var value = Evaluator.SingleAtomic(argument, function + "()");
        if (value is null)
        {
            return null;
        }

        if (value.Type == XsType.UntypedAtomic)
        {
            return Atomic.Dbl(Conv.ToDouble(value));
        }

        return value.IsNumeric ? value : throw TypeError(function, $"expected a number, got xs:{Atomic.TypeName(value.Type)}.");
    }

    private static double RequiredDouble(List<object> argument, string function)
    {
        var value = OptNumeric(argument, function) ?? throw TypeError(function, "expected a number, got the empty sequence.");
        return Conv.ToDouble(value);
    }

    private static List<object> ContextOr(Focus focus, List<object>[] arguments) =>
        arguments.Length == 0 ? Conv.One(focus.RequireItem()) : arguments[0];

    private static XObject? OptNode(Focus focus, List<object>[] arguments, string function)
    {
        var sequence = ContextOr(focus, arguments);
        return sequence.Count switch
        {
            0 => null,
            1 when sequence[0] is XObject node => node,
            _ => throw TypeError(function, "expected at most one node."),
        };
    }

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
                throw new XPathDynamicException("FOCH0001", $"Code point {codePoint} is not a valid XML character.");
            }

            builder.Append(char.ConvertFromUtf32(codePoint));
        }

        return builder.ToString();
    }

    private static string NormalizeSpace(string s)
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
    /// fn:upper-case with Unicode full case mapping. .NET only has the simple 1:1 mapping; the most common
    /// difference (ß → SS) is added here, the other special cases from SpecialCasing.txt are missing in the spike.
    /// </summary>
    private static string UpperCase(string s) => s.ToUpperInvariant().Replace("ß", "SS", StringComparison.Ordinal);

    private static string NodeName(XObject node, bool local)
    {
        switch (node)
        {
            case XElement element:
                if (local)
                {
                    return element.Name.LocalName;
                }

                var prefix = element.GetPrefixOfNamespace(element.Name.Namespace);
                return string.IsNullOrEmpty(prefix) ? element.Name.LocalName : $"{prefix}:{element.Name.LocalName}";
            case XAttribute attribute:
                if (local || attribute.Name.Namespace == XNamespace.None)
                {
                    return attribute.Name.LocalName;
                }

                var attributePrefix = attribute.Parent?.GetPrefixOfNamespace(attribute.Name.Namespace);
                return string.IsNullOrEmpty(attributePrefix) ? attribute.Name.LocalName : $"{attributePrefix}:{attribute.Name.LocalName}";
            case XProcessingInstruction instruction:
                return instruction.Target;
            default:
                return "";
        }
    }

    /// <summary>fn:round: halves go towards +∞, so round(-2.5) = -2 and round(2.5) = 3.</summary>
    public static Atomic Round(Atomic value)
    {
        switch (value.Type)
        {
            case XsType.Integer:
                return value;
            case XsType.Decimal:
                return Atomic.Dec(Dec.FromInteger(Dec.Floor(Dec.Add((decimal)value.Value, 0.5m))));
            default:
                var d = (double)value.Value;
                if (double.IsNaN(d) || double.IsInfinity(d) || d == 0 || Math.Abs(d) >= 4503599627370496d)
                {
                    return value;
                }

                if (d is >= -0.5 and < 0)
                {
                    return Atomic.Dbl(-0.0);
                }

                // Not floor(d + 0.5): for 0.49999999999999994 the addition itself already rounds to 1.
                var floor = Math.Floor(d);
                return Atomic.Dbl(d - floor >= 0.5 ? floor + 1 : floor);
        }
    }

    private static List<object> Sum(List<object> sequence, List<object>? zero)
    {
        var values = Conv.Atomize(sequence);
        if (values.Count == 0)
        {
            return zero ?? Conv.One(Atomic.Int(BigInteger.Zero));
        }

        Atomic? total = null;
        foreach (var value in values)
        {
            // Untyped values become xs:double: sum() over amounts from the document computes in binary, not in decimal.
            var number = value.Type == XsType.UntypedAtomic ? Atomic.Dbl(Conv.ToDouble(value)) : value;
            if (!number.IsNumeric)
            {
                throw new XPathDynamicException("FORG0006", $"sum() over xs:{Atomic.TypeName(number.Type)} is not defined.");
            }

            total = total is null ? number : Arithmetic.Compute("+", total, number);
        }

        return Conv.One(total!);
    }

    private static List<object> MinMax(List<object> sequence, bool max, string function)
    {
        var values = Conv.Atomize(sequence).Select(v => v.Type == XsType.UntypedAtomic ? Atomic.Dbl(Conv.ToDouble(v)) : v).ToList();
        if (values.Count == 0)
        {
            return Conv.Empty;
        }

        var best = values[0];
        if (values.Any(v => v.IsNumeric) && values.Any(v => v.Type == XsType.Double))
        {
            values = values.ConvertAll(v => Atomic.Dbl(Conv.ToDouble(v)));
            best = values[0];
        }

        foreach (var value in values.Skip(1))
        {
            var ordering = Conv.Compare(value, best) ?? throw new XPathDynamicException("FORG0006", $"{function}() with NaN is not supported in the spike.");
            if (max ? ordering > 0 : ordering < 0)
            {
                best = value;
            }
        }

        return Conv.One(best);
    }

    private static bool DeepEqualAtomic(Atomic a, Atomic b)
    {
        a = a.Type == XsType.UntypedAtomic ? Atomic.Str((string)a.Value) : a;
        b = b.Type == XsType.UntypedAtomic ? Atomic.Str((string)b.Value) : b;
        if (a.IsNumeric != b.IsNumeric || (!a.IsNumeric && a.Type != b.Type))
        {
            return false;
        }

        if (a.Type == XsType.Double && b.Type == XsType.Double && double.IsNaN((double)a.Value) && double.IsNaN((double)b.Value))
        {
            return true;
        }

        return Conv.Compare(a, b) == 0;
    }

    private static List<object> Constructor(List<object> argument, XsType target, string name)
    {
        var value = Evaluator.SingleAtomic(argument, name + "()");
        return value is null ? Conv.Empty : Conv.One(Conv.Cast(value, target));
    }

    public static FunctionLibrary CreateStandard()
    {
        var library = new FunctionLibrary();

        // Booleans and cardinality
        library.Fn("true", 0, 0, (_, _) => Result(true));
        library.Fn("false", 0, 0, (_, _) => Result(false));
        library.Fn("not", 1, 1, (_, a) => Result(!Conv.EffectiveBoolean(a[0])));
        library.Fn("boolean", 1, 1, (_, a) => Result(Conv.EffectiveBoolean(a[0])));
        library.Fn("exists", 1, 1, (_, a) => Result(a[0].Count > 0));
        library.Fn("empty", 1, 1, (_, a) => Result(a[0].Count == 0));
        library.Fn("count", 1, 1, (_, a) => Result(new BigInteger(a[0].Count)));
        library.Fn("last", 0, 0, (f, _) => Result(new BigInteger(f.Size)));
        library.Fn("position", 0, 0, (f, _) => Result(new BigInteger(f.Position)));

        // Numbers
        library.Fn("sum", 1, 2, (_, a) => Sum(a[0], a.Length > 1 ? a[1] : null));
        library.Fn("min", 1, 1, (_, a) => MinMax(a[0], max: false, "min"));
        library.Fn("max", 1, 1, (_, a) => MinMax(a[0], max: true, "max"));
        library.Fn("round", 1, 1, (_, a) => OptNumeric(a[0], "round") is { } v ? Conv.One(Round(v)) : Conv.Empty);
        library.Fn("abs", 1, 1, (_, a) => OptNumeric(a[0], "abs") is not { } v
            ? Conv.Empty
            : Conv.One(v.Type switch
            {
                XsType.Integer => Atomic.Int(BigInteger.Abs((BigInteger)v.Value)),
                XsType.Decimal => Atomic.Dec(Math.Abs((decimal)v.Value)),
                _ => Atomic.Dbl(Math.Abs((double)v.Value)),
            }));
        library.Fn("floor", 1, 1, (_, a) => OptNumeric(a[0], "floor") is not { } v
            ? Conv.Empty
            : Conv.One(v.Type switch
            {
                XsType.Integer => v,
                XsType.Decimal => Atomic.Dec(Dec.FromInteger(Dec.Floor((decimal)v.Value))),
                _ => Atomic.Dbl(Math.Floor((double)v.Value)),
            }));
        library.Fn("ceiling", 1, 1, (_, a) => OptNumeric(a[0], "ceiling") is not { } v
            ? Conv.Empty
            : Conv.One(v.Type switch
            {
                XsType.Integer => v,
                XsType.Decimal => Atomic.Dec(Dec.FromInteger(-Dec.Floor(-(decimal)v.Value))),
                _ => Atomic.Dbl(Math.Ceiling((double)v.Value)),
            }));
        library.Fn("number", 0, 1, (f, a) =>
        {
            var value = Evaluator.SingleAtomic(ContextOr(f, a), "number()");
            if (value is null)
            {
                return Conv.One(Atomic.Dbl(double.NaN));
            }

            try
            {
                return Conv.One(Atomic.Dbl(Conv.ToDouble(value)));
            }
            catch (XPathDynamicException)
            {
                return Conv.One(Atomic.Dbl(double.NaN));
            }
        });

        // Strings
        library.Fn("string", 0, 1, (f, a) =>
        {
            var value = Evaluator.SingleAtomic(ContextOr(f, a), "string()");
            return Result(value is null ? "" : Conv.Lexical(value));
        });
        library.Fn("concat", 2, int.MaxValue, (_, a) =>
        {
            var builder = new StringBuilder();
            foreach (var argument in a)
            {
                if (Evaluator.SingleAtomic(argument, "concat()") is { } value)
                {
                    builder.Append(Conv.Lexical(value));
                }
            }

            return Result(builder.ToString());
        });
        library.Fn("string-length", 0, 1, (f, a) => Result(new BigInteger(CodePoints(a.Length == 0 ? Conv.Lexical(Conv.AtomizeItem(f.RequireItem())) : Str(a[0], "string-length")).Length)));
        library.Fn("normalize-space", 0, 1, (f, a) => Result(NormalizeSpace(a.Length == 0 ? Conv.Lexical(Conv.AtomizeItem(f.RequireItem())) : Str(a[0], "normalize-space"))));
        library.Fn("upper-case", 1, 1, (_, a) => Result(UpperCase(Str(a[0], "upper-case"))));
        library.Fn("lower-case", 1, 1, (_, a) => Result(Str(a[0], "lower-case").ToLowerInvariant()));
        library.Fn("contains", 2, 2, (_, a) => Result(Str(a[0], "contains").Contains(Str(a[1], "contains"), StringComparison.Ordinal)));
        library.Fn("starts-with", 2, 2, (_, a) => Result(Str(a[0], "starts-with").StartsWith(Str(a[1], "starts-with"), StringComparison.Ordinal)));
        library.Fn("ends-with", 2, 2, (_, a) => Result(Str(a[0], "ends-with").EndsWith(Str(a[1], "ends-with"), StringComparison.Ordinal)));
        library.Fn("substring-before", 2, 2, (_, a) =>
        {
            var text = Str(a[0], "substring-before");
            var index = text.IndexOf(Str(a[1], "substring-before"), StringComparison.Ordinal);
            return Result(index < 0 ? "" : text[..index]);
        });
        library.Fn("substring-after", 2, 2, (_, a) =>
        {
            var text = Str(a[0], "substring-after");
            var search = Str(a[1], "substring-after");
            var index = text.IndexOf(search, StringComparison.Ordinal);
            return Result(index < 0 ? "" : text[(index + search.Length)..]);
        });
        library.Fn("substring", 2, 3, (_, a) =>
        {
            var points = CodePoints(Str(a[0], "substring"));
            var start = (double)Round(Atomic.Dbl(RequiredDouble(a[1], "substring"))).Value;
            var end = a.Length > 2 ? start + (double)Round(Atomic.Dbl(RequiredDouble(a[2], "substring"))).Value : double.PositiveInfinity;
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
        library.Fn("translate", 3, 3, (_, a) =>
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
        library.Fn("string-join", 2, 2, (_, a) =>
        {
            var parts = Conv.Atomize(a[0]).Select(v => v.IsStringLike ? (string)v.Value : throw TypeError("string-join", "expected xs:string*."));
            return Result(string.Join(Str(a[1], "string-join"), parts));
        });
        library.Fn("string-to-codepoints", 1, 1, (_, a) => CodePoints(Str(a[0], "string-to-codepoints")).Select(c => (object)Atomic.Int(c)).ToList());
        library.Fn("codepoints-to-string", 1, 1, (_, a) => Result(FromCodePoints(Conv.Atomize(a[0]).Select(v => (int)Conv.ToInteger(v)))));

        // Regular expressions
        library.Fn("matches", 2, 3, (f, a) =>
        {
            var regex = RegexTranslator.Compile(Str(a[1], "matches"), a.Length > 2 ? Str(a[2], "matches") : "", f.Dynamic);
            return Result(regex.IsMatch(Str(a[0], "matches")));
        });
        library.Fn("replace", 3, 4, (f, a) =>
        {
            var regex = RegexTranslator.Compile(Str(a[1], "replace"), a.Length > 3 ? Str(a[3], "replace") : "", f.Dynamic);
            return Result(RegexTranslator.Replace(regex, Str(a[0], "replace"), Str(a[2], "replace")));
        });
        library.Fn("tokenize", 2, 3, (f, a) =>
        {
            var regex = RegexTranslator.Compile(Str(a[1], "tokenize"), a.Length > 2 ? Str(a[2], "tokenize") : "", f.Dynamic);
            return RegexTranslator.Tokenize(regex, Str(a[0], "tokenize")).Select(t => (object)Atomic.Str(t)).ToList();
        });

        // Sequences
        library.Fn("distinct-values", 1, 1, (_, a) =>
        {
            var result = new List<Atomic>();
            foreach (var value in Conv.Atomize(a[0]))
            {
                if (!result.Any(existing => DeepEqualAtomic(existing, value)))
                {
                    result.Add(value);
                }
            }

            return result.ConvertAll(v => (object)v);
        });
        library.Fn("reverse", 1, 1, (_, a) => Enumerable.Reverse(a[0]).ToList());
        library.Fn("data", 1, 1, (_, a) => Conv.Atomize(a[0]).ConvertAll(v => (object)v));

        // Nodes
        library.Fn("name", 0, 1, (f, a) => Result(OptNode(f, a, "name") is { } node ? NodeName(node, local: false) : ""));
        library.Fn("local-name", 0, 1, (f, a) => Result(OptNode(f, a, "local-name") is { } node ? NodeName(node, local: true) : ""));
        library.Fn("namespace-uri", 0, 1, (f, a) => Result(OptNode(f, a, "namespace-uri") switch
        {
            XElement e => e.Name.NamespaceName,
            XAttribute at => at.Name.NamespaceName,
            _ => "",
        }));

        // Supplied documents (code lists). The resolver decides what is reachable.
        foreach (var name in new[] { "document", "doc" })
        {
            library.Fn(name, 1, 1, (f, a) => OptString(a[0], name) is { } uri ? Conv.One(f.Dynamic.DocumentResolver(uri)) : Conv.Empty);
        }

        // Constructor functions xs:T($arg) correspond to "$arg cast as xs:T?".
        foreach (var (name, type) in new[]
                 {
                     ("string", XsType.String), ("untypedAtomic", XsType.UntypedAtomic), ("boolean", XsType.Boolean), ("integer", XsType.Integer),
                     ("decimal", XsType.Decimal), ("double", XsType.Double), ("date", XsType.Date),
                 })
        {
            library.Add(new FunctionDefinition(StaticContext.SchemaNamespace, name, 1, 1, (_, a) => Constructor(a[0], type, "xs:" + name)));
        }

        return library;
    }

    public static string Format(BigInteger value) => value.ToString(CultureInfo.InvariantCulture);
}
