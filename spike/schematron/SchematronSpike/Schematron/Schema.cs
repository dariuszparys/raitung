using System.Xml;
using System.Xml.Linq;
using SchematronSpike.XPath;

namespace SchematronSpike.Schematron;

/// <summary>Something the engine could not load, with expression and location, so that nothing slips through silently.</summary>
public sealed record LoadError(string File, int Line, string Where, string? Id, string Expression, string Message, int Column)
{
    public override string ToString() =>
        $"{Path.GetFileName(File)}:{Line} [{Where}{(Id is null ? "" : " " + Id)}] {Message} (character {Column + 1}) in: {Shorten(Expression)}";

    private static string Shorten(string s)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= 160 ? s : s[..160] + " …";
    }
}

public sealed record SchLet(string Name, Expr? Value, string Source, int Line);

public sealed record SchAssert(bool IsReport, string Id, string? Flag, Expr? Test, string TestSource, int Line, string Text);

public sealed record SchRule(Expr? Match, string ContextSource, int Line, List<SchLet> Lets, List<SchAssert> Asserts);

public sealed record SchPattern(string? Id, List<SchRule> Rules);

public sealed class Schema
{
    public const string Namespace = "http://purl.oclc.org/dsdl/schematron";
    private static readonly XNamespace Sch = Namespace;
    private static readonly XNamespace Xsl = "http://www.w3.org/1999/XSL/Transform";

    private sealed record SourceFile(string Path);

    public required string File { get; init; }
    public string Title { get; private set; } = "";
    public StaticContext Static { get; } = new();

    /// <summary>
    /// Global variables: <c>let</c> under <c>schema</c> and under <c>pattern</c>. The reference compilers
    /// (ISO skeleton, SchXslt) turn both into global xsl:variable; the rule files rely on that.
    /// </summary>
    public List<SchLet> Lets { get; } = [];
    public List<SchPattern> Patterns { get; } = [];
    public List<UserFunction> Functions { get; } = [];
    public List<LoadError> Errors { get; } = [];
    public List<string> Notes { get; } = [];

    public int RuleCount => Patterns.Sum(p => p.Rules.Count);
    public int AssertCount => Patterns.Sum(p => p.Rules.Sum(r => r.Asserts.Count));
    public int LetCount => Lets.Count + Patterns.Sum(p => p.Rules.Sum(r => r.Lets.Count));

    private static XDocument LoadDocument(string file)
    {
        var document = XDocument.Load(file, LoadOptions.SetLineInfo);
        document.AddAnnotation(new SourceFile(Path.GetFullPath(file)));
        return document;
    }

    public static Schema Load(string file)
    {
        var schema = new Schema { File = Path.GetFullPath(file) };
        var root = LoadDocument(file).Root!;
        if (root.Name != Sch + "schema")
        {
            throw new InvalidDataException($"{file}: the root element is not a Schematron <schema>.");
        }

        var binding = (string?)root.Attribute("queryBinding") ?? "xslt";
        if (binding is not ("xslt2" or "xslt3" or "xpath2"))
        {
            schema.Fail(root, "schema", null, binding, $"queryBinding \"{binding}\" is not supported (expected xslt2).");
        }

        var children = schema.ResolveIncludes(root);

        // First all prefixes, variable names and function signatures, then the expressions:
        // declarations may come after their first use in the file.
        foreach (var ns in children.Where(c => c.Name == Sch + "ns"))
        {
            schema.Static.Namespaces[(string)ns.Attribute("prefix")!] = (string)ns.Attribute("uri")!;
        }

        var variables = new HashSet<string>(StringComparer.Ordinal);
        schema.Static.KnownVariables = variables;
        var globalLets = children.Where(c => c.Name == Sch + "let")
            .Concat(children.Where(c => c.Name == Sch + "pattern").SelectMany(p => p.Elements(Sch + "let")))
            .ToList();
        foreach (var let in globalLets)
        {
            if (!variables.Add((string)let.Attribute("name")!))
            {
                schema.Fail(let, "let", (string)let.Attribute("name")!, "", "Global variable is declared twice.");
            }
        }

        var functionElements = children.Where(c => c.Name == Xsl + "function").ToList();
        var functions = functionElements.Select(schema.DeclareFunction).ToList();
        for (var i = 0; i < functions.Count; i++)
        {
            if (functions[i] is { } function)
            {
                schema.CompileFunction(functionElements[i], function, variables);
                schema.Functions.Add(function);
            }
        }

        var phases = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var child in children)
        {
            if (child.Name.Namespace != Sch)
            {
                if (child.Name != Xsl + "function")
                {
                    schema.Fail(child, "schema", null, child.Name.LocalName, $"Foreign element <{child.Name.LocalName}> ({child.Name.NamespaceName}) is not supported.");
                }

                continue;
            }

            switch (child.Name.LocalName)
            {
                case "title":
                    schema.Title = child.Value.Trim();
                    break;
                case "ns" or "p" or "diagnostics":
                    break;
                case "phase":
                    phases[(string?)child.Attribute("id") ?? ""] = child.Elements(Sch + "active").Select(a => (string?)a.Attribute("pattern") ?? "").ToHashSet(StringComparer.Ordinal);
                    break;
                case "let":
                    schema.Lets.Add(schema.ReadLet(child));
                    break;
                case "pattern":
                    schema.Patterns.Add(schema.ReadPattern(child, variables));
                    break;
                default:
                    schema.Fail(child, "schema", null, child.Name.LocalName, $"Schematron element <{child.Name.LocalName}> is not supported.");
                    break;
            }
        }

