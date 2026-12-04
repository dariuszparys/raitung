using System.Text.RegularExpressions;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>The focus: context item, position and size.</summary>
internal readonly record struct Focus(Item? Item, int Position, int Size)
{
    public static Focus None => default;

    public static Focus Of(Item item) => new(item, 1, 1);

    public Item RequireItem() => Item ?? throw new XPathException(ErrorCodes.XPDY0002, "There is no context item.");

    public XdmNode RequireNode(string what) =>
        RequireItem() as XdmNode ?? throw new XPathException(ErrorCodes.XPTY0020, $"{what} needs a node as context item.");
}

/// <summary>
/// The local variables of one activation (a rule firing, a function call, a global variable): slots assigned at compile
/// time. A slot can hold a lazy value, evaluated on first use like an XSLT variable, so an error in a variable that no
/// test uses has no effect.
/// </summary>
internal sealed class Frame
{
    private readonly Sequence[] _values;
    private readonly Expr?[] _pending;
    private readonly byte[] _state;
    private readonly Focus _lazyFocus;

    public Frame(int size, Focus lazyFocus)
    {
        _values = size == 0 ? [] : new Sequence[size];
        _pending = size == 0 ? [] : new Expr?[size];
        _state = size == 0 ? [] : new byte[size];
        _lazyFocus = lazyFocus;
    }

    public static Frame Empty { get; } = new(0, Focus.None);

    public void Set(int slot, Sequence value)
    {
        _values[slot] = value;
        _state[slot] = 2;
    }

    public void SetLazy(int slot, Expr expression)
    {
        _pending[slot] = expression;
        _state[slot] = 0;
    }

    public Sequence Get(int slot, string name, DynamicContext context)
    {
        switch (_state[slot])
        {
            case 2:
                return _values[slot];
            case 1:
                throw new XPathException(ErrorCodes.XTDE0640, $"Variable ${name} depends on itself.");
            default:
                {
                    var expression = _pending[slot] ?? throw new XPathException(ErrorCodes.XPST0008, $"Variable ${name} has no value.");
                    _state[slot] = 1;
                    try
                    {
                        var value = expression.Evaluate(_lazyFocus, this, context);
                        Set(slot, value);
                        return value;
                    }
                    catch
                    {
                        _state[slot] = 0;
                        throw;
                    }
                }
        }
    }
}

/// <summary>Resolves <c>document()</c> URIs; see <see cref="SchematronResources"/>.</summary>
internal interface IDocumentSource
{
    XdmDocument Load(string? baseUri, string uri);
}

/// <summary>
/// The state of one evaluation run: the instance document, the global variables' values, notices, the call depth and a
/// regex cache. Never shared between threads; a compiled schema keeps no state of its own.
/// </summary>
internal sealed class DynamicContext
{
    private readonly Dictionary<(string Pattern, string Flags), Regex> _regexes = [];
    private Sequence[]? _globals;
    private byte[]? _globalState;

    public DynamicContext(XdmDocument document, GlobalVariables? globals, IDocumentSource? documents, bool saxonCompatible)
    {
        Document = document;
        Globals = globals;
        Documents = documents;
        SaxonCompatible = saxonCompatible;
    }

    public XdmDocument Document { get; }

    public GlobalVariables? Globals { get; }

    public IDocumentSource? Documents { get; }

    /// <summary>Reproduce Saxon where it departs from the XPath specification (default).</summary>
    public bool SaxonCompatible { get; }

    public int CallDepth { get; set; }

    /// <summary>Departures from the specification that changed a result since the last call to <see cref="TakeNotices"/>.</summary>
    private List<string>? _notices;

    public void NoteSaxonDeparture(string message)
    {
        _notices ??= [];
        if (!_notices.Contains(message))
        {
            _notices.Add(message);
        }
    }

    public List<string>? TakeNotices()
    {
        var notices = _notices;
        _notices = null;
        return notices;
    }

    public Regex GetRegex(string pattern, string flags)
    {
        if (!_regexes.TryGetValue((pattern, flags), out var regex))
        {
            regex = RegexTranslator.Compile(pattern, flags);
            _regexes[(pattern, flags)] = regex;
        }

        return regex;
    }

    public Sequence GetGlobal(int index)
    {
        var globals = Globals ?? throw new InvalidOperationException("No global variables.");
        _globals ??= new Sequence[globals.Count];
        _globalState ??= new byte[globals.Count];
        switch (_globalState[index])
        {
            case 2:
                return _globals[index];
            case 1:
                throw new XPathException(ErrorCodes.XTDE0640, $"Global variable ${globals.Names[index]} depends on itself.");
            default:
                _globalState[index] = 1;
                try
                {
                    var (expression, frameSize) = globals.Definitions[index];
                    var focus = Focus.Of(Document.Root);
                    var value = expression.Evaluate(focus, new Frame(frameSize, focus), this);
                    _globals[index] = value;
                    _globalState[index] = 2;
                    return value;
                }
                catch
                {
                    _globalState[index] = 0;
                    throw;
                }
        }
    }
}

/// <summary>The compiled global variables of a schema: <c>let</c> under <c>schema</c>, <c>phase</c> and <c>pattern</c>.</summary>
internal sealed class GlobalVariables
{
    public GlobalVariables(IReadOnlyList<string> names, IReadOnlyList<(Expr Expression, int FrameSize)> definitions)
    {
        Names = names;
        Definitions = definitions;
    }

    public IReadOnlyList<string> Names { get; }

    public IReadOnlyList<(Expr Expression, int FrameSize)> Definitions { get; }

    public int Count => Names.Count;
}
