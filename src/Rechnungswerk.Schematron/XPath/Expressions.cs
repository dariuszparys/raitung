using System.Numerics;
using System.Text.RegularExpressions;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>
/// A compiled expression: an immutable tree that is evaluated directly. All names (variables, functions, prefixes)
/// are resolved at compile time, so evaluation only raises dynamic errors.
/// </summary>
internal abstract class Expr
{
    protected Expr(int position) => Position = position;

    /// <summary>The 0-based character position in the source expression.</summary>
    public int Position { get; }

    public abstract Sequence Evaluate(Focus focus, Frame frame, DynamicContext context);

    public virtual bool EvaluateBoolean(Focus focus, Frame frame, DynamicContext context) =>
        Values.EffectiveBoolean(Evaluate(focus, frame, context));

    /// <summary>The direct subexpressions, for static analysis.</summary>
    public virtual IEnumerable<Expr> Children => [];
}

internal sealed class LiteralExpr(AtomicValue value, int position) : Expr(position)
{
    private readonly Sequence _value = Sequence.Of(value);

    public AtomicValue Value { get; } = value;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => _value;
}

internal sealed class SequenceExpr(IReadOnlyList<Expr> items, int position) : Expr(position)
{
    public IReadOnlyList<Expr> Items { get; } = items;

    public override IEnumerable<Expr> Children => Items;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        if (Items.Count == 0)
        {
            return Sequence.Empty;
        }

        if (Items.Count == 1)
        {
            return Items[0].Evaluate(focus, frame, context);
        }

        var result = new List<Item>();
        foreach (var item in Items)
        {
            foreach (var value in item.Evaluate(focus, frame, context))
            {
                result.Add(value);
            }
        }

        return Sequence.Of(result);
    }
}

internal sealed class ContextItemExpr(int position) : Expr(position)
{
    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => Sequence.Of(focus.RequireItem());
}

/// <summary>A leading <c>/</c>: the document node of the tree that contains the context node.</summary>
internal sealed class RootExpr(int position) : Expr(position)
{
    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) =>
        Sequence.Of(focus.RequireNode("\"/\"").TreeRoot);
}

internal sealed class LocalVariableExpr(string name, int slot, int position) : Expr(position)
{
    public string Name { get; } = name;

    public int Slot { get; } = slot;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => frame.Get(Slot, Name, context);
}

internal sealed class GlobalVariableExpr(string name, int index, int position) : Expr(position)
{
    public string Name { get; } = name;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => context.GetGlobal(index);
}

internal sealed class FunctionCallExpr(IFunction function, IReadOnlyList<Expr> arguments, int position) : Expr(position)
{
    public IFunction Function { get; } = function;

    public IReadOnlyList<Expr> Arguments { get; } = arguments;

    /// <summary>For <c>matches</c>, <c>replace</c> and <c>tokenize</c> with literal pattern and flags: compiled at load time.</summary>
    public Regex? Regex { get; init; }

    /// <summary>The static base URI for <c>document()</c>.</summary>
    public string? BaseUri { get; init; }

    public override IEnumerable<Expr> Children => Arguments;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var arguments = Arguments.Count == 0 ? [] : new Sequence[Arguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Arguments[i].Evaluate(focus, frame, context);
        }

        return Function.Invoke(this, focus, context, arguments);
    }
}

internal sealed class OrExpr(Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => Sequence.Of(EvaluateBoolean(focus, frame, context));

    public override bool EvaluateBoolean(Focus focus, Frame frame, DynamicContext context) =>
        left.EvaluateBoolean(focus, frame, context) || right.EvaluateBoolean(focus, frame, context);
}

internal sealed class AndExpr(Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => Sequence.Of(EvaluateBoolean(focus, frame, context));

    public override bool EvaluateBoolean(Focus focus, Frame frame, DynamicContext context) =>
        left.EvaluateBoolean(focus, frame, context) && right.EvaluateBoolean(focus, frame, context);
}