        var defaultPhase = (string?)root.Attribute("defaultPhase");
        if (defaultPhase is not (null or "#ALL"))
        {
            if (phases.TryGetValue(defaultPhase, out var active))
            {
                schema.Patterns.RemoveAll(p => p.Id is null || !active.Contains(p.Id));
                schema.Notes.Add($"defaultPhase \"{defaultPhase}\": {schema.Patterns.Count} patterns active.");
            }
            else
            {
                schema.Fail(root, "schema", null, defaultPhase, "defaultPhase refers to an unknown phase.");
            }
        }
        else if (phases.Count > 0)
        {
            schema.Notes.Add($"{phases.Count} phases declared, no defaultPhase: all patterns are active.");
        }

        return schema;
    }

    /// <summary>Replaces <c>include</c> with the root element of the target file. Only files below the rule folder.</summary>
    private List<XElement> ResolveIncludes(XElement root)
    {
        var result = new List<XElement>();
        foreach (var child in root.Elements())
        {
            if (child.Name != Sch + "include")
            {
                result.Add(child);
                continue;
            }

            var href = (string?)child.Attribute("href") ?? "";
            var baseDirectory = Path.GetDirectoryName(File)!;
            var target = Path.GetFullPath(Path.Combine(baseDirectory, href));
            var allowedRoot = Path.GetFullPath(Path.Combine(baseDirectory, ".."));
            if (href.Contains(':') || !target.StartsWith(allowedRoot, StringComparison.Ordinal) || !System.IO.File.Exists(target))
            {
                Fail(child, "schema", null, href, "include: the target file is missing or lies outside the rule folder.");
                continue;
            }

            var included = LoadDocument(target).Root!;
            if (included.Descendants(Sch + "include").Any())
            {
                Fail(child, "schema", null, href, "Nested include is not resolved in the spike.");
            }

            result.Add(included);
        }

        return result;
    }

    private void Fail(XElement element, string where, string? id, string expression, string message, int column = 0) =>
        Errors.Add(new LoadError(element.Document?.Annotation<SourceFile>()?.Path ?? File, ((IXmlLineInfo)element).LineNumber, where, id, expression, message, column));

    private Expr? Compile(XElement element, string where, string? id, string? source)
    {
        if (source is null)
        {
            Fail(element, where, id, "", "The attribute holding the expression is missing.");
            return null;
        }

        try
        {
            return Parser.Parse(source, Static);
        }
        catch (XPathStaticException e)
        {
            Fail(element, where, id, source, e.Message, e.Position);
            return null;
        }
    }

    private UserFunction? DeclareFunction(XElement element)
    {
        var name = (string?)element.Attribute("name") ?? "";
        var parts = name.Split(':');
        if (parts.Length != 2 || !Static.Namespaces.TryGetValue(parts[0], out var uri))
        {
            Fail(element, "function", name, name, "The function name needs a prefix declared with <ns>.");
            return null;
        }

        var function = new UserFunction(name);
        foreach (var parameter in element.Elements(Xsl + "param"))
        {
            var type = SequenceType.Parse((string?)parameter.Attribute("as"));
            if (type is null)
            {
                Fail(parameter, "function", name, (string?)parameter.Attribute("as") ?? "", "The type of the parameter is not supported.");
                return null;
            }

            function.Parameters.Add(((string)parameter.Attribute("name")!, type));
        }

        if (SequenceType.Parse((string?)element.Attribute("as")) is not { } returnType)
        {
            Fail(element, "function", name, (string?)element.Attribute("as") ?? "", "The return type is not supported.");
            return null;
        }

        function.ReturnType = returnType;
        var arity = function.Parameters.Count;
        Static.Functions.Add(new FunctionDefinition(uri, parts[1], arity, arity, function.Invoke));
        return function;
    }

    private void CompileFunction(XElement element, UserFunction function, HashSet<string> variables)
    {
        var added = new List<string>();
        foreach (var (name, _) in function.Parameters)
        {
            if (variables.Add(name))
            {
                added.Add(name);
            }
        }

        var errorsBefore = Errors.Count;
        var body = CompileBody(element.Elements().Where(e => e.Name != Xsl + "param"), function.Name, variables, added);
        function.Body = Errors.Count == errorsBefore ? body : null;
        variables.ExceptWith(added);
    }

    private List<Instruction> CompileBody(IEnumerable<XElement> elements, string function, HashSet<string> variables, List<string> added)
    {
        var body = new List<Instruction>();
        foreach (var element in elements)
        {
            if (element.Name == Xsl + "variable")
            {
                var name = (string)element.Attribute("name")!;
                var select = (string?)element.Attribute("select");
                if (select is not null)
                {
                    body.Add(new VariableInstruction(name, Compile(element, "function", function, select), null));
                }
                else if (!element.HasElements)
                {
                    body.Add(new VariableInstruction(name, null, element.Value));
                }
                else if (element.Attribute("as") is { } declared && SequenceType.Parse(declared.Value) is { } type)
                {
                    // With as the content is a sequence; without as it would be a temporary tree.
                    var local = new List<string>();
                    body.Add(new VariableInstruction(name, null, null, CompileBody(element.Elements(), function, variables, local), type));
                    variables.ExceptWith(local);
                }
                else
                {
                    Fail(element, "function", function, name, "xsl:variable with element content and no (supported) as is not supported.");
                }

                if (variables.Add(name))
                {
                    added.Add(name);
                }
            }
            else if (element.Name == Xsl + "sequence")
            {
                if (Compile(element, "function", function, (string?)element.Attribute("select")) is { } select)
                {
                    body.Add(new SequenceInstruction(select));
                }
            }
            else if (element.Name == Xsl + "choose")
            {
                var whens = new List<(Expr, List<Instruction>)>();
                List<Instruction>? otherwise = null;
                foreach (var branch in element.Elements())
                {
                    // Variables of a branch are only in scope there.
                    var local = new List<string>();
                    if (branch.Name == Xsl + "when" && Compile(branch, "function", function, (string?)branch.Attribute("test")) is { } test)
                    {
                        whens.Add((test, CompileBody(branch.Elements(), function, variables, local)));
                    }
                    else if (branch.Name == Xsl + "otherwise")
                    {
                        otherwise = CompileBody(branch.Elements(), function, variables, local);
                    }

                    variables.ExceptWith(local);
                }

                body.Add(new ChooseInstruction(whens, otherwise));
            }
            else
            {
                Fail(element, "function", function, element.Name.LocalName, $"XSLT instruction <xsl:{element.Name.LocalName}> is not supported.");
            }
        }

        return body;
    }

    private SchLet ReadLet(XElement element)
    {
        var name = (string)element.Attribute("name")!;
        var source = (string?)element.Attribute("value");
        if (element.Attribute("as") is { } type)
        {
            Notes.Add($"let {name}: the type as=\"{type.Value}\" is not checked.");
        }

        return new SchLet(name, Compile(element, "let", name, source), source ?? "", ((IXmlLineInfo)element).LineNumber);
    }

    private SchPattern ReadPattern(XElement element, HashSet<string> variables)
    {
        var id = (string?)element.Attribute("id");
        var pattern = new SchPattern(id, []);
        if (element.Attribute("abstract") is not null || element.Attribute("is-a") is not null)
        {
            Fail(element, "pattern", id, "abstract/is-a", "Abstract patterns are not resolved in the spike.");
            return pattern;
        }

        foreach (var child in element.Elements())
        {
            switch (child.Name.Namespace == Sch ? child.Name.LocalName : "?")
            {
                case "title" or "p":
                    break;
                case "let":
                    Lets.Add(ReadLet(child));
                    break;
                case "rule":
                    pattern.Rules.Add(ReadRule(child, variables));
                    break;
                default:
                    Fail(child, "pattern", id, child.Name.LocalName, $"Element <{child.Name.LocalName}> in <pattern> is not supported.");
                    break;
            }
        }

        return pattern;
    }

    private SchRule ReadRule(XElement element, HashSet<string> variables)
    {
        var contextSource = (string?)element.Attribute("context") ?? "";
        var line = ((IXmlLineInfo)element).LineNumber;
        Expr? match = null;
        if (element.Attribute("abstract") is not null)
        {
            Fail(element, "rule", null, contextSource, "Abstract rules are not resolved in the spike.");
        }
        else if (Compile(element, "context", null, contextSource) is { } context)
        {
            try
            {
                match = ToMatchSet(context);
            }
            catch (XPathStaticException e)
            {
                Fail(element, "context", null, contextSource, e.Message, e.Position);
            }
        }

        var rule = new SchRule(match, contextSource, line, [], []);
        var added = new List<string>();
        foreach (var child in element.Elements())
        {
            switch (child.Name.Namespace == Sch ? child.Name.LocalName : "?")
            {
                case "let":
                    rule.Lets.Add(ReadLet(child));
                    if (variables.Add(rule.Lets[^1].Name))
                    {
                        added.Add(rule.Lets[^1].Name);
                    }

                    break;
                case "assert" or "report":
                    var id = (string?)child.Attribute("id") ?? $"(no id, line {((IXmlLineInfo)child).LineNumber})";
                    var testSource = (string?)child.Attribute("test");
                    foreach (var valueOf in child.Elements(Sch + "value-of"))
                    {
                        // Message texts are not compared, but their expressions must compile.
                        Compile(valueOf, "value-of", id, (string?)valueOf.Attribute("select"));
                    }

                    rule.Asserts.Add(new SchAssert(
                        child.Name.LocalName == "report",
                        id,
                        (string?)child.Attribute("flag"),
                        Compile(child, child.Name.LocalName, id, testSource),
                        testSource ?? "",
                        ((IXmlLineInfo)child).LineNumber,
                        string.Join(' ', child.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
                    break;
                default:
                    Fail(child, "rule", null, child.Name.LocalName, $"Element <{child.Name.LocalName}> in <rule> is not supported.");
                    break;
            }
        }

        variables.ExceptWith(added);
        return rule;
    }

    /// <summary>
    /// The rule context is an XSLT pattern, not a path from the root: <c>a/b</c> matches every b under an a,
    /// wherever it is. Every relative branch of a union therefore becomes <c>//branch</c>; the match set is
    /// computed once per document.
    /// </summary>
    private static Expr ToMatchSet(Expr context)
    {
        if (context is UnionExpr union)
        {
            return new UnionExpr(ToMatchSet(union.Left), ToMatchSet(union.Right), union.Position);
        }

        var leftmost = context;
        while (leftmost is SlashExpr slash)
        {
            leftmost = slash.Left;
        }

        switch (leftmost)
        {
            case RootExpr:
                return context;
            case AxisStepExpr { Axis: Axis.Child or Axis.Attribute or Axis.Self }:
                var root = new RootExpr(context.Position);
                var anywhere = new SlashExpr(root, new AxisStepExpr(Axis.DescendantOrSelf, new NodeTest(NodeKind.Any, null, null), [], context.Position), context.Position);
                return new SlashExpr(anywhere, context, context.Position);
            default:
                throw new XPathStaticException($"The rule context starts with {leftmost.GetType().Name}; not supported as a pattern.", leftmost.Position);
        }
    }
}
