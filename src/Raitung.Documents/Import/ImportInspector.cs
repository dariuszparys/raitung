using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Raitung.Cii;
using Raitung.Ubl;

namespace Raitung.Documents;

// Bind only paths whose reader semantics are known. Any element or attribute left over becomes
// explicit evidence of incomplete coverage. Rewriting would confound reader and writer behaviour.
internal sealed partial class ImportInspector(Invoice invoice, InvoiceXmlSyntax syntax)
{
    private const int MaximumNodes = 200_000;
    private const int MaximumFindings = 4096;
    private readonly Dictionary<XObject, Assessment> _assessed = [];
    private readonly List<ImportFinding> _findings = [];

    private readonly record struct Assessment(InvoiceField? Field, ImportEffect? Effect = null, bool Group = false, bool Unmapped = false);

    internal static InvoiceImportReport Inspect(InvoiceDocument document, Invoice invoice)
    {
        if (LoadSource(document) is not { } root)
        {
            return new(invoice, [new(ImportEffect.Unassessed, "/", 1, 1, null)]);
        }

        var check = new ImportInspector(invoice, document.Syntax);
        check.Group(root);
        if (document.Syntax == InvoiceXmlSyntax.Cii)
        {
            check.Cii(root);
        }
        else
        {
            check.Ubl(root);
        }

        check.Visit(root, "/" + root.Name.LocalName + "[1]", null);
        return new(invoice, check._findings.ToValueList());
    }

    private static XElement? LoadSource(InvoiceDocument document)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        // The document already bounds bytes and depth. Bound tree and diagnostic amplification too.
        using (var input = XmlInput.FromMemory(document.Xml))
        using (var scan = XmlReader.Create(input, settings))
        {
            var count = 0;
            while (scan.Read())
            {
                count += 1 + scan.AttributeCount;
                if (count > MaximumNodes || scan.LocalName.Length > 256)
                {
                    return null;
                }
            }
        }

