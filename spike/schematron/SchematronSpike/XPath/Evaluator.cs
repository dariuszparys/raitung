using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SchematronSpike.XPath;

public sealed class VarScope
{
    private readonly Func<List<object>>? _thunk;
    private List<object>? _value;
    private bool _evaluating;

    public VarScope(string name, List<object> value, VarScope? parent)
    {
        Name = name;
        _value = value;
        Parent = parent;
    }

    /// <summary>Global variable: as in XSLT it is computed on first use and may refer forward.</summary>
    public VarScope(string name, Func<List<object>> thunk, VarScope? parent)
    {
        Name = name;
        _thunk = thunk;
        Parent = parent;
    }

    public string Name { get; }
    public VarScope? Parent { get; }

    public List<object> Value
    {
        get
        {
            if (_value is null)
            {
                if (_evaluating)
                {
                    throw new XPathDynamicException("XTDE0640", $"Variable ${Name} depends on itself.");
                }

                _evaluating = true;
                try
                {
                    _value = _thunk!();
                }
                finally
                {
                    _evaluating = false;
                }
            }

            return _value;
        }
    }
}

/// <summary>Document order for LINQ to XML, which does not order attributes.</summary>
public sealed class NodeOrder
{
    private readonly Dictionary<XObject, long> _index = new(ReferenceEqualityComparer.Instance);
    private long _documents;

    public long Of(XObject node)
    {
        if (!_index.TryGetValue(node, out var order))
        {
            XObject root = node;
            while (Evaluator.ParentOf(root) is { } parent)
            {
                root = parent;
            }

            var counter = ++_documents << 40;
            Index(root, ref counter);
            order = _index[node];
        }

        return order;
    }

    private void Index(XObject node, ref long counter)
    {
        _index[node] = counter++;
        if (node is XElement element)
        {
            foreach (var attribute in element.Attributes())
            {
                _index[attribute] = counter++;
            }
        }

        if (node is XContainer container)
        {
            foreach (var child in container.Nodes())
            {
                Index(child, ref counter);
            }
        }
    }
}

/// <summary>State of one run: document order, access to supplied documents, regex cache.</summary>
public sealed class DynamicContext
{
    public NodeOrder Order { get; } = new();

    /// <summary>Resolves <c>document()</c>. Default: nothing is reachable.</summary>
    public Func<string, XDocument> DocumentResolver { get; set; } =
        uri => throw new XPathDynamicException("FODC0002", $"Document \"{uri}\" is not allowed.");

    public Dictionary<(string Pattern, string Flags), Regex> RegexCache { get; } = [];

    /// <summary>Global variables of the schema; functions from xsl:function see only these and their parameters.</summary>
    public VarScope? Globals { get; set; }

    public int CallDepth { get; set; }
}

public sealed class Focus(object? item, int position, int size, VarScope? variables, DynamicContext dynamic)
{
    public object? Item { get; } = item;
    public int Position { get; } = position;
    public int Size { get; } = size;
    public VarScope? Variables { get; } = variables;
    public DynamicContext Dynamic { get; } = dynamic;

    public Focus With(object item, int position, int size) => new(item, position, size, Variables, Dynamic);

    public Focus Bind(string name, List<object> value) => new(Item, Position, Size, new VarScope(name, value, Variables), Dynamic);

    public Focus WithVariables(VarScope? variables) => new(Item, Position, Size, variables, Dynamic);

    public object RequireItem() => Item ?? throw new XPathDynamicException("XPDY0002", "There is no context item.");
}

