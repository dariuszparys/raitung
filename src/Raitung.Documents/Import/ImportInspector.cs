using System.Globalization;
using System.Xml;
using System.Xml.Linq;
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

    private readonly record struct Assessment(InvoiceField? Field, ImportEffect? Effect = null, bool Group = false);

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

    private void Visit(XElement element, string path, InvoiceField? parent)
    {
        if (!_assessed.TryGetValue(element, out var assessment))
        {
            var known = syntax == InvoiceXmlSyntax.Cii
                ? element.Name.NamespaceName is CiiNamespaces.Rsm or CiiNamespaces.Ram or CiiNamespaces.Udt or CiiNamespaces.Qdt
                : element.Name.NamespaceName is UblNamespaces.Invoice or UblNamespaces.CreditNote or UblNamespaces.Cac or UblNamespaces.Cbc;
            Add(element, path, known ? ImportEffect.Unassessed : ImportEffect.UnsupportedExtension, parent);
            return;
        }

        var field = assessment.Field ?? parent;
        if (assessment.Effect is { } effect)
        {
            Add(element, path, effect, field);
            if (effect == ImportEffect.Unassessed && assessment.Group)
            {
                VisitChildren(element, path, field, assessedOnly: true);
                return;
            }

            // A collapsed scalar can still supply an independently bound attribute, such as BT-82.
            if (effect is ImportEffect.Unassessed or ImportEffect.Omitted || element.HasElements
                || (effect == ImportEffect.Collapsed && !element.Attributes().Any(_assessed.ContainsKey)))
            {
                return;
            }
        }

        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || attribute.Name == XNamespace.Xml + "space")
            {
                continue;
            }

            if (!_assessed.TryGetValue(attribute, out var result))
            {
                Add(attribute, path + "/@" + attribute.Name.LocalName, ImportEffect.Unassessed, field);
            }
            else if (result.Effect is { } attributeEffect)
            {
                Add(attribute, path + "/@" + attribute.Name.LocalName, attributeEffect, result.Field);
            }
        }

        if (assessment.Group && element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
        {
            Add(element, path, ImportEffect.Unassessed, field);
        }

        if (element.HasElements)
        {
            VisitChildren(element, path, field, assessedOnly: false);
        }
    }

    private void VisitChildren(XElement element, string path, InvoiceField? field, bool assessedOnly)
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
            if (!assessedOnly || _assessed.ContainsKey(child))
            {
                Visit(child, FormattableString.Invariant($"{path}/{name}[{index}]"), field);
            }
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

    // The group stays one unassessed finding, followed by those of its children that have an assessment.
    private void UnassessedGroup(XElement element) => _assessed[element] = new(null, ImportEffect.Unassessed, Group: true);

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

    private XElement? Value(XElement? parent, XName name, object? value, string path, string? term, bool first = false) =>
        Values(parent?.Elements(name) ?? [], value, new(path, term), first);

    private XElement? Values(IEnumerable<XElement> elements, object? value, InvoiceField field, bool first = false)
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
            Attribute(source, "currencyID", field.Term == "BT-111" ? invoice.VatAccountingCurrencyCode : invoice.CurrencyCode, field);
        }

        return source;
    }

    private bool Same(string? text, object? value) => value switch
    {
        decimal number => text is not null && ExactDecimal(text, number),
        bool flag => flag ? text?.Trim() is "true" or "1" : text?.Trim() is "false" or "0",
        DateOnly date => text?.Trim() == date.ToString(syntax == InvoiceXmlSyntax.Cii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
        string token => text == token,
        _ => string.IsNullOrWhiteSpace(text),
    };

    // Decimal.TryParse alone can round an input with more significant digits than the model can store.
    private static bool ExactDecimal(string text, decimal value) => TryExactDecimal(text, out var parsed) && value == parsed;

    private static bool TryExactDecimal(string text, out decimal parsed)
    {
        var input = text.AsSpan().Trim();
        var point = input.IndexOf('.');
        return decimal.TryParse(input, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed)
            && (point < 0 || input[(point + 1)..].TrimEnd('0').Length <= parsed.Scale);
    }

    private void Attribute(XElement? element, string name, string? value, InvoiceField field)
    {
        if (element?.Attribute(name) is { } attribute)
        {
            _assessed[attribute] = new(field, attribute.Value == value ? null : value is null ? ImportEffect.Omitted : ImportEffect.Changed);
        }
    }

    private void IdentifierValue(XElement? parent, XName name, Identifier? id, string path, string term)
    {
        var source = Value(parent, name, id?.Value, path + ".Value", term);
        Attribute(source, "schemeID", id?.SchemeId, new(path + ".SchemeId", term));
    }

    private static string At(string path, int index) => FormattableString.Invariant($"{path}[{index}]");
}
