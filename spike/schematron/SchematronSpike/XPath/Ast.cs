namespace SchematronSpike.XPath;

public abstract record Expr(int Position);

public sealed record LiteralExpr(Atomic Value, int Position) : Expr(Position);

public sealed record VarRefExpr(string Name, int Position) : Expr(Position);

public sealed record ContextItemExpr(int Position) : Expr(Position);

/// <summary>Root of the tree that contains the context node (leading <c>/</c>).</summary>
public sealed record RootExpr(int Position) : Expr(Position);

public sealed record FunctionCallExpr(string Name, FunctionDefinition Function, IReadOnlyList<Expr> Arguments, int Position) : Expr(Position);

public sealed record SequenceExpr(IReadOnlyList<Expr> Items, int Position) : Expr(Position);

public sealed record OrExpr(Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record AndExpr(Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record GeneralComparisonExpr(string Op, Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record ValueComparisonExpr(string Op, Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record RangeExpr(Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record ArithmeticExpr(string Op, Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record NegateExpr(Expr Operand, int Position) : Expr(Position);

public sealed record UnionExpr(Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record IntersectExceptExpr(bool Except, Expr Left, Expr Right, int Position) : Expr(Position);

public sealed record CastExpr(Expr Operand, XsType Target, bool Optional, bool CastableOnly, int Position) : Expr(Position);

public sealed record Binding(string Variable, Expr Sequence);

public sealed record ForExpr(IReadOnlyList<Binding> Bindings, Expr Return, int Position) : Expr(Position);

public sealed record QuantifiedExpr(bool Every, IReadOnlyList<Binding> Bindings, Expr Satisfies, int Position) : Expr(Position);

public sealed record IfExpr(Expr Condition, Expr Then, Expr Else, int Position) : Expr(Position);

/// <summary><c>Left/Right</c>: Right is evaluated for every node from Left with its own focus.</summary>
public sealed record SlashExpr(Expr Left, Expr Right, int Position) : Expr(Position);

public enum Axis { Child, Descendant, DescendantOrSelf, Self, Parent, Ancestor, AncestorOrSelf, Attribute, FollowingSibling, PrecedingSibling }

public enum NodeKind { Any, Text, Comment, ProcessingInstruction, Element, Attribute, Document }

/// <summary>Name test or kind test. For names, null means "any".</summary>
public sealed record NodeTest(NodeKind? Kind, string? NamespaceUri, string? LocalName)
{
    public bool IsNameTest => Kind is null;
}

public sealed record AxisStepExpr(Axis Axis, NodeTest Test, IReadOnlyList<Expr> Predicates, int Position) : Expr(Position);

public sealed record FilterExpr(Expr Primary, IReadOnlyList<Expr> Predicates, int Position) : Expr(Position);
