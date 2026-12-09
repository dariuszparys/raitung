using System.Text;
using System.Xml;
using System.Xml.Linq;
using Raitung.Schematron.XPath;

namespace Raitung.Schematron.Engine;

/// <summary>
/// Reads an ISO Schematron schema (with includes, abstract patterns and rules, phases, lets and
/// <c>xsl:function</c>) and compiles every expression. All problems are collected and reported together; nothing that
/// cannot be evaluated is silently skipped.
/// </summary>
internal sealed class SchemaLoader
{
    public const string SchematronNamespace = "http://purl.oclc.org/dsdl/schematron";
    private const int MaxIncludeDepth = 32;

    private static readonly XNamespace Sch = SchematronNamespace;
    private static readonly XNamespace Xsl = StaticContext.XsltNamespace;

    private readonly SchematronResources _resources;
    private readonly List<SchematronLoadError> _errors = [];
    private readonly Dictionary<string, string> _namespaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StaticContext> _contexts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node> _abstractRules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node> _abstractPatterns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _globalIndexes = new(StringComparer.Ordinal);
    private readonly FunctionLibrary _functions = new(Functions.Standard);

    private readonly bool _recoverMatchErrors;

    private SchemaLoader(SchematronResources resources, SchematronOptions options)
    {
        _resources = resources;
        _recoverMatchErrors = options.RecoverMatchErrors && options.SaxonCompatible;
    }

    /// <summary>An element of the schema with includes resolved; <see cref="File"/> is the rule file it comes from.</summary>
    private sealed record Node(XElement Element, string File, List<Node> Children)
    {
        public int Line => ((IXmlLineInfo)Element).LineNumber;

        public bool Is(XNamespace ns, string localName) => Element.Name == ns + localName;
    }

    /// <summary>The parameters of an instantiated abstract pattern.</summary>
    private sealed class Parameters(IReadOnlyDictionary<string, string> values)
    {
        public string Substitute(string text)
        {
            if (!text.Contains('$', StringComparison.Ordinal))
            {
                return text;
            }

            var builder = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '$')
                {
                    var end = i + 1;
                    while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '-' or '.' or ':'))
                    {
                        end++;
                    }

