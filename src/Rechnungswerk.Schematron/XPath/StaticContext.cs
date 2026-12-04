namespace Rechnungswerk.Schematron.XPath;

/// <summary>A function the parser can bind a call to: a built-in or an <c>xsl:function</c>.</summary>
internal interface IFunction
{
    /// <summary>The name for messages, such as <c>fn:sum</c> or <c>u:slack</c>.</summary>
    string Name { get; }

    Sequence Invoke(FunctionCallExpr call, Focus focus, DynamicContext context, Sequence[] arguments);
}

/// <summary>The functions callable from expressions, by expanded name and arity.</summary>
internal sealed class FunctionLibrary
{
    private readonly Dictionary<(string NamespaceUri, string LocalName), List<(int Min, int Max, IFunction Function)>> _functions = [];

    public FunctionLibrary()
    {
    }

    public FunctionLibrary(FunctionLibrary inherited)
    {
        foreach (var (key, overloads) in inherited._functions)
        {
            _functions[key] = [.. overloads];
        }
    }

    public void Add(string namespaceUri, string localName, int minArity, int maxArity, IFunction function)
    {
        if (!_functions.TryGetValue((namespaceUri, localName), out var overloads))
        {
            overloads = [];
            _functions[(namespaceUri, localName)] = overloads;
        }

        overloads.Add((minArity, maxArity, function));
    }

    public bool Contains(string namespaceUri, string localName, int arity) => Find(namespaceUri, localName, arity) is not null;

    public IFunction? Find(string namespaceUri, string localName, int arity)
    {
        if (_functions.TryGetValue((namespaceUri, localName), out var overloads))
        {
            foreach (var (min, max, function) in overloads)
            {
                if (arity >= min && arity <= max)
                {
                    return function;
                }
            }
        }

        return null;
    }
}

/// <summary>What the parser needs to compile an expression: prefixes, functions and global variables.</summary>
internal sealed class StaticContext
{
    public const string FunctionNamespace = "http://www.w3.org/2005/xpath-functions";
    public const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";
    public const string XsltNamespace = "http://www.w3.org/1999/XSL/Transform";

    public StaticContext(FunctionLibrary functions, IReadOnlyDictionary<string, string> namespaces, IReadOnlyDictionary<string, int>? globals)
    {
        Functions = functions;
        Namespaces = namespaces;
        Globals = globals;
    }

    public FunctionLibrary Functions { get; }

    /// <summary>The URI that relative <c>document()</c> URIs resolve against: the rule file the expression comes from.</summary>
    public string? BaseUri { get; init; }

    /// <summary>Prefix to namespace URI. <c>xs</c> and <c>fn</c> are always bound unless redeclared.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; }

    /// <summary>Global variable name (as written, with prefix) to its index in <see cref="GlobalVariables"/>.</summary>
    public IReadOnlyDictionary<string, int>? Globals { get; }

    public string? ResolvePrefix(string prefix) => Namespaces.TryGetValue(prefix, out var uri)
        ? uri
        : prefix switch
        {
            "xs" => SchemaNamespace,
            "fn" => FunctionNamespace,
            _ => null,
        };
}

/// <summary>
/// The local variables visible while compiling and the slots they occupy in a <see cref="Frame"/>. Slots are never
/// reused, so a lazily evaluated variable cannot be overwritten by a loop variable of the same frame.
/// </summary>
internal sealed class VariableScope
{
    private readonly List<(string Name, int Slot)> _visible = [];

    public int Size { get; private set; }

    public int Mark => _visible.Count;

    public int Declare(string name)
    {
        var slot = Size++;
        _visible.Add((name, slot));
        return slot;
    }

    public void Reset(int mark) => _visible.RemoveRange(mark, _visible.Count - mark);

    public bool TryResolve(string name, out int slot)
    {
        for (var i = _visible.Count - 1; i >= 0; i--)
        {
            if (_visible[i].Name == name)
            {
                slot = _visible[i].Slot;
                return true;
            }
        }

        slot = -1;
        return false;
    }
}
