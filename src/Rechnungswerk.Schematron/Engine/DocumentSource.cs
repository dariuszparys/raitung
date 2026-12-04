using System.Collections.Concurrent;
using System.Xml;
using Rechnungswerk.Schematron.XPath;

namespace Rechnungswerk.Schematron.Engine;

/// <summary>
/// Serves <c>document()</c> from the schema's <see cref="SchematronResources"/> only. Each document is parsed once
/// and shared by all validations (documents are immutable).
/// </summary>
internal sealed class DocumentSource(SchematronResources resources) : IDocumentSource
{
    private readonly ConcurrentDictionary<string, Lazy<XdmDocument>> _cache = new(StringComparer.Ordinal);

    public XdmDocument Load(string? baseUri, string uri)
    {
        var path = SchematronResources.Normalize(baseUri, uri)
            ?? throw new XPathException(ErrorCodes.FODC0002, $"The document \"{uri}\" is not available: only files supplied with the rules can be read.");
        return _cache.GetOrAdd(path, key => new Lazy<XdmDocument>(() => Read(key, uri))).Value;
    }

    private XdmDocument Read(string path, string uri)
    {
        using var stream = resources.Open(path)
            ?? throw new XPathException(ErrorCodes.FODC0002, $"The document \"{uri}\" ({path}) is not available: it is not among the files supplied with the rules.");
        try
        {
            return XdmDocument.Load(stream, path);
        }
        catch (XmlException e)
        {
            throw new XPathException(ErrorCodes.FODC0002, $"The document \"{uri}\" ({path}) is not well-formed XML: {e.Message}");
        }
    }
}