internal sealed class GeneralComparisonExpr(ComparisonOperator op, Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => Sequence.Of(EvaluateBoolean(focus, frame, context));

    public override bool EvaluateBoolean(Focus focus, Frame frame, DynamicContext context)
    {
        var leftValues = left.Evaluate(focus, frame, context);
        if (leftValues.IsEmpty)
        {
            return false;
        }

        var rightValues = right.Evaluate(focus, frame, context);
        if (rightValues.IsEmpty)
        {
            return false;
        }

        var rightAtoms = Values.Atomize(rightValues);
        foreach (var item in leftValues)
        {
            var a = Values.Atomize(item);
            foreach (var b in rightAtoms)
            {
                if (Operators.GeneralComparePair(op, a, b, context))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

internal sealed class ValueComparisonExpr(ComparisonOperator op, Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var symbol = Operators.Symbol(op, general: false);
        var a = Values.SingleAtomic(left.Evaluate(focus, frame, context), $"\"{symbol}\"");
        var b = Values.SingleAtomic(right.Evaluate(focus, frame, context), $"\"{symbol}\"");
        if (a is null || b is null)
        {
            return Sequence.Empty;
        }

        a = a.Type == AtomicType.UntypedAtomic ? StringValue.Of(((StringValue)a).Value) : a;
        b = b.Type == AtomicType.UntypedAtomic ? StringValue.Of(((StringValue)b).Value) : b;
        return Sequence.Of(Operators.ValueCompare(op, a, b));
    }
}

internal enum NodeComparison
{
    Is,
    Precedes,
    Follows,
}

internal sealed class NodeComparisonExpr(NodeComparison op, Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var a = SingleNode(left.Evaluate(focus, frame, context));
        var b = SingleNode(right.Evaluate(focus, frame, context));
        if (a is null || b is null)
        {
            return Sequence.Empty;
        }

        return Sequence.Of(op switch
        {
            NodeComparison.Is => ReferenceEquals(a, b),
            NodeComparison.Precedes => NodeOrder.Key(a) < NodeOrder.Key(b),
            _ => NodeOrder.Key(a) > NodeOrder.Key(b),
        });
    }

    private static XdmNode? SingleNode(Sequence sequence) => sequence.Count switch
    {
        0 => null,
        1 => sequence[0] as XdmNode ?? throw new XPathException(ErrorCodes.XPTY0004, "A node comparison expects nodes."),
        _ => throw new XPathException(ErrorCodes.XPTY0004, "A node comparison expects at most one node per operand."),
    };
}

internal sealed class RangeExpr(Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var from = Values.SingleAtomic(left.Evaluate(focus, frame, context), "\"to\"");
        var to = Values.SingleAtomic(right.Evaluate(focus, frame, context), "\"to\"");
        if (from is null || to is null)
        {
            return Sequence.Empty;
        }

        var start = Bound(from);
        var end = Bound(to);
        if (end < start)
        {
            return Sequence.Empty;
        }

        if (end - start > 10_000_000)
        {
            throw new XPathException(ErrorCodes.FOAR0002, "The range is too large.");
        }

        var result = new List<Item>((int)(end - start + 1));
        for (var i = start; i <= end; i++)
        {
            result.Add(IntegerValue.Of(i));
        }

        return Sequence.Of(result);
    }

    private static BigInteger Bound(AtomicValue value) => value switch
    {
        IntegerValue i => i.Value,
        StringValue { Type: AtomicType.UntypedAtomic } => Values.ToInteger(value),
        _ => throw new XPathException(ErrorCodes.XPTY0004, "\"to\" expects xs:integer operands."),
    };
}

internal sealed class ArithmeticExpr(ArithmeticOperator op, string symbol, Expr left, Expr right, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [left, right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var a = Values.SingleAtomic(left.Evaluate(focus, frame, context), $"\"{symbol}\"");
        if (a is null)
        {
            return Sequence.Empty;
        }

        var b = Values.SingleAtomic(right.Evaluate(focus, frame, context), $"\"{symbol}\"");
        if (b is null)
        {
            return Sequence.Empty;
        }

        return Sequence.Of(Operators.Arithmetic(op, Operators.NumericOperand(a, $"\"{symbol}\""), Operators.NumericOperand(b, $"\"{symbol}\"")));
    }
}

internal sealed class UnaryExpr(bool negate, Expr operand, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [operand];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var value = Values.SingleAtomic(operand.Evaluate(focus, frame, context), "Unary minus");
        if (value is null)
        {
            return Sequence.Empty;
        }

        var number = Operators.NumericOperand(value, negate ? "Unary minus" : "Unary plus");
        return Sequence.Of(negate ? Operators.Negate(number) : number);
    }
}

internal enum SetOperator
{
    Union,
    Intersect,
    Except,
}

internal sealed class SetExpr(SetOperator op, Expr left, Expr right, int position) : Expr(position)
{
    public SetOperator Operator { get; } = op;

    public Expr Left { get; } = left;

    public Expr Right { get; } = right;

