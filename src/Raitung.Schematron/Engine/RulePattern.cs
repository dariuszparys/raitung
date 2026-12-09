using Raitung.Schematron.XPath;

namespace Raitung.Schematron.Engine;

/// <summary>
/// Turns a rule context (an XSLT pattern) into an expression that selects every node the pattern matches. By the XSLT
/// definition a node N matches pattern P if N is in <c>root(N)//(P)</c>: <c>a/b</c> matches every b under an a,
/// wherever it is. The expression is evaluated once per document with the document node as context.
/// </summary>
internal static class RulePattern
{
    // Both pinned Peppol layers use non-positional match predicates. Only predicates on the pattern's
    // own path are recovery boundaries. An error inside a nested expression belongs to the enclosing
    // candidate. Assertions never pass through here.
    public static Expr RecoverPredicateErrors(Expr pattern, string source) => pattern switch
    {
        PathExpr path => new PathExpr(RecoverPredicateErrors(path.Left, source), RecoverPredicateErrors(path.Right, source), path.Position),
        SetExpr set => new SetExpr(set.Operator, RecoverPredicateErrors(set.Left, source), RecoverPredicateErrors(set.Right, source), set.Position),
        StepExpr { Predicates.Count: > 0 } step => new StepExpr(step.Axis, step.Test, Protect(step.Predicates, source), step.Position),
        FilterExpr filter => new FilterExpr(RecoverPredicateErrors(filter.Primary, source), Protect(filter.Predicates, source), filter.Position),
        _ => pattern,
    };

    private static Expr[] Protect(IReadOnlyList<Expr> predicates, string source) =>
        predicates.Select(p => p is LiteralExpr ? p : new MatchPredicate(p, source)).ToArray();

    private sealed class MatchPredicate(Expr predicate, string source) : Expr(predicate.Position)
    {
        public override Sequence Evaluate(Focus focus, Frame frame, DynamicContext context)
        {
            try
            {
                var result = predicate.Evaluate(focus, frame, context);
                // Numeric predicates select a position. Every other predicate uses its effective boolean value,
                // which can itself raise a dynamic error.
                return result.Count == 1 && result[0] is AtomicValue { IsNumeric: true }
                    ? result : Sequence.Of(Values.EffectiveBoolean(result));
            }
            catch (XPathException error) when (error.Code != ErrorCodes.XTDE0640)
            {
                context.NoteSaxonDeparture($"Saxon treated a candidate for the rule context '{source}' as a non-match after {error.Code}.");
                return Sequence.False;
            }
        }
    }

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
