using System.Text;
using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron.Engine;

/// <summary>
/// Validates one document: for each pattern, every node is processed by the first rule (in document order of the
/// rules) whose context matches it, as the XSLT that SchXslt and the ISO skeleton generate does.
/// </summary>
internal static class Runner
{
    public static SchematronResult Run(CompiledSchema schema, XdmDocument document, bool saxonCompatible)
    {
        var context = new DynamicContext(document, schema.Globals, schema.Documents, saxonCompatible);
        var findings = new List<SchematronFinding>();
        var nodes = document.Nodes;
        var firstRule = new int[nodes.Length];
        var fired = 0;
        var documentFocus = Focus.Of(document.Root);
        foreach (var pattern in schema.Patterns)
        {
            Array.Fill(firstRule, -1);
            for (var r = 0; r < pattern.Rules.Count; r++)
            {
                var rule = pattern.Rules[r];
                Sequence matched;
                try
                {
                    matched = rule.Match.Evaluate(documentFocus, new Frame(rule.MatchFrameSize, documentFocus), context);
                }
                catch (XPathException e)
                {
                    findings.Add(Error(rule, null, document.Root, e));
                    continue;
                }

                foreach (var item in matched)
                {
                    if (item is XdmNode node && ReferenceEquals(node.Document, document) && firstRule[node.Order] < 0)
                    {
                        firstRule[node.Order] = r;
                    }
                }
            }

            for (var i = 0; i < nodes.Length; i++)
            {
                if (firstRule[i] >= 0)
                {
                    fired++;
                    Fire(pattern.Rules[firstRule[i]], nodes[i], context, findings);
                }
            }
        }

        return new SchematronResult(findings, context.TakeNotices() ?? [], fired);
    }

    private static void Fire(CompiledRule rule, XdmNode node, DynamicContext context, List<SchematronFinding> findings)
    {
        var focus = Focus.Of(node);
        var frame = new Frame(rule.FrameSize, focus);
        foreach (var (slot, value) in rule.Lets)
        {
            frame.SetLazy(slot, value);
        }

        foreach (var assertion in rule.Assertions)
        {
            try
            {
                // An assert fires when its test is false, a report when it is true.
                if (assertion.Test.EvaluateBoolean(focus, frame, context) != assertion.IsReport)
                {
                    continue;
                }

                findings.Add(new SchematronFinding
                {
                    Outcome = assertion.IsReport ? SchematronOutcome.Reported : SchematronOutcome.Failed,
                    Id = assertion.Id,
                    Flag = assertion.Flag,
                    Role = assertion.Role,
                    Message = Message(assertion, focus, frame, context),
                    Location = node.Path,
                    LineNumber = node.Line,
                    LinePosition = node.Column,
                    Test = assertion.TestSource,
                    PatternId = rule.PatternId,
                    RuleContext = rule.ContextSource,
                });
            }
            catch (XPathException e)
            {
                findings.Add(Error(rule, assertion, node, e));
            }
        }
    }

    private static SchematronFinding Error(CompiledRule rule, CompiledAssertion? assertion, XdmNode node, XPathException error) => new()
    {
        Outcome = SchematronOutcome.Error,
        Id = assertion?.Id,
        Flag = assertion?.Flag,
        Role = assertion?.Role,
        Message = assertion is null
            ? $"The context of the rule \"{rule.ContextSource}\" could not be evaluated: {error.Code}: {error.Message}"
            : $"The test of {assertion.Id ?? "an assertion"} could not be evaluated: {error.Code}: {error.Message}",
        Location = node.Path,
        LineNumber = node.Line,
        LinePosition = node.Column,
        Test = assertion?.TestSource,
        PatternId = rule.PatternId,
        RuleContext = rule.ContextSource,
        ErrorCode = error.Code,
    };

    private static string Message(CompiledAssertion assertion, Focus focus, Frame frame, DynamicContext context)
    {
        var builder = new StringBuilder();
        foreach (var part in assertion.Message)
        {
            switch (part)
            {
                case TextPart text:
                    builder.Append(text.Text);
                    break;
                case ValueOfPart valueOf:
                    {
                        // xsl:value-of joins the items of a sequence with a space.
                        var first = true;
                        foreach (var item in valueOf.Select.Evaluate(focus, frame, context))
                        {
                            if (!first)
                            {
                                builder.Append(' ');
                            }

                            builder.Append(Values.Atomize(item).Lexical);
                            first = false;
                        }

                        break;
                    }

                case NamePart name:
                    {
                        var target = name.Path is null ? focus.Item : name.Path.Evaluate(focus, frame, context) is { Count: > 0 } selected ? selected[0] : null;
                        if (target is XdmNode { Kind: XdmNodeKind.Element or XdmNodeKind.Attribute } named)
                        {
                            builder.Append(named.QualifiedName);
                        }

                        break;
                    }
            }
        }

        return Functions.NormalizeSpace(builder.ToString());
    }
}