    public override IEnumerable<Expr> Children => [Left, Right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var a = Nodes(Left.Evaluate(focus, frame, context));
        var b = Nodes(Right.Evaluate(focus, frame, context));
        switch (Operator)
        {
            case SetOperator.Union:
                a.AddRange(b);
                return NodeOrder.Sort(a);
            default:
                {
                    var right = new HashSet<Item>(b, ReferenceEqualityComparer.Instance);
                    var keep = Operator == SetOperator.Intersect;
                    return NodeOrder.Sort(a.FindAll(node => right.Contains(node) == keep));
                }
        }
    }

    private List<Item> Nodes(Sequence sequence)
    {
        var result = new List<Item>(sequence.Count);
        foreach (var item in sequence)
        {
            if (item is not XdmNode)
            {
                throw new XPathException(ErrorCodes.XPTY0004, $"The operands of \"{Operator.ToString().ToLowerInvariant()}\" must be nodes.");
            }

            result.Add(item);
        }

        return result;
    }
}

internal sealed class CastExpr(Expr operand, AtomicType target, bool optional, bool castableOnly, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [operand];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var sequence = operand.Evaluate(focus, frame, context);
        if (castableOnly)
        {
            return sequence.Count switch
            {
                0 => Sequence.Of(optional),
                1 => Sequence.Of(Values.Castable(Values.Atomize(sequence[0]), target)),
                _ => Sequence.False,
            };
        }

        var value = Values.SingleAtomic(sequence, "\"cast as\"");
        if (value is null)
        {
            return optional ? Sequence.Empty : throw new XPathException(ErrorCodes.XPTY0004, "\"cast as\" without \"?\" got the empty sequence.");
        }

        return Sequence.Of(Values.Cast(value, target));
    }
}

internal sealed class ForExpr(IReadOnlyList<(int Slot, Expr Sequence)> bindings, Expr body, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [.. bindings.Select(b => b.Sequence), body];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var result = new List<Item>();
        Bind(0, focus, frame, context, result);
        return Sequence.Of(result);
    }

    private void Bind(int index, Focus focus, Frame frame, DynamicContext context, List<Item> result)
    {
        if (index == bindings.Count)
        {
            foreach (var item in body.Evaluate(focus, frame, context))
            {
                result.Add(item);
            }

            return;
        }

        var (slot, sequence) = bindings[index];
        foreach (var item in sequence.Evaluate(focus, frame, context))
        {
            frame.Set(slot, Sequence.Of(item));
            Bind(index + 1, focus, frame, context, result);
        }
    }
}

internal sealed class QuantifiedExpr(bool every, IReadOnlyList<(int Slot, Expr Sequence)> bindings, Expr satisfies, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [.. bindings.Select(b => b.Sequence), satisfies];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) => Sequence.Of(EvaluateBoolean(focus, frame, context));

    public override bool EvaluateBoolean(Focus focus, Frame frame, DynamicContext context) => Bind(0, focus, frame, context);

    private bool Bind(int index, Focus focus, Frame frame, DynamicContext context)
    {
        if (index == bindings.Count)
        {
            return satisfies.EvaluateBoolean(focus, frame, context);
        }

        var (slot, sequence) = bindings[index];
        foreach (var item in sequence.Evaluate(focus, frame, context))
        {
            frame.Set(slot, Sequence.Of(item));
            if (Bind(index + 1, focus, frame, context) != every)
            {
                return !every;
            }
        }

        return every;
    }
}

internal sealed class IfExpr(Expr condition, Expr then, Expr otherwise, int position) : Expr(position)
{
    public override IEnumerable<Expr> Children => [condition, then, otherwise];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context) =>
        (condition.EvaluateBoolean(focus, frame, context) ? then : otherwise).Evaluate(focus, frame, context);
}

/// <summary><c>Left/Right</c>: Right is evaluated once per node of Left, with that node as the focus.</summary>
internal sealed class PathExpr(Expr left, Expr right, int position) : Expr(position)
{
    public Expr Left { get; } = left;

    public Expr Right { get; } = right;

    public override IEnumerable<Expr> Children => [Left, Right];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var left = Left.Evaluate(focus, frame, context);
        if (left.IsEmpty)
        {
            return Sequence.Empty;
        }

        if (left.Count == 1)
        {
            var only = left[0] as XdmNode ?? throw new XPathException(ErrorCodes.XPTY0019, "The left operand of \"/\" must be nodes.");
            var single = Right.Evaluate(new Focus(only, 1, 1), frame, context);
            CheckHomogeneous(single);
            return single;
        }

