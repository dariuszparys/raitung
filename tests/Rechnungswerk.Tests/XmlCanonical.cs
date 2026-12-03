using System.Text;
using System.Xml.Linq;

namespace Rechnungswerk.Tests;

/// <summary>
/// A line per element (path, sorted attributes without namespace declarations, trimmed text), so two documents can be
/// compared independent of prefixes, indentation and comments, with a readable diff on failure.
/// </summary>
internal static class XmlCanonical
{
    public static IReadOnlyList<string> Lines(byte[] xml)
    {
        using var stream = new MemoryStream(xml);
        var document = XDocument.Load(stream);
        var lines = new List<string>();
        Walk(document.Root!, string.Empty, lines);
        return lines;
    }

    private static void Walk(XElement element, string parentPath, List<string> lines)
    {
        var path = $"{parentPath}/{element.Name.LocalName}";
        var attributes = element.Attributes()
            .Where(attribute => !attribute.IsNamespaceDeclaration)
            .OrderBy(attribute => attribute.Name.ToString(), StringComparer.Ordinal)
            .Select(attribute => $"@{attribute.Name.LocalName}={attribute.Value}");
        var line = new StringBuilder(path);
        foreach (var attribute in attributes)
        {
            line.Append(' ').Append(attribute);
        }

        if (!element.HasElements)
        {
            line.Append(" = ").Append(element.Value.Trim());
        }

        lines.Add(line.ToString());
        foreach (var child in element.Elements())
        {
            Walk(child, path, lines);
        }
    }
}