        using var stream = XmlInput.FromMemory(document.Xml);
        using var reader = XmlReader.Create(stream, settings);
        return XElement.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
    }

    // Any other namespace is an extension.
    private bool IsKnown(XElement element) => syntax == InvoiceXmlSyntax.Cii
        ? element.Name.NamespaceName is CiiNamespaces.Rsm or CiiNamespaces.Ram or CiiNamespaces.Udt or CiiNamespaces.Qdt
        : element.Name.NamespaceName is UblNamespaces.Invoice or UblNamespaces.CreditNote or UblNamespaces.Cac or UblNamespaces.Cbc;

    private void Visit(XElement element, string path, InvoiceField? parent)
    {
        if (!_assessed.TryGetValue(element, out var assessment))
        {
            Add(element, path, IsKnown(element) ? ImportEffect.Unassessed : ImportEffect.UnsupportedExtension, parent);
            return;
        }

        var field = assessment.Unmapped ? null : assessment.Field ?? parent;
        if (assessment.Effect is { } effect)
        {
            Add(element, path, effect, field);
            // A group with an effect of its own is still followed by the findings inside it.
            // A scalar can have an attribute with an effect of its own, such as BT-82, the scheme of a lost ID or an unknown one.
            if (!assessment.Group && (effect == ImportEffect.Unassessed || element.HasElements))
            {
                return;
            }
        }

        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || attribute.Name == XNamespace.Xml + "space" || IsSchemaLocationHint(attribute))
            {
                continue;
            }

            if (!_assessed.TryGetValue(attribute, out var result))
            {
                // The finding for a lost value covers the qualifiers that have no meaning without it.
                if (!assessment.Group && assessment.Effect is (ImportEffect.Omitted or ImportEffect.Collapsed) && IsQualifier(attribute))
                {
                    continue;
                }

                Add(attribute, path + "/@" + attribute.Name.LocalName, ImportEffect.Unassessed, field);
            }
            else if (result.Effect is { } attributeEffect)
            {
                Add(attribute, path + "/@" + attribute.Name.LocalName, attributeEffect, result.Field ?? field);
            }
        }

        if (assessment.Group && element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
        {
            Add(element, path, ImportEffect.Unassessed, field);
        }

        if (element.HasElements)
        {
            VisitChildren(element, path, field);
        }
    }

    // XML Schema Part 1 defines both attributes as hints where a processor may find a schema. They hold no invoice
    // information, and nothing here or in the readers follows them. Others of the namespace (xsi:type, xsi:nil) can.
    private static bool IsSchemaLocationHint(XAttribute attribute) =>
        attribute.Name.NamespaceName == XmlSchema.InstanceNamespace
        && attribute.Name.LocalName is ("schemaLocation" or "noNamespaceSchemaLocation");

    private void VisitChildren(XElement element, string path, InvoiceField? field)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (var child in element.Elements())
        {
            if (_findings.Count > MaximumFindings)
            {
                return;
            }

            var name = child.Name.LocalName;
            var index = counts[name] = counts.GetValueOrDefault(name) + 1;
            Visit(child, FormattableString.Invariant($"{path}/{name}[{index}]"), field);
        }
    }

    private void Add(IXmlLineInfo source, string path, ImportEffect effect, InvoiceField? field)
    {
        if (_findings.Count == MaximumFindings)
        {
            _findings.Add(new(ImportEffect.Unassessed, "/", 1, 1, null));
        }
        else if (_findings.Count < MaximumFindings)
        {
            _findings.Add(new(effect, path, source.LineNumber, source.LinePosition, field));
        }
    }

    private void Group(XElement element, InvoiceField? field = null) => _assessed[element] = new(field, Group: true);

    private XElement? One(XElement? parent, XName name, InvoiceField? field = null)
    {
        var element = Select(parent?.Elements(name) ?? [], field, first: false);
        if (element is not null)
        {
            Group(element, field);
        }

        return element;
    }

    private XElement? Select(IEnumerable<XElement> elements, InvoiceField? field, bool first)
    {
        XElement? selected = null;
        foreach (var element in elements)
        {
            if (first && syntax != InvoiceXmlSyntax.Cii && !element.HasElements && string.IsNullOrWhiteSpace(element.Value))
            {
                _assessed[element] = new(field);
                continue;
            }

            if (selected is not null)
            {
                _assessed[first ? element : selected] = new(field, field is null ? ImportEffect.Unassessed : ImportEffect.Collapsed);
                if (first)
                {
                    continue;
                }
            }

            selected = element;
        }

        return selected;
    }

    private void Omitted(XElement? parent, XName name, InvoiceField? field = null)
    {
        foreach (var element in parent?.Elements(name) ?? [])
        {
            _assessed[element] = new(field, ImportEffect.Omitted);
        }
    }

    private XElement? Value(XElement? parent, XName name, object? value, string path, string? term, bool first = false, string? currency = null) =>
        Values(parent?.Elements(name) ?? [], value, new(path, term), first, currency);

    private XElement? Values(IEnumerable<XElement> elements, object? value, InvoiceField field, bool first = false, string? currency = null)
    {
        var source = Select(elements, field, first);
        if (source is null)
        {
            return null;
        }

        _assessed[source] = new(field, Same(source.Value, value) ? null : value is null ? ImportEffect.Omitted : ImportEffect.Changed);

        if (value is DateOnly && syntax == InvoiceXmlSyntax.Cii)
        {
            Attribute(source, "format", "102", field);
        }

        if (value is decimal && source.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal))
        {
            Attribute(source, "currencyID", currency ?? (field.Term == "BT-111" ? invoice.VatAccountingCurrencyCode : invoice.CurrencyCode), field);
        }

        return source;
    }

    private bool Same(string? text, object? value) => value switch
    {
        decimal number => text is not null && ExactDecimal.TryParse(text, out var parsed) && parsed == number,
        bool flag => flag ? text?.Trim() is "true" or "1" : text?.Trim() is "false" or "0",
        DateOnly date => text?.Trim() == date.ToString(syntax == InvoiceXmlSyntax.Cii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
        // The CII reader trims a blank code or identifier to an empty string.
        string token => text == token || (text is not null && token.Length == 0 && string.IsNullOrWhiteSpace(text)),
        _ => string.IsNullOrWhiteSpace(text),
    };

    private void Attribute(XElement? element, string name, string? value, InvoiceField? field)
    {
        if (element?.Attribute(name) is { } attribute)
        {
            _assessed[attribute] = new(field, attribute.Value == value || (value is null && string.IsNullOrWhiteSpace(attribute.Value)) ? null : value is null ? ImportEffect.Omitted : ImportEffect.Changed);
        }
    }

    private void IdentifierValue(XElement? parent, XName name, Identifier? id, string path, string term)
    {
        var source = Value(parent, name, id?.Value, path + ".Value", term);
        Attribute(source, "schemeID", id?.SchemeId, new(path + ".SchemeId", term));
    }

    private static string At(string path, int index) => FormattableString.Invariant($"{path}[{index}]");
}