        var result = new List<Item>();
        var nodes = false;
        var atomics = false;
        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] is not XdmNode node)
            {
                throw new XPathException(ErrorCodes.XPTY0019, "The left operand of \"/\" must be nodes.");
            }

            foreach (var item in Right.Evaluate(new Focus(node, i + 1, left.Count), frame, context))
            {
                if (item is XdmNode)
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
            throw new XPathException(ErrorCodes.XPTY0018, "A path returns both nodes and atomic values.");
        }

        return nodes ? NodeOrder.Sort(result) : Sequence.Of(result);
    }

    private static void CheckHomogeneous(Sequence sequence)
    {
        if (sequence.Count < 2)
        {
            return;
        }

        var nodes = sequence[0] is XdmNode;
        foreach (var item in sequence)
        {
            if (item is XdmNode != nodes)
            {
                throw new XPathException(ErrorCodes.XPTY0018, "A path returns both nodes and atomic values.");
            }
        }
    }
}

internal enum Axis
{
    Child,
    Descendant,
    DescendantOrSelf,
    Self,
    Parent,
    Ancestor,
    AncestorOrSelf,
    Attribute,
    FollowingSibling,
    PrecedingSibling,
    Following,
    Preceding,
}

internal enum KindTest
{
    None,
    AnyNode,
    Element,
    Attribute,
    Text,
    Comment,
    ProcessingInstruction,
    Document,
}

/// <summary>A name test (<see cref="Kind"/> is None; null namespace or local name means "any") or a kind test.</summary>
internal sealed record NodeTest(KindTest Kind, string? NamespaceUri, string? LocalName)
{
    public static NodeTest AnyNode { get; } = new(KindTest.AnyNode, null, null);

    public bool Matches(XdmNode node, Axis axis)
    {
        switch (Kind)
        {
            case KindTest.None:
                {
                    var principal = axis == Axis.Attribute ? XdmNodeKind.Attribute : XdmNodeKind.Element;
                    return node.Kind == principal
                        && (LocalName is null || LocalName == node.LocalName)
                        && (NamespaceUri is null || NamespaceUri == node.NamespaceUri);
                }

            case KindTest.AnyNode: return true;
            case KindTest.Element: return node.Kind == XdmNodeKind.Element;
            case KindTest.Attribute: return node.Kind == XdmNodeKind.Attribute;
            case KindTest.Text: return node.Kind == XdmNodeKind.Text;
            case KindTest.Comment: return node.Kind == XdmNodeKind.Comment;
            case KindTest.ProcessingInstruction: return node.Kind == XdmNodeKind.ProcessingInstruction;
            default: return node.Kind == XdmNodeKind.Document;
        }
    }
}

internal sealed class StepExpr(Axis axis, NodeTest test, IReadOnlyList<Expr> predicates, int position) : Expr(position)
{
    public Axis Axis { get; } = axis;

    public NodeTest Test { get; } = test;

    public IReadOnlyList<Expr> Predicates { get; } = predicates;

    public override IEnumerable<Expr> Children => Predicates;

    public bool IsReverse => Axis is Axis.Parent or Axis.Ancestor or Axis.AncestorOrSelf or Axis.PrecedingSibling or Axis.Preceding;

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var node = focus.RequireNode("An axis step");
        var candidates = new List<Item>();
        AxisNodes(node, candidates);
        if (Predicates.Count > 0)
        {
            foreach (var predicate in Predicates)
            {
                candidates = Predicate.Apply(candidates, predicate, frame, context);
            }
        }

        if (IsReverse && candidates.Count > 1)
        {
            candidates.Reverse();
        }