public static class Evaluator
{
    public static List<object> Eval(Expr expr, Focus focus)
    {
        switch (expr)
        {
            case LiteralExpr literal:
                return Conv.One(literal.Value);

            case VarRefExpr variable:
                for (var scope = focus.Variables; scope is not null; scope = scope.Parent)
                {
                    if (scope.Name == variable.Name)
                    {
                        return scope.Value;
                    }
                }

                throw new XPathDynamicException("XPST0008", $"Variable ${variable.Name} is not bound.");

            case ContextItemExpr:
                return Conv.One(focus.RequireItem());

            case RootExpr:
                {
                    var node = focus.RequireItem() as XObject ?? throw new XPathDynamicException("XPTY0020", "\"/\" needs a node as context.");
                    while (ParentOf(node) is { } parent)
                    {
                        node = parent;
                    }

                    return Conv.One(node);
                }

            case FunctionCallExpr call:
                {
                    var arguments = new List<object>[call.Arguments.Count];
                    for (var i = 0; i < arguments.Length; i++)
                    {
                        arguments[i] = Eval(call.Arguments[i], focus);
                    }

                    return call.Function.Implementation(focus, arguments);
                }

            case SequenceExpr sequence:
                {
                    var result = new List<object>();
                    foreach (var item in sequence.Items)
                    {
                        result.AddRange(Eval(item, focus));
                    }

                    return result;
                }

            case OrExpr or:
                return Conv.One(Atomic.Bool(Conv.EffectiveBoolean(Eval(or.Left, focus)) || Conv.EffectiveBoolean(Eval(or.Right, focus))));

            case AndExpr and:
                return Conv.One(Atomic.Bool(Conv.EffectiveBoolean(Eval(and.Left, focus)) && Conv.EffectiveBoolean(Eval(and.Right, focus))));

            case GeneralComparisonExpr comparison:
                {
                    var left = Conv.Atomize(Eval(comparison.Left, focus));
                    if (left.Count == 0)
                    {
                        return Conv.One(Atomic.False);
                    }

                    var right = Conv.Atomize(Eval(comparison.Right, focus));
                    foreach (var a in left)
                    {
                        foreach (var b in right)
                        {
                            if (Conv.GeneralComparePair(comparison.Op, a, b))
                            {
                                return Conv.One(Atomic.True);
                            }
                        }
                    }

                    return Conv.One(Atomic.False);
                }

            case ValueComparisonExpr comparison:
                {
                    var a = SingleAtomic(Eval(comparison.Left, focus), comparison.Op);
                    var b = SingleAtomic(Eval(comparison.Right, focus), comparison.Op);
                    if (a is null || b is null)
                    {
                        return Conv.Empty;
                    }

                    a = a.Type == XsType.UntypedAtomic ? Atomic.Str((string)a.Value) : a;
                    b = b.Type == XsType.UntypedAtomic ? Atomic.Str((string)b.Value) : b;
                    return Conv.One(Atomic.Bool(Conv.ApplyComparison(comparison.Op, Conv.Compare(a, b))));
                }

            case RangeExpr range:
                {
                    var from = SingleAtomic(Eval(range.Left, focus), "to");
                    var to = SingleAtomic(Eval(range.Right, focus), "to");
                    if (from is null || to is null)
                    {
                        return Conv.Empty;
                    }

                    var start = RangeBound(from);
                    var end = RangeBound(to);
                    if (end - start > 10_000_000)
                    {
                        throw new XPathDynamicException("FOAR0002", "Range too large.");
                    }

                    var result = new List<object>();
                    for (var i = start; i <= end; i++)
                    {
                        result.Add(Atomic.Int(i));
                    }

                    return result;
                }

            case ArithmeticExpr arithmetic:
                {
                    var a = SingleAtomic(Eval(arithmetic.Left, focus), arithmetic.Op);
                    var b = SingleAtomic(Eval(arithmetic.Right, focus), arithmetic.Op);
                    if (a is null || b is null)
                    {
                        return Conv.Empty;
                    }

                    return Conv.One(Arithmetic.Compute(arithmetic.Op, Arithmetic.NumericOperand(a, arithmetic.Op), Arithmetic.NumericOperand(b, arithmetic.Op)));
                }

            case NegateExpr negate:
                {
                    var a = SingleAtomic(Eval(negate.Operand, focus), "-");
                    return a is null ? Conv.Empty : Conv.One(Arithmetic.Negate(Arithmetic.NumericOperand(a, "-")));
                }

            case UnionExpr union:
                {
                    var result = new List<object>(RequireNodes(Eval(union.Left, focus), "union"));
                    result.AddRange(RequireNodes(Eval(union.Right, focus), "union"));
                    return DocumentOrder(result, focus.Dynamic);
                }

            case IntersectExceptExpr set:
                {
                    var left = RequireNodes(Eval(set.Left, focus), "intersect/except");
                    var right = new HashSet<object>(RequireNodes(Eval(set.Right, focus), "intersect/except"), ReferenceEqualityComparer.Instance);
                    return DocumentOrder(left.Where(n => right.Contains(n) != set.Except).ToList(), focus.Dynamic);
                }

            case CastExpr cast:
                return EvalCast(cast, focus);

            case ForExpr loop:
                {
                    var result = new List<object>();
                    EvalFor(loop, 0, focus, result);
                    return result;
                }

            case QuantifiedExpr quantified:
                return Conv.One(Atomic.Bool(EvalQuantified(quantified, 0, focus)));

            case IfExpr conditional:
                return Eval(Conv.EffectiveBoolean(Eval(conditional.Condition, focus)) ? conditional.Then : conditional.Else, focus);

            case SlashExpr slash:
                return EvalSlash(slash, focus);

            case AxisStepExpr step:
                return EvalAxisStep(step, focus);

            case FilterExpr filter:
                {
                    var items = Eval(filter.Primary, focus);
                    foreach (var predicate in filter.Predicates)
                    {
                        items = ApplyPredicate(items, predicate, focus);
                    }

                    return items;
                }

            default:
                throw new XPathDynamicException("XPST0003", $"Expression type {expr.GetType().Name} is not evaluated.");
        }
    }

