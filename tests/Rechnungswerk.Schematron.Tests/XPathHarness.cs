using System.Xml.Linq;
using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron.Tests;

/// <summary>Evaluates single expressions against a context document, in the format of the Saxon oracle files.</summary>
internal static class XPathHarness
{
    public static string TestDataPath(params string[] parts) => Path.Combine([AppContext.BaseDirectory, .. parts]);

    /// <summary>The namespace declarations on the root element of an XML file.</summary>
    public static Dictionary<string, string> RootNamespaces(string file) =>
        XDocument.Load(file).Root!.Attributes()
            .Where(a => a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.Xmlns)
            .ToDictionary(a => a.Name.LocalName, a => a.Value, StringComparer.Ordinal);

    /// <summary>
    /// Evaluates <paramref name="expression"/> with the root element of <paramref name="document"/> as context item.
    /// With a schema, its functions, global variables and prefixes are available.
    /// </summary>
    public static string Evaluate(string expression, XdmDocument document, IReadOnlyDictionary<string, string> namespaces, SchematronSchema? schema = null, bool saxonCompatible = true)
    {
        var compiled = schema?.Compiled;
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        if (compiled is not null)
        {
            foreach (var (prefix, uri) in compiled.Static.Namespaces)
            {
                merged[prefix] = uri;
            }
        }

        foreach (var (prefix, uri) in namespaces)
        {
            merged[prefix] = uri;
        }

        var context = new StaticContext(compiled?.Static.Functions ?? Functions.Standard, merged, compiled?.Static.Globals) { BaseUri = compiled?.Static.BaseUri };
        var scope = new VariableScope();
        try
        {
            var parsed = Parser.Parse(expression, context, scope);
            var dynamic = new DynamicContext(document, compiled?.Globals, compiled?.Documents, saxonCompatible);
            var focus = Focus.Of(document.Root.FirstElementChild!);
            return Describe(parsed.Evaluate(focus, new Frame(scope.Size, focus), dynamic));
        }
        catch (XPathException e)
        {
            return "ERROR " + e.Code;
        }
        catch (XPathStaticException e)
        {
            return $"STATIC {e.Code} {e.Message}";
        }
    }

    public static string Describe(Sequence sequence)
    {
        if (sequence.IsEmpty)
        {
            return "()";
        }

        var parts = new List<string>();
        foreach (var item in sequence)
        {
            parts.Add(item switch
            {
                XdmNode { Kind: XdmNodeKind.Element } e => $"element({e.LocalName})={e.StringValue}",
                XdmNode { Kind: XdmNodeKind.Attribute } a => $"attribute({a.LocalName})={a.StringValue}",
                XdmNode { Kind: XdmNodeKind.Text } t => $"text()={t.StringValue}",
                XdmNode { Kind: XdmNodeKind.Document } => "document()",
                AtomicValue a => $"{AtomicValue.TypeName(a.Type)[3..]}:{a.Lexical}",
                _ => item.ToString() ?? string.Empty,
            });
        }

        return string.Join(" | ", parts);
    }
}