                    // Whole names only: with parameters "Invoice" and "Invoice_Line", "$Invoice_Line" is the second.
                    if (values.TryGetValue(text[(i + 1)..end], out var value))
                    {
                        builder.Append(value);
                        i = end - 1;
                        continue;
                    }
                }

                builder.Append(text[i]);
            }

            return builder.ToString();
        }
    }

    public static CompiledSchema Load(SchematronResources resources, string path, Stream? content, SchematronOptions options)
    {
        var loader = new SchemaLoader(resources, options);
        var schema = loader.Compile(path, content, options);
        if (loader._errors.Count > 0 || schema is null)
        {
            throw new SchematronLoadException(loader._errors);
        }

        return schema;
    }

    private void Fail(Node node, string where, string expression, string message, string? code = ErrorCodes.Unsupported, int position = 0) =>
        _errors.Add(new SchematronLoadError(node.File, node.Line, where, expression, message, code, position));

    private void Fail(string file, string message) =>
        _errors.Add(new SchematronLoadError(file, 0, "schema", string.Empty, message, null, 0));

    private XDocument? ReadXml(string path, Stream? content, Node? includedFrom)
    {
        Stream? stream = content;
        try
        {
            stream ??= _resources.Open(path);
            if (stream is null)
            {
                if (includedFrom is null)
                {
                    Fail(path, "The rule file does not exist among the resources.");
                }
                else
                {
                    Fail(includedFrom, "include", path, "The included file does not exist among the resources.", null);
                }

                return null;
            }

            using var reader = XmlReader.Create(stream, XdmDocument.ReaderSettings(), path);
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            _errors.Add(new SchematronLoadError(path, e.LineNumber, "schema", string.Empty, $"The rule file is not well-formed XML: {e.Message}", null, 0));
            return null;
        }
        finally
        {
            if (content is null)
            {
                stream?.Dispose();
            }
        }
    }

    /// <summary>Builds the element tree with every <c>include</c> replaced by the root element of its target.</summary>
    private Node Expand(XElement element, string file, List<string> chain)
    {
        var node = new Node(element, file, []);
        foreach (var child in element.Elements())
        {
            if (child.Name != Sch + "include")
            {
                node.Children.Add(Expand(child, file, chain));
                continue;
            }

            var include = new Node(child, file, []);
            var href = (string?)child.Attribute("href") ?? string.Empty;
            var target = SchematronResources.Normalize(file, href);
            if (target is null)
            {
                Fail(include, "include", href, "The include target is not a relative path inside the rule resources.", null);
            }
            else if (chain.Contains(target) || chain.Count >= MaxIncludeDepth)
            {
                Fail(include, "include", href, "The includes form a cycle or are nested too deeply.", null);
            }
            else if (ReadXml(target, null, include)?.Root is { } root)
            {
                chain.Add(target);
                node.Children.Add(Expand(root, target, chain));
                chain.RemoveAt(chain.Count - 1);
            }
        }

        return node;
    }

    private StaticContext ContextFor(string file)
    {
        if (!_contexts.TryGetValue(file, out var context))
        {
            context = new StaticContext(_functions, _namespaces, _globalIndexes) { BaseUri = file };
            _contexts[file] = context;
        }

        return context;
    }

    private Expr? CompileExpression(Node node, string where, string? source, StaticContext context, VariableScope scope)
    {
        if (source is null)
        {
            Fail(node, where, string.Empty, "The expression is missing.", ErrorCodes.XPST0003);
            return null;
        }

        try
        {
            return Parser.Parse(source, context, scope);
        }
        catch (XPathStaticException e)
        {
            Fail(node, where, source, e.Message, e.Code, e.Position);
            return null;
        }
    }

    private static string? Attribute(Node node, string name, Parameters? parameters) =>
        (string?)node.Element.Attribute(name) is { } value ? parameters?.Substitute(value) ?? value : null;

    private CompiledSchema? Compile(string path, Stream? content, SchematronOptions options)
    {
        if (SchematronResources.Normalize(null, path) is not { } mainPath)
        {
            Fail(path, "The rule file path must be relative to the resources.");
            return null;
        }

        var document = ReadXml(mainPath, content, null);
        if (document?.Root is not { } rootElement)
        {
            return null;
        }

        var root = Expand(rootElement, mainPath, [mainPath]);
        if (!root.Is(Sch, "schema"))
        {
            Fail(root, "schema", rootElement.Name.ToString(), "The root element is not an ISO Schematron <schema>.", null);
            return null;
        }

        var binding = (string?)rootElement.Attribute("queryBinding") ?? "xslt";
        if (binding is not ("xslt2" or "xslt3" or "xpath2" or "xpath3" or "xpath31"))
        {
            Fail(root, "schema", binding, $"The query binding \"{binding}\" is not supported; the engine implements XPath 2.0 (xslt2).");
        }

        // Declarations first: prefixes, abstract rules and patterns, global variables, functions. Expressions may
        // refer to declarations that come later in the file.
        var children = root.Children;
        foreach (var ns in children.Where(c => c.Is(Sch, "ns")))
        {
            var prefix = (string?)ns.Element.Attribute("prefix");
            var uri = (string?)ns.Element.Attribute("uri");
            if (prefix is null || uri is null)
            {
                Fail(ns, "ns", string.Empty, "<ns> needs prefix and uri.", null);
                continue;
            }

            if (_namespaces.TryGetValue(prefix, out var existing) && existing != uri)
            {
                Fail(ns, "ns", prefix, $"The prefix \"{prefix}\" is declared twice with different namespaces.", null);
            }

            _namespaces[prefix] = uri;
        }

        var patterns = children.Where(c => c.Is(Sch, "pattern")).ToList();
        foreach (var pattern in patterns)
        {
            if ((string?)pattern.Element.Attribute("abstract") == "true")
            {
                if ((string?)pattern.Element.Attribute("id") is { } id)
                {
                    _abstractPatterns[id] = pattern;
                }
                else
                {
                    Fail(pattern, "pattern", string.Empty, "An abstract pattern needs an id.", null);
                }
            }

            foreach (var rule in pattern.Children.Where(c => c.Is(Sch, "rule") && (string?)c.Element.Attribute("abstract") == "true"))
            {
                if ((string?)rule.Element.Attribute("id") is { } id)
                {
                    _abstractRules[id] = rule;
                }
                else
                {
                    Fail(rule, "rule", string.Empty, "An abstract rule needs an id.", null);
                }
            }
        }

        var phases = children.Where(c => c.Is(Sch, "phase")).ToList();
        var concretePatternIds = patterns.Where(p => (string?)p.Element.Attribute("abstract") != "true")
            .Select(p => (string?)p.Element.Attribute("id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var declaration in phases)
        {
            foreach (var reference in declaration.Children.Where(c => c.Is(Sch, "active")))
            {
                var id = (string?)reference.Element.Attribute("pattern");
                if (string.IsNullOrEmpty(id) || !concretePatternIds.Contains(id))
                {
                    Fail(reference, "active", id ?? string.Empty, $"The phase '{declaration.Element.Attribute("id")?.Value}' references an unknown or abstract pattern '{id}'.", null);
                }
            }
        }

        var phaseIds = phases.Select(p => (string?)p.Element.Attribute("id") ?? string.Empty).ToList();
        var phase = options.Phase ?? (string?)rootElement.Attribute("defaultPhase") ?? "#ALL";
        if (phase == "#DEFAULT")
        {
            phase = (string?)rootElement.Attribute("defaultPhase") ?? "#ALL";
        }

        Node? activePhase = null;
        HashSet<string>? activePatternIds = null;
        if (phase != "#ALL")
        {
            activePhase = phases.Find(p => (string?)p.Element.Attribute("id") == phase);
            if (activePhase is null)
            {
                Fail(root, "schema", phase, $"The phase \"{phase}\" does not exist.", null);
            }
            else
            {
                activePatternIds = activePhase.Children
                    .Where(c => c.Is(Sch, "active"))
                    .Select(c => (string?)c.Element.Attribute("pattern") ?? string.Empty)
                    .ToHashSet(StringComparer.Ordinal);
            }
        }

        // Concrete patterns with their parameters (is-a patterns use the abstract pattern's content).
        var active = new List<(Node Declaration, Node Content, Parameters? Parameters)>();
        foreach (var pattern in patterns)
        {
            if ((string?)pattern.Element.Attribute("abstract") == "true")
            {
                continue;
            }

            var id = (string?)pattern.Element.Attribute("id");
            if (activePatternIds is not null && (id is null || !activePatternIds.Contains(id)))
            {
                continue;
            }

            if (pattern.Element.Attribute("documents") is { } documents)
            {
                Fail(pattern, $"pattern {id}", documents.Value, "Patterns over other documents (documents=\"...\") are not supported.");
                continue;
            }

            if ((string?)pattern.Element.Attribute("is-a") is not { } isA)
            {
                active.Add((pattern, pattern, null));
                continue;
            }

            if (!_abstractPatterns.TryGetValue(isA, out var template))
            {
                Fail(pattern, $"pattern {id}", isA, $"The abstract pattern \"{isA}\" does not exist.", null);
                continue;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var param in pattern.Children.Where(c => c.Is(Sch, "param")))
            {
                // Names are trimmed: the CEN rules declare "Additional_supporting_documents " with a trailing space.
                values[((string?)param.Element.Attribute("name") ?? string.Empty).Trim()] = (string?)param.Element.Attribute("value") ?? string.Empty;
            }

            active.Add((pattern, template, new Parameters(values)));
        }

        // Global variables: schema, active phase and active patterns.
        var globalLets = new List<(Node Let, Parameters? Parameters)>();
        globalLets.AddRange(children.Where(c => c.Is(Sch, "let")).Select(l => (l, (Parameters?)null)));
        if (activePhase is not null)
        {
            globalLets.AddRange(activePhase.Children.Where(c => c.Is(Sch, "let")).Select(l => (l, (Parameters?)null)));
        }

        foreach (var (_, patternContent, parameters) in active)
        {
            globalLets.AddRange(patternContent.Children.Where(c => c.Is(Sch, "let")).Select(l => (l, parameters)));
        }

        var globalNames = new List<string>();
        foreach (var (let, _) in globalLets)
        {
            var name = (string?)let.Element.Attribute("name") ?? string.Empty;
            if (!_globalIndexes.TryAdd(name, globalNames.Count))
            {
                Fail(let, $"let {name}", name, "The global variable is declared twice.", null);
            }

            globalNames.Add(name);
        }

        var functions = children
            .Where(c => c.Element.Name == Xsl + "function")
            .Select(f => (Node: f, Function: DeclareFunction(f)))
            .ToList();

        // Now the expressions.
        var definitions = new List<(Expr Expression, int FrameSize)>();
        foreach (var (let, parameters) in globalLets)
        {
            definitions.Add(CompileLet(let, parameters, new VariableScope(), out var frameSize) is { } value ? (value, frameSize) : (new SequenceExpr([], 0), 0));
        }

        foreach (var (node, function) in functions)
        {
            if (function is not null)
            {
                CompileFunction(node, function);
            }
        }

        foreach (var child in children)
        {
            CheckSchemaChild(child);
        }

        var compiledPatterns = new List<CompiledPattern>();
        foreach (var (declaration, patternContent, parameters) in active)
        {
            compiledPatterns.Add(CompilePattern(declaration, patternContent, parameters));
        }

        return new CompiledSchema(
            ((string?)children.Find(c => c.Is(Sch, "title"))?.Element)?.Trim(),
            (string?)rootElement.Attribute("schemaVersion"),
            phase,
            phaseIds,
            new GlobalVariables(globalNames, definitions),
            compiledPatterns,
            new DocumentSource(_resources),
            ContextFor(mainPath));
    }

    private void CheckSchemaChild(Node child)
    {
        var name = child.Element.Name;
        if (name.Namespace == Sch)
        {
            if (name.LocalName is not ("title" or "ns" or "p" or "let" or "phase" or "pattern" or "diagnostics" or "properties"))
            {
                Fail(child, "schema", name.LocalName, $"The Schematron element <{name.LocalName}> is not supported here.");
            }
        }
        else if (name.Namespace == Xsl && name.LocalName != "function")
        {
            Fail(child, "schema", name.LocalName, $"The XSLT element <xsl:{name.LocalName}> is not supported; only xsl:function is.");
        }
    }

    private Expr? CompileLet(Node let, Parameters? parameters, VariableScope scope, out int frameSize)
    {
        var name = (string?)let.Element.Attribute("name") ?? string.Empty;
        frameSize = 0;
        if (let.Element.Attribute("as") is { } type)
        {
            Fail(let, $"let {name}", type.Value, "Typed variables (let as=\"...\") are not supported.");
            return null;
        }

        var source = Attribute(let, "value", parameters);
        if (source is null)
        {
            Fail(let, $"let {name}", string.Empty, "A let without value (with element content) is not supported.");
            return null;
        }

        var value = CompileExpression(let, $"let {name}", source, ContextFor(let.File), scope);
        frameSize = scope.Size;
        return value;
    }

    private CompiledPattern CompilePattern(Node declaration, Node content, Parameters? parameters)
    {
        var id = (string?)declaration.Element.Attribute("id");
        var rules = new List<CompiledRule>();
        foreach (var child in content.Children)
        {
            var name = child.Element.Name;
            if (name == Sch + "rule")
            {
                if ((string?)child.Element.Attribute("abstract") != "true" && CompileRule(child, id, parameters) is { } rule)
                {
                    rules.Add(rule);
                }
            }
            else if (name.Namespace == Sch && name.LocalName is not ("title" or "p" or "let" or "param"))
            {
                Fail(child, $"pattern {id}", name.LocalName, $"The element <{name.LocalName}> is not supported in a pattern.");
            }
            else if (name.Namespace == Xsl)
            {
                Fail(child, $"pattern {id}", name.LocalName, $"The XSLT element <xsl:{name.LocalName}> is not supported in a pattern.");
            }
        }

        return new CompiledPattern(id, rules);
    }

    private CompiledRule? CompileRule(Node rule, string? patternId, Parameters? parameters)
    {
        var contextSource = Attribute(rule, "context", parameters);
        var where = $"rule {contextSource}";
        var context = ContextFor(rule.File);
        if (rule.Element.Attribute("visit-each") is { } visitEach)
        {
            Fail(rule, where, visitEach.Value, "visit-each is not supported.");
        }

        var matchScope = new VariableScope();
        var contextExpression = CompileExpression(rule, where, contextSource, context, matchScope);
        Expr? match = null;
        if (contextExpression is not null)
        {
            try
            {
                match = RulePattern.ToMatchExpression(_recoverMatchErrors
                    ? RulePattern.RecoverPredicateErrors(contextExpression, contextSource!)
                    : contextExpression);
            }
            catch (XPathStaticException e)
            {
                Fail(rule, where, contextSource!, e.Message, e.Code, e.Position);
            }
        }

        var scope = new VariableScope();
        var lets = new List<(int, Expr)>();
        var assertions = new List<CompiledAssertion>();
        CompileRuleContent(rule, where, parameters, scope, lets, assertions, [rule]);
        return match is null ? null : new CompiledRule(patternId, contextSource!, match, matchScope.Size, lets, scope.Size, assertions);
    }

    private void CompileRuleContent(Node rule, string where, Parameters? parameters, VariableScope scope, List<(int, Expr)> lets, List<CompiledAssertion> assertions, List<Node> chain)
    {
        var context = ContextFor(rule.File);
        foreach (var child in rule.Children)
        {
            var name = child.Element.Name;
            if (name == Sch + "let")
            {
                var letName = (string?)child.Element.Attribute("name") ?? string.Empty;
                var value = CompileLet(child, parameters, scope, out _);

                // The variable is visible after its declaration, like xsl:variable in the template SchXslt generates.
                var slot = scope.Declare(letName);
                if (value is not null)
                {
                    lets.Add((slot, value));
                }
            }
            else if (name == Sch + "assert" || name == Sch + "report")
            {
                if (CompileAssertion(child, name.LocalName == "report", parameters, context, scope) is { } assertion)
                {
                    assertions.Add(assertion);
                }
            }
            else if (name == Sch + "extends")
            {
                var id = (string?)child.Element.Attribute("rule");
                if (id is null || child.Element.Attribute("href") is not null)
                {
                    Fail(child, where, (string?)child.Element.Attribute("href") ?? string.Empty, "Only <extends rule=\"...\"> is supported.");
                }
                else if (!_abstractRules.TryGetValue(id, out var target))
                {
                    Fail(child, where, id, $"The abstract rule \"{id}\" does not exist.", null);
                }
                else if (chain.Contains(target))
                {
                    Fail(child, where, id, "The abstract rules extend each other in a cycle.", null);
                }
                else
                {
                    chain.Add(target);
                    CompileRuleContent(target, where, parameters, scope, lets, assertions, chain);
                    chain.RemoveAt(chain.Count - 1);
                }
            }
            else if (name.Namespace == Sch && name.LocalName is not ("title" or "p"))
            {
                Fail(child, where, name.LocalName, $"The element <{name.LocalName}> is not supported in a rule.");
            }
            else if (name.Namespace == Xsl)
            {
                Fail(child, where, name.LocalName, $"The XSLT element <xsl:{name.LocalName}> is not supported in a rule.");
            }
        }
    }

    private CompiledAssertion? CompileAssertion(Node node, bool isReport, Parameters? parameters, StaticContext context, VariableScope scope)
    {
        // Parameters are substituted in every attribute, as the reference expansion (iso_abstract_expand) does.
        var id = Attribute(node, "id", parameters);
        var where = $"{(isReport ? "report" : "assert")}{(id is null ? string.Empty : " " + id)}";
        var testSource = Attribute(node, "test", parameters);
        var test = CompileExpression(node, where, testSource, context, scope);
        var message = new List<MessagePart>();
        CompileMessage(node, node.Element, where, parameters, context, scope, message);
        return test is null
            ? null
            : new CompiledAssertion(isReport, id, Attribute(node, "flag", parameters), Attribute(node, "role", parameters), test, testSource!, message);
    }

    private void CompileMessage(Node owner, XElement element, string where, Parameters? parameters, StaticContext context, VariableScope scope, List<MessagePart> message)
    {
        foreach (var content in element.Nodes())
        {
            switch (content)
            {
                case XText text:
                    message.Add(new TextPart(text.Value));
                    break;
                case XElement child when child.Name == Sch + "value-of":
                    {
                        var node = new Node(child, owner.File, []);
                        var source = Attribute(node, "select", parameters);
                        if (CompileExpression(node, where + " value-of", source, context, scope) is { } select)
                        {
                            message.Add(new ValueOfPart(select));
                        }

                        break;
                    }

                case XElement child when child.Name == Sch + "name":
                    {
                        var node = new Node(child, owner.File, []);
                        var source = Attribute(node, "path", parameters);
                        message.Add(new NamePart(source is null ? null : CompileExpression(node, where + " name", source, context, scope)));
                        break;
                    }

                case XElement child when child.Name.Namespace == Sch && child.Name.LocalName is "emph" or "dir" or "span":
                    CompileMessage(owner, child, where, parameters, context, scope, message);
                    break;
                case XElement child when child.Name.Namespace == Sch || child.Name.Namespace == Xsl:
                    Fail(new Node(child, owner.File, []), where, child.Name.LocalName, $"The element <{child.Name.LocalName}> is not supported in a message.");
                    break;
                case XElement child:
                    // Foreign markup in a message: its text counts.
                    CompileMessage(owner, child, where, parameters, context, scope, message);
                    break;
            }
        }
    }

    private UserFunction? DeclareFunction(Node node)
    {
        var name = (string?)node.Element.Attribute("name") ?? string.Empty;
        var where = $"function {name}";
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        string? uri = null;
        if (colon > 0)
        {
            var prefix = name[..colon];
            uri = node.Element.GetNamespaceOfPrefix(prefix)?.NamespaceName ?? (_namespaces.TryGetValue(prefix, out var declared) ? declared : null);
        }

        if (uri is null)
        {
            Fail(node, where, name, "The function name needs a declared namespace prefix.", null);
            return null;
        }

        string? Resolve(string prefix) => node.Element.GetNamespaceOfPrefix(prefix)?.NamespaceName ?? new StaticContext(_functions, _namespaces, null).ResolvePrefix(prefix);

        var parameters = new List<SequenceType>();
        foreach (var parameter in node.Children.Where(c => c.Element.Name == Xsl + "param"))
        {
            var type = SequenceType.Parse((string?)parameter.Element.Attribute("as"), Resolve);
            if (type is null)
            {
                Fail(parameter, where, (string?)parameter.Element.Attribute("as") ?? string.Empty, "The parameter type is not supported.");
                return null;
            }

            parameters.Add(type);
        }

        var returnType = SequenceType.Parse((string?)node.Element.Attribute("as"), Resolve);
        if (returnType is null)
        {
            Fail(node, where, (string?)node.Element.Attribute("as") ?? string.Empty, "The return type is not supported.");
            return null;
        }

        var local = name[(colon + 1)..];
        if (_functions.Contains(uri, local, parameters.Count))
        {
            Fail(node, where, name, "The function is declared twice.", null);
            return null;
        }

        var function = new UserFunction(name, parameters, returnType);
        _functions.Add(uri, local, parameters.Count, parameters.Count, function);
        return function;
    }

    private void CompileFunction(Node node, UserFunction function)
    {
        // Expressions in the function see the namespaces in scope on the element, as in the generated stylesheet.
        var namespaces = new Dictionary<string, string>(_namespaces, StringComparer.Ordinal);
        foreach (var attribute in node.Element.AncestorsAndSelf().Reverse().SelectMany(e => e.Attributes()).Where(a => a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.Xmlns))
        {
            namespaces[attribute.Name.LocalName] = attribute.Value;
        }

        var context = new StaticContext(_functions, namespaces, _globalIndexes) { BaseUri = node.File };
        var scope = new VariableScope();
        var where = $"function {function.Name}";
        var body = node.Children.SkipWhile(c => c.Element.Name == Xsl + "param").ToList();
        foreach (var parameter in node.Children.TakeWhile(c => c.Element.Name == Xsl + "param"))
        {
            scope.Declare((string?)parameter.Element.Attribute("name") ?? string.Empty);
        }

        if (body.Any(c => c.Element.Name == Xsl + "param"))
        {
            Fail(node, where, "xsl:param", "xsl:param must come before the other instructions.");
        }

        var errors = _errors.Count;
        var instructions = CompileInstructions(body, where, context, scope);
        function.Body = instructions;
        function.FrameSize = scope.Size;
        if (_errors.Count > errors)
        {
            function.Body = [];
        }
    }

    private List<Instruction> CompileInstructions(IEnumerable<Node> nodes, string where, StaticContext context, VariableScope scope)
    {
        var instructions = new List<Instruction>();
        foreach (var node in nodes)
        {
            var name = node.Element.Name;
            if (name == Xsl + "variable")
            {
                var variable = (string?)node.Element.Attribute("name") ?? string.Empty;
                var type = SequenceType.Parse((string?)node.Element.Attribute("as"), context.ResolvePrefix);
                if (type is null)
                {
                    Fail(node, where, (string?)node.Element.Attribute("as") ?? string.Empty, "The variable type is not supported.");
                    continue;
                }

                var select = (string?)node.Element.Attribute("select");
                var typed = node.Element.Attribute("as") is not null;
                if (select is not null)
                {
                    var expression = CompileExpression(node, $"{where} variable {variable}", select, context, scope);
                    var slot = scope.Declare(variable);
                    if (expression is not null)
                    {
                        instructions.Add(new VariableInstruction(slot, typed ? new TypedExpr(expression, type, $"Variable ${variable}") : expression, Sequence.Empty));
                    }
                }
                else if (!node.Element.HasElements)
                {
                    // Text content builds a temporary tree in XSLT; atomized, that is xs:untypedAtomic.
                    var constant = typed
                        ? type.Convert(Sequence.Of(StringValue.Of(node.Element.Value)), $"Variable ${variable}")
                        : Sequence.Of(StringValue.Untyped(node.Element.Value));
                    instructions.Add(new VariableInstruction(scope.Declare(variable), null, constant));
                }
                else if (typed)
                {
                    var mark = scope.Mark;
                    var body = CompileInstructions(node.Children, where, context, scope);
                    scope.Reset(mark);
                    instructions.Add(new VariableBodyInstruction(scope.Declare(variable), body, type, $"Variable ${variable}"));
                }
                else
                {
                    Fail(node, where, variable, "xsl:variable with element content and without \"as\" (a temporary tree) is not supported.");
                }
            }
            else if (name == Xsl + "sequence")
            {
                if (CompileExpression(node, where, (string?)node.Element.Attribute("select"), context, scope) is { } select)
                {
                    instructions.Add(new SequenceInstruction(select));
                }
            }
            else if (name == Xsl + "choose")
            {
                var whens = new List<(Expr, IReadOnlyList<Instruction>)>();
                List<Instruction>? otherwise = null;
                foreach (var branch in node.Children)
                {
                    var mark = scope.Mark;
                    if (branch.Element.Name == Xsl + "when")
                    {
                        var test = CompileExpression(branch, where, (string?)branch.Element.Attribute("test"), context, scope);
                        var body = CompileInstructions(branch.Children, where, context, scope);
                        if (test is not null)
                        {
                            whens.Add((test, body));
                        }
                    }
                    else if (branch.Element.Name == Xsl + "otherwise")
                    {
                        otherwise = CompileInstructions(branch.Children, where, context, scope);
                    }
                    else
                    {
                        Fail(branch, where, branch.Element.Name.LocalName, $"<{branch.Element.Name.LocalName}> is not allowed in xsl:choose.");
                    }

                    scope.Reset(mark);
                }

                instructions.Add(new ChooseInstruction(whens, otherwise));
            }
            else
            {
                Fail(node, where, name.LocalName, $"The XSLT instruction <{name.LocalName}> is not supported in a function.");
            }
        }

        return instructions;
    }
}