    public static XObject? ParentOf(XObject node) => node.Parent is { } parent ? parent : node is XDocument ? null : node.Document;

    /// <summary>Atomizes and requires at most one value; several are a type error (XPTY0004), not "take the first".</summary>
    public static Atomic? SingleAtomic(List<object> sequence, string what)
    {
        return sequence.Count switch
        {
            0 => null,
            1 => Conv.AtomizeItem(sequence[0]),
            _ => throw new XPathDynamicException("XPTY0004", $"\"{what}\" expects at most one value, got {sequence.Count}."),
        };
    }

    private static BigInteger RangeBound(Atomic a) => a.Type switch
    {
        XsType.Integer => (BigInteger)a.Value,
        XsType.UntypedAtomic => Conv.ToInteger(a),
        _ => throw new XPathDynamicException("XPTY0004", "\"to\" expects xs:integer."),
    };

    private static List<object> RequireNodes(List<object> sequence, string what)
    {
        foreach (var item in sequence)
        {
            if (item is not XObject)
            {
                throw new XPathDynamicException("XPTY0004", $"\"{what}\" expects nodes.");
            }
        }

        return sequence;
    }

    public static List<object> DocumentOrder(List<object> nodes, DynamicContext dynamic)
    {
        if (nodes.Count < 2)
        {
            return nodes;
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var keyed = new List<(long Order, object Node)>(nodes.Count);
        foreach (var node in nodes)
        {
            if (seen.Add(node))
            {
                keyed.Add((dynamic.Order.Of((XObject)node), node));
            }
        }

        keyed.Sort((x, y) => x.Order.CompareTo(y.Order));
        var result = new List<object>(keyed.Count);
        foreach (var (_, node) in keyed)
        {
            result.Add(node);
        }

        return result;
    }

    private static List<object> EvalCast(CastExpr cast, Focus focus)
    {
        var operand = Eval(cast.Operand, focus);
        if (cast.CastableOnly)
        {
            if (operand.Count == 0)
            {
                return Conv.One(Atomic.Bool(cast.Optional));
            }

            if (operand.Count > 1)
            {
                return Conv.One(Atomic.False);
            }

            try
            {
                Conv.Cast(Conv.AtomizeItem(operand[0]), cast.Target);
                return Conv.One(Atomic.True);
            }
            catch (XPathDynamicException)
            {
                return Conv.One(Atomic.False);
            }
        }

        var value = SingleAtomic(operand, "cast as");
        if (value is null)
        {
            return cast.Optional ? Conv.Empty : throw new XPathDynamicException("XPTY0004", "\"cast as\" without \"?\" received the empty sequence.");
        }

        return Conv.One(Conv.Cast(value, cast.Target));
    }

    private static void EvalFor(ForExpr loop, int index, Focus focus, List<object> result)
    {
        if (index == loop.Bindings.Count)
        {
            result.AddRange(Eval(loop.Return, focus));
            return;
        }

        var binding = loop.Bindings[index];
        foreach (var item in Eval(binding.Sequence, focus))
        {
            EvalFor(loop, index + 1, focus.Bind(binding.Variable, Conv.One(item)), result);
        }
    }

    private static bool EvalQuantified(QuantifiedExpr quantified, int index, Focus focus)
    {
        if (index == quantified.Bindings.Count)
        {
            return Conv.EffectiveBoolean(Eval(quantified.Satisfies, focus));
        }

        var binding = quantified.Bindings[index];
        foreach (var item in Eval(binding.Sequence, focus))
        {
            var inner = EvalQuantified(quantified, index + 1, focus.Bind(binding.Variable, Conv.One(item)));
            if (inner != quantified.Every)
            {
                return inner;
            }
        }

        return quantified.Every;
    }

    private static List<object> EvalSlash(SlashExpr slash, Focus focus)
    {
        var left = Eval(slash.Left, focus);
        var result = new List<object>();
        var nodes = false;
        var atomics = false;
        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] is not XObject)
            {
                throw new XPathDynamicException("XPTY0019", "The left side of \"/\" must consist of nodes.");
            }

