using System.Text;
using System.Xml.Linq;
using SchematronSpike.XPath;

namespace SchematronSpike.Schematron;

public enum FindingKind
{
    /// <summary>assert violated (svrl:failed-assert).</summary>
    FailedAssert,

    /// <summary>report fired (svrl:successful-report).</summary>
    SuccessfulReport,

    /// <summary>The expression ran into a runtime error; Saxon would abort the whole validation here.</summary>
    DynamicError,

    /// <summary>The rule could not be loaded and was not checked.</summary>
    Unsupported,
}

public sealed record Finding(FindingKind Kind, string Id, string? Flag, string Location, string Detail);

/// <summary>Runs a loaded schema against a document: per pattern and node only the first matching rule.</summary>
public static class Runner
{
    /// <summary>Counter for the report: how often "first matching rule per pattern and node" actually displaced something.</summary>
    public static long SkippedByFirstMatch { get; private set; }

    public static long RulesFired { get; private set; }

    public static List<Finding> Run(Schema schema, XDocument document)
    {
        var findings = new List<Finding>();
        var dynamic = new DynamicContext { DocumentResolver = CreateResolver(schema) };
        foreach (var error in schema.Errors.Where(e => e.Where is "schema" or "function"))
        {
            findings.Add(new Finding(FindingKind.Unsupported, error.Where == "schema" ? "(schema)" : $"(function {error.Id})", null, "/", error.Message));
        }

        var globals = BindGlobals(schema, document, dynamic, findings);
        var patternFocus = new Focus(document, 1, 1, globals, dynamic);
        foreach (var pattern in schema.Patterns)
        {
            var claimed = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var rule in pattern.Rules)
            {
                if (rule.Match is null)
                {
                    // Without the context it is unknown which nodes the rule would have claimed, also for the rules after it.
                    findings.Add(new Finding(FindingKind.Unsupported, $"(rule context line {rule.Line})", null, "/", rule.ContextSource));
                    continue;
                }

                List<object> nodes;
                try
                {
                    nodes = Evaluator.Eval(rule.Match, patternFocus);
                }
                catch (XPathDynamicException e)
                {
                    findings.Add(new Finding(FindingKind.DynamicError, $"(rule context line {rule.Line})", null, "/", e.Message));
                    continue;
                }

                foreach (var node in nodes)
                {
                    if (node is not XObject contextNode)
                    {
                        continue;
                    }

                    if (!claimed.Add(node))
                    {
                        // An earlier rule of the same pattern has already checked the node.
                        SkippedByFirstMatch++;
                        continue;
                    }

                    RulesFired++;

                    FireRule(rule, patternFocus.With(node, 1, 1), LocationOf(contextNode), findings);
                }
            }
        }

        return findings;
    }

    /// <summary>
    /// Global variables as in XSLT: the context is the document node, the value is computed on first use,
    /// and each one sees all the others. So an error only hits the rule that uses the variable.
    /// </summary>
    public static VarScope? BindGlobals(Schema schema, XDocument document, DynamicContext dynamic, List<Finding> findings)
    {
        VarScope? globals = null;
        foreach (var let in schema.Lets)
        {
            if (let.Value is null)
            {
                findings.Add(new Finding(FindingKind.Unsupported, $"(let {let.Name})", null, "/", let.Source));
            }

            var value = let.Value;
            var name = let.Name;
            globals = new VarScope(
                name,
                () => value is null
                    ? throw new XPathDynamicException("XPST0008", $"Variable ${name} could not be loaded.")
                    : Evaluator.Eval(value, new Focus(document, 1, 1, dynamic.Globals, dynamic)),
                globals);
        }

        dynamic.Globals = globals;
        return globals;
    }

    private static Focus BindLets(List<SchLet> lets, Focus focus, List<Finding> findings, string location)
    {
        foreach (var let in lets)
        {
            if (let.Value is null)
            {
                findings.Add(new Finding(FindingKind.Unsupported, $"(let {let.Name})", null, location, let.Source));
                continue;
            }

            try
            {
                focus = focus.Bind(let.Name, Evaluator.Eval(let.Value, focus));
            }
            catch (XPathDynamicException e)
            {
                findings.Add(new Finding(FindingKind.DynamicError, $"(let {let.Name})", null, location, e.Message));
            }
        }

        return focus;
    }

    private static void FireRule(SchRule rule, Focus focus, string location, List<Finding> findings)
    {
        focus = BindLets(rule.Lets, focus, findings, location);
        foreach (var assert in rule.Asserts)
        {
            if (assert.Test is null)
            {
                findings.Add(new Finding(FindingKind.Unsupported, assert.Id, assert.Flag, location, assert.TestSource));
                continue;
            }

            try
            {
                var holds = Conv.EffectiveBoolean(Evaluator.Eval(assert.Test, focus));
                if (holds == assert.IsReport)
                {
                    findings.Add(new Finding(assert.IsReport ? FindingKind.SuccessfulReport : FindingKind.FailedAssert, assert.Id, assert.Flag, location, assert.Text));
                }
            }
            catch (XPathDynamicException e)
            {
                findings.Add(new Finding(FindingKind.DynamicError, assert.Id, assert.Flag, location, e.Message));
            }
        }
    }

    /// <summary>Only files next to the rule file, only by their file name; no network, no arbitrary path.</summary>
    private static Func<string, XDocument> CreateResolver(Schema schema)
    {
        var directory = Path.GetDirectoryName(schema.File)!;
        var cache = new Dictionary<string, XDocument>(StringComparer.Ordinal);
        return uri =>
        {
            if (cache.TryGetValue(uri, out var cached))
            {
                return cached;
            }

            if (uri.Length == 0 || uri != Path.GetFileName(uri) || uri.Contains(':'))
            {
                throw new XPathDynamicException("FODC0002", $"document('{uri}'): only supplied files next to the rule file are allowed.");
            }

            var path = Path.Combine(directory, uri);
            if (!File.Exists(path))
            {
                throw new XPathDynamicException("FODC0002", $"document('{uri}'): the file is missing next to the rule file.");
            }

            return cache[uri] = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        };
    }

    /// <summary>Location as <c>/Name[n]/Name[n]/@attr</c>, without namespaces: the common form for the comparison.</summary>
    public static string LocationOf(XObject node)
    {
        var segments = new List<string>();
        for (var current = node; current is not null && current is not XDocument; current = Evaluator.ParentOf(current))
        {
            switch (current)
            {
                case XElement element:
                    var index = 1;
                    foreach (var sibling in element.ElementsBeforeSelf())
                    {
                        if (sibling.Name == element.Name)
                        {
                            index++;
                        }
                    }

                    segments.Add($"{element.Name.LocalName}[{index}]");
                    break;
                case XAttribute attribute:
                    segments.Add("@" + attribute.Name.LocalName);
                    break;
                case XText text:
                    segments.Add($"text()[{text.NodesBeforeSelf().OfType<XText>().Count() + 1}]");
                    break;
                case XComment comment:
                    segments.Add($"comment()[{comment.NodesBeforeSelf().OfType<XComment>().Count() + 1}]");
                    break;
                default:
                    segments.Add("node()");
                    break;
            }
        }

        segments.Reverse();
        return new StringBuilder("/").AppendJoin('/', segments).ToString();
    }
}