        return Sequence.Of(candidates);
    }

    /// <summary>The nodes of the axis that pass the node test, in axis order (reverse axes: nearest first).</summary>
    public void AxisNodes(XdmNode node, List<Item> result)
    {
        switch (Axis)
        {
            case Axis.Child:
                foreach (var child in node.Children)
                {
                    Add(child, result);
                }

                break;
            case Axis.Descendant:
            case Axis.DescendantOrSelf:
                {
                    if (Axis == Axis.DescendantOrSelf)
                    {
                        Add(node, result);
                    }

                    var nodes = node.Document.Nodes;
                    for (var i = node.Order + 1; i <= node.End; i++)
                    {
                        if (nodes[i].Kind != XdmNodeKind.Attribute)
                        {
                            Add(nodes[i], result);
                        }
                    }

                    break;
                }

            case Axis.Self:
                Add(node, result);
                break;
            case Axis.Parent:
                if (node.Parent is { } parent)
                {
                    Add(parent, result);
                }

                break;
            case Axis.Ancestor:
            case Axis.AncestorOrSelf:
                if (Axis == Axis.AncestorOrSelf)
                {
                    Add(node, result);
                }

                for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
                {
                    Add(ancestor, result);
                }

                break;
            case Axis.Attribute:
                foreach (var attribute in node.Attributes)
                {
                    Add(attribute, result);
                }

                break;
            case Axis.FollowingSibling:
                if (node.Kind != XdmNodeKind.Attribute && node.Parent is { } following)
                {
                    for (var i = node.SiblingIndex + 1; i < following.Children.Length; i++)
                    {
                        Add(following.Children[i], result);
                    }
                }

                break;
            case Axis.PrecedingSibling:
                if (node.Kind != XdmNodeKind.Attribute && node.Parent is { } preceding)
                {
                    for (var i = node.SiblingIndex - 1; i >= 0; i--)
                    {
                        Add(preceding.Children[i], result);
                    }
                }

                break;
            case Axis.Following:
                {
                    var nodes = node.Document.Nodes;
                    for (var i = node.End + 1; i < nodes.Length; i++)
                    {
                        if (nodes[i].Kind != XdmNodeKind.Attribute)
                        {
                            Add(nodes[i], result);
                        }
                    }

                    break;
                }

            case Axis.Preceding:
                {
                    // Before the node in document order, without its ancestors and without attributes.
                    var nodes = node.Document.Nodes;
                    var start = node.Kind == XdmNodeKind.Attribute ? node.Parent!.Order : node.Order;
                    for (var i = start - 1; i >= 0; i--)
                    {
                        var candidate = nodes[i];
                        if (candidate.Kind != XdmNodeKind.Attribute && candidate.End < start)
                        {
                            Add(candidate, result);
                        }
                    }

                    break;
                }
        }
    }

    private void Add(XdmNode node, List<Item> result)
    {
        if (Test.Matches(node, Axis))
        {
            result.Add(node);
        }
    }
}

/// <summary>A primary expression with predicates (<c>$x[1]</c>, <c>(a | b)[@id]</c>).</summary>
internal sealed class FilterExpr(Expr primary, IReadOnlyList<Expr> predicates, int position) : Expr(position)
{
    public Expr Primary { get; } = primary;

    public IReadOnlyList<Expr> Predicates { get; } = predicates;

    public override IEnumerable<Expr> Children => [Primary, .. Predicates];

    public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
    {
        var items = Primary.Evaluate(focus, frame, context).ToList();
        foreach (var predicate in Predicates)
        {
            items = Predicate.Apply(items, predicate, frame, context);
        }

        return Sequence.Of(items);
    }
}

internal static class Predicate
{
    public static List<Item> Apply(List<Item> items, Expr predicate, Frame frame, DynamicContext context)
    {
        if (predicate is LiteralExpr { Value: IntegerValue wanted })
        {
            return wanted.Value >= 1 && wanted.Value <= items.Count ? [items[(int)wanted.Value - 1]] : [];
        }

        var result = new List<Item>();
        for (var i = 0; i < items.Count; i++)
        {
            var value = predicate.Evaluate(new Focus(items[i], i + 1, items.Count), frame, context);
            bool keep;
            if (value.Count == 1 && value[0] is AtomicValue { IsNumeric: true } number)
            {
                keep = Operators.Compare(number, IntegerValue.Of(i + 1)) == 0;
            }
            else
            {
                keep = Values.EffectiveBoolean(value);
            }

            if (keep)
            {
                result.Add(items[i]);
            }
        }

        return result;
    }
}

/// <summary>Document order across documents.</summary>
internal static class NodeOrder
{
    public static long Key(XdmNode node) => ((long)node.Document.Id << 32) | (uint)node.Order;

    public static Sequence Sort(List<Item> nodes)
    {
        if (nodes.Count < 2)
        {
            return Sequence.Of(nodes);
        }

        var sorted = true;
        for (var i = 1; i < nodes.Count; i++)
        {
            if (Key((XdmNode)nodes[i - 1]) >= Key((XdmNode)nodes[i]))
            {
                sorted = false;
                break;
            }
        }

        if (sorted)
        {
            return Sequence.Of(nodes);
        }

        nodes.Sort((x, y) => Key((XdmNode)x).CompareTo(Key((XdmNode)y)));
        var result = new List<Item>(nodes.Count) { nodes[0] };
        for (var i = 1; i < nodes.Count; i++)
        {
            if (!ReferenceEquals(nodes[i], nodes[i - 1]))
            {
                result.Add(nodes[i]);
            }
        }

        return Sequence.Of(result);
    }
}