            foreach (var item in Eval(slash.Right, focus.With(left[i], i + 1, left.Count)))
            {
                if (item is XObject)
                {
                    nodes = true;
                }
                else
                {
                    atomics = true;
                }

                result.Add(item);
            }
        }

        if (nodes && atomics)
        {
            throw new XPathDynamicException("XPTY0018", "A path step returns a mix of nodes and atomic values.");
        }

        return nodes ? DocumentOrder(result, focus.Dynamic) : result;
    }

    private static List<object> EvalAxisStep(AxisStepExpr step, Focus focus)
    {
        var context = focus.RequireItem() as XObject ?? throw new XPathDynamicException("XPTY0020", "An axis step needs a node as context.");
        var items = new List<object>();
        foreach (var candidate in AxisNodes(step.Axis, context))
        {
            if (Matches(step.Test, candidate, step.Axis))
            {
                items.Add(candidate);
            }
        }

        foreach (var predicate in step.Predicates)
        {
            items = ApplyPredicate(items, predicate, focus);
        }

        // Reverse axes count positions away from the context, but the result is in document order.
        if (step.Axis is Axis.Ancestor or Axis.AncestorOrSelf or Axis.PrecedingSibling && items.Count > 1)
        {
            items.Reverse();
        }

        return items;
    }

    private static List<object> ApplyPredicate(List<object> items, Expr predicate, Focus focus)
    {
        if (predicate is LiteralExpr { Value.Type: XsType.Integer } literal)
        {
            var wanted = (BigInteger)literal.Value.Value;
            return wanted >= 1 && wanted <= items.Count ? Conv.One(items[(int)wanted - 1]) : Conv.Empty;
        }

        var result = new List<object>();
        for (var i = 0; i < items.Count; i++)
        {
            var value = Eval(predicate, focus.With(items[i], i + 1, items.Count));
            bool keep;
            if (value.Count == 1 && value[0] is Atomic { IsNumeric: true } number)
            {
                keep = Conv.Compare(number, Atomic.Int(i + 1)) == 0;
            }
            else
            {
                keep = Conv.EffectiveBoolean(value);
            }

            if (keep)
            {
                result.Add(items[i]);
            }
        }

        return result;
    }

    private static bool IsRealNode(XNode node) => node is not XDocumentType;

    private static IEnumerable<XObject> AxisNodes(Axis axis, XObject context)
    {
        switch (axis)
        {
            case Axis.Child:
                if (context is XContainer container)
                {
                    foreach (var node in container.Nodes())
                    {
                        if (IsRealNode(node))
                        {
                            yield return node;
                        }
                    }
                }

                break;
            case Axis.Descendant:
            case Axis.DescendantOrSelf:
                if (axis == Axis.DescendantOrSelf)
                {
                    yield return context;
                }

                if (context is XContainer parent)
                {
                    foreach (var node in parent.DescendantNodes())
                    {
                        if (IsRealNode(node))
                        {
                            yield return node;
                        }
                    }
                }

                break;
            case Axis.Self:
                yield return context;
                break;
            case Axis.Parent:
                if (ParentOf(context) is { } up)
                {
                    yield return up;
                }

                break;
            case Axis.Ancestor:
            case Axis.AncestorOrSelf:
                if (axis == Axis.AncestorOrSelf)
                {
                    yield return context;
                }

                for (var node = ParentOf(context); node is not null; node = ParentOf(node))
                {
                    yield return node;
                }

                break;
            case Axis.Attribute:
                if (context is XElement element)
                {
                    foreach (var attribute in element.Attributes())
                    {
                        if (!attribute.IsNamespaceDeclaration)
                        {
                            yield return attribute;
                        }
                    }
                }

                break;
            case Axis.FollowingSibling:
                if (context is XNode following)
                {
                    foreach (var node in following.NodesAfterSelf())
                    {
                        if (IsRealNode(node))
                        {
                            yield return node;
                        }
                    }
                }

                break;
            case Axis.PrecedingSibling:
                if (context is XNode preceding)
                {
                    foreach (var node in preceding.NodesBeforeSelf().Reverse())
                    {
                        if (IsRealNode(node))
                        {
                            yield return node;
                        }
                    }
                }

                break;
        }
    }

    private static bool Matches(NodeTest test, XObject node, Axis axis)
    {
        if (test.Kind is { } kind)
        {
            return kind switch
            {
                NodeKind.Any => true,
                NodeKind.Text => node is XText,
                NodeKind.Comment => node is XComment,
                NodeKind.ProcessingInstruction => node is XProcessingInstruction,
                NodeKind.Element => node is XElement,
                NodeKind.Attribute => node is XAttribute,
                _ => node is XDocument,
            };
        }

        XName name;
        if (axis == Axis.Attribute)
        {
            if (node is not XAttribute attribute)
            {
                return false;
            }

            name = attribute.Name;
        }
        else
        {
            if (node is not XElement element)
            {
                return false;
            }

            name = element.Name;
        }

        return (test.LocalName is null || test.LocalName == name.LocalName)
            && (test.NamespaceUri is null || test.NamespaceUri == name.NamespaceName);
    }
}

