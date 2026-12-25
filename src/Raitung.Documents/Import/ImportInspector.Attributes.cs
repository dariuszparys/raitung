using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    // CII and UBL name an element after its base type, and each base type has its own attributes. A few derived types
    // allow fewer of them.
    private static bool IsQualifier(XAttribute attribute)
    {
        var value = attribute.Parent!.Name.LocalName;
        bool Is(string kind) => value.EndsWith(kind, StringComparison.Ordinal);
        var identifier = Is("ID") || Is("URI");
        var date = Is("DateTimeString") || Is("DateString");
        var number = Is("Percent") || Is("Numeric") || Is("Rate") || Is("Indicator") || Is("IndicatorString");
        var measured = Is("Quantity") || Is("Measure");
        return attribute.Name.Namespace == XNamespace.None && attribute.Name.LocalName switch
        {
            "currencyID" or "currencyCodeListVersionID" => Is("Amount"),
            "listID" or "listAgencyID" or "listAgencyName" or "listName" or "listVersionID" or "listURI" or "listSchemeURI" or "name" => Is("Code"),
            "schemeID" or "schemeName" or "schemeAgencyID" or "schemeAgencyName" or "schemeVersionID" or "schemeDataURI" or "schemeURI" => identifier,
            "unitCode" or "unitCodeListID" or "unitCodeListAgencyID" or "unitCodeListAgencyName" or "unitCodeListVersionID" => measured,
            "mimeCode" or "filename" or "characterSetCode" or "encodingCode" or "uri" => Is("BinaryObject"),
            "format" => Is("BinaryObject") || date || number,
            "languageID" or "languageLocaleID" => !(Is("Amount") || Is("BinaryObject") || identifier || date || number || measured),
            _ => false,
        };
    }

    private static bool HasValue(XElement element) => element.HasElements || !string.IsNullOrWhiteSpace(element.Value);

    // For a value that needs no finding of its own.
    private void CoverAttributes(XElement element)
    {
        foreach (var attribute in element.Attributes().Where(IsQualifier))
        {
            _assessed[attribute] = default;
        }
    }
}
