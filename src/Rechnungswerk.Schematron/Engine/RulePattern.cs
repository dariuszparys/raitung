using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron.Engine;

/// <summary>
/// Turns a rule context (an XSLT pattern) into an expression that selects every node the pattern matches. By the XSLT
/// definition a node N matches pattern P if N is in <c>root(N)//(P)</c>: <c>a/b</c> matches every b under an a,
/// wherever it is. The expression is evaluated once per document with the document node as context.
/// </summary>
internal static class RulePattern
{
    public static Expr ToMatchExpression(Expr pattern)
    {
        if (pattern is SetExpr { Operator: SetOperator.Union } union)
        {
            return new SetExpr(SetOperator.Union, ToMatchExpression(union.Left), ToMatchExpression(union.Right), union.Position);
        }

        if (IsAbsolute(pattern))
        {
            return pattern;
        }

        switch (Leftmost(pattern))
        {
            case StepExpr { Axis: Axis.Child, Predicates.Count: 0 } step:
                // "//name" without predicates is the descendant axis from the root, without the detour over every node.
                return ReplaceLeftmost(pattern, new PathExpr(new RootExpr(step.Position), new StepExpr(Axis.Descendant, step.Test, [], step.Position), step.Position));
            case StepExpr or FilterExpr or ContextItemExpr:
                {
                    var anywhere = new PathExpr(new RootExpr(pattern.Position), new StepExpr(Axis.DescendantOrSelf, NodeTest.AnyNode, [], pattern.Position), pattern.Position);
                    return new PathExpr(anywhere, pattern, pattern.Position);
                }

            default:
                throw new XPathStaticException(ErrorCodes.Unsupported, "The rule context is not a pattern the engine supports.", pattern.Position);
        }
    }

    private static bool IsAbsolute(Expr expression) => Leftmost(expression) switch
    {
        RootExpr => true,
        FilterExpr filter => IsAbsoluteSelection(filter.Primary),
        SetExpr set => IsAbsoluteSelection(set),
        _ => false,
    };

    private static bool IsAbsoluteSelection(Expr expression) => expression switch
    {
        SetExpr set => IsAbsoluteSelection(set.Left) && IsAbsoluteSelection(set.Right),
        _ => IsAbsolute(expression),
    };

    private static Expr Leftmost(Expr expression)
    {
        while (expression is PathExpr path)
        {
            expression = path.Left;
        }

        return expression;
    }

    private static Expr ReplaceLeftmost(Expr expression, Expr replacement) => expression is PathExpr path
        ? new PathExpr(ReplaceLeftmost(path.Left, replacement), path.Right, path.Position)
        : replacement;
}