/// <summary>Arithmetic with the promotion rules integer → decimal → double.</summary>
public static class Arithmetic
{
    /// <summary>Untyped operands become xs:double (XPath 2.0, 3.4): the core of the number semantics.</summary>
    public static Atomic NumericOperand(Atomic a, string op)
    {
        if (a.Type == XsType.UntypedAtomic)
        {
            return Atomic.Dbl(Conv.ToDouble(a));
        }

        return a.IsNumeric ? a : throw new XPathDynamicException("XPTY0004", $"\"{op}\" is not defined for xs:{Atomic.TypeName(a.Type)}.");
    }

    public static Atomic Negate(Atomic a) => a.Type switch
    {
        XsType.Integer => Atomic.Int(-(BigInteger)a.Value),
        XsType.Decimal => Atomic.Dec(-(decimal)a.Value),
        _ => Atomic.Dbl(-(double)a.Value),
    };

    /// <summary>Like BigDecimal.stripTrailingZeros for an integer: trailing zeros move into a negative scale.</summary>
    private static (BigInteger Unscaled, int Scale) StripZeros(BigInteger value)
    {
        var scale = 0;
        while (!value.IsZero && (value % 10).IsZero)
        {
            value /= 10;
            scale--;
        }

        return (value, scale);
    }

    public static Atomic Compute(string op, Atomic a, Atomic b)
    {
        if (a.Type == XsType.Double || b.Type == XsType.Double)
        {
            var x = Conv.ToDouble(a);
            var y = Conv.ToDouble(b);
            switch (op)
            {
                case "+": return Atomic.Dbl(x + y);
                case "-": return Atomic.Dbl(x - y);
                case "*": return Atomic.Dbl(x * y);
                case "div": return Atomic.Dbl(x / y);
                case "mod": return Atomic.Dbl(x % y);
                case "idiv":
                    if (y == 0)
                    {
                        throw new XPathDynamicException("FOAR0001", "Division by zero.");
                    }

                    var quotient = x / y;
                    if (double.IsNaN(quotient) || double.IsInfinity(quotient))
                    {
                        throw new XPathDynamicException("FOAR0002", "idiv with NaN or INF.");
                    }

                    return Atomic.Int(new BigInteger(Math.Truncate(quotient)));
            }
        }
        else if (a.Type == XsType.Decimal || b.Type == XsType.Decimal)
        {
            var x = Conv.ToDecimal(a);
            var y = Conv.ToDecimal(b);
            switch (op)
            {
                case "+": return Atomic.Dec(Dec.Add(x, y));
                case "-": return Atomic.Dec(Dec.Add(x, -y));
                case "*": return Atomic.Dec(Dec.Multiply(x, y));
                case "div":
                    // In Saxon, integer operands enter the division unstripped (scale 0).
                    var (ua, sa) = a.Type == XsType.Integer ? ((BigInteger)a.Value, 0) : Dec.Stripped(x);
                    var (ub, sb) = b.Type == XsType.Integer ? ((BigInteger)b.Value, 0) : Dec.Stripped(y);
                    return Atomic.Dec(Dec.Divide(ua, sa, ub, sb));
                case "idiv":
                case "mod":
                    if (y == 0m)
                    {
                        throw new XPathDynamicException("FOAR0001", "Division by zero.");
                    }

                    var (ux, sx) = Dec.Split(x);
                    var (uy, sy) = Dec.Split(y);
                    var scale = Math.Max(sx, sy);
                    var dividend = ux * BigInteger.Pow(10, scale - sx);
                    var divisor = uy * BigInteger.Pow(10, scale - sy);
                    return op == "idiv"
                        ? Atomic.Int(BigInteger.Divide(dividend, divisor))
                        : Atomic.Dec(Dec.Make(BigInteger.Remainder(dividend, divisor), scale));
            }
        }
        else
        {
            var x = (BigInteger)a.Value;
            var y = (BigInteger)b.Value;
            switch (op)
            {
                case "+": return Atomic.Int(x + y);
                case "-": return Atomic.Int(x - y);
                case "*": return Atomic.Int(x * y);
                case "div":
                    if (y.IsZero)
                    {
                        throw new XPathDynamicException("FOAR0001", "Division by zero.");
                    }

                    // Within 64 bits Saxon divides with scale 0 and returns xs:integer when the division is exact
                    // (allowed as a subtype of xs:decimal); beyond that it works with stripped BigDecimal values.
                    var small = x >= long.MinValue && x <= long.MaxValue && y >= long.MinValue && y <= long.MaxValue;
                    if (small && BigInteger.Remainder(x, y).IsZero)
                    {
                        return Atomic.Int(BigInteger.Divide(x, y));
                    }

                    var (nx, sx) = small ? (x, 0) : StripZeros(x);
                    var (ny, sy) = small ? (y, 0) : StripZeros(y);
                    return Atomic.Dec(Dec.Divide(nx, sx, ny, sy));
                case "idiv":
                case "mod":
                    if (y.IsZero)
                    {
                        throw new XPathDynamicException("FOAR0001", "Division by zero.");
                    }

                    return Atomic.Int(op == "idiv" ? BigInteger.Divide(x, y) : BigInteger.Remainder(x, y));
            }
        }

        throw new XPathDynamicException("XPST0003", $"Unknown operator \"{op}\".");
    }
}
