using System.Globalization;
using System.Security;
using System.Text;

namespace PdfSpike;

/// <summary>
/// Builds the XMP packet of a Factur-X / ZUGFeRD hybrid invoice: the PDF/A-3b identification,
/// the document properties and the Factur-X extension schema with its four values.
/// </summary>
internal static class Xmp
{
    private const string FacturXNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";

    public static string Build(
        string title,
        string? producer,
        string? creatorTool,
        DateTimeOffset timestamp,
        string documentFileName,
        string conformanceLevel)
    {
        var date = timestamp.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var xmp = new StringBuilder();

        xmp.Append("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n");
        xmp.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n");
        xmp.Append(" <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n");

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">\n");
        xmp.Append("   <pdfaid:part>3</pdfaid:part>\n");
        xmp.Append("   <pdfaid:conformance>B</pdfaid:conformance>\n");
        xmp.Append("  </rdf:Description>\n");

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">\n");
        xmp.Append("   <dc:format>application/pdf</dc:format>\n");
        xmp.Append("   <dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(title)).Append("</rdf:li></rdf:Alt></dc:title>\n");
        xmp.Append("  </rdf:Description>\n");

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">\n");
        if (!string.IsNullOrWhiteSpace(creatorTool))
        {
            xmp.Append("   <xmp:CreatorTool>").Append(Escape(creatorTool)).Append("</xmp:CreatorTool>\n");
        }

        xmp.Append("   <xmp:CreateDate>").Append(date).Append("</xmp:CreateDate>\n");
        xmp.Append("   <xmp:ModifyDate>").Append(date).Append("</xmp:ModifyDate>\n");
        xmp.Append("   <xmp:MetadataDate>").Append(date).Append("</xmp:MetadataDate>\n");
        xmp.Append("  </rdf:Description>\n");

        if (!string.IsNullOrWhiteSpace(producer))
        {
            xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\">\n");
            xmp.Append("   <pdf:Producer>").Append(Escape(producer)).Append("</pdf:Producer>\n");
            xmp.Append("  </rdf:Description>\n");
        }

        xmp.Append("  <rdf:Description rdf:about=\"\"\n");
        xmp.Append("    xmlns:pdfaExtension=\"http://www.aiim.org/pdfa/ns/extension/\"\n");
        xmp.Append("    xmlns:pdfaSchema=\"http://www.aiim.org/pdfa/ns/schema#\"\n");
        xmp.Append("    xmlns:pdfaProperty=\"http://www.aiim.org/pdfa/ns/property#\">\n");
        xmp.Append("   <pdfaExtension:schemas>\n");
        xmp.Append("    <rdf:Bag>\n");
        xmp.Append("     <rdf:li rdf:parseType=\"Resource\">\n");
        xmp.Append("      <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>\n");
        xmp.Append("      <pdfaSchema:namespaceURI>").Append(FacturXNamespace).Append("</pdfaSchema:namespaceURI>\n");
        xmp.Append("      <pdfaSchema:prefix>fx</pdfaSchema:prefix>\n");
        xmp.Append("      <pdfaSchema:property>\n");
        xmp.Append("       <rdf:Seq>\n");
        AppendProperty(xmp, "DocumentFileName", "The name of the embedded XML document");
        AppendProperty(xmp, "DocumentType", "The type of the hybrid document in capital letters, e.g. INVOICE or ORDER");
        AppendProperty(xmp, "Version", "The actual version of the standard applying to the embedded XML document");
        AppendProperty(xmp, "ConformanceLevel", "The conformance level of the embedded XML document");
        xmp.Append("       </rdf:Seq>\n");
        xmp.Append("      </pdfaSchema:property>\n");
        xmp.Append("     </rdf:li>\n");
        xmp.Append("    </rdf:Bag>\n");
        xmp.Append("   </pdfaExtension:schemas>\n");
        xmp.Append("  </rdf:Description>\n");

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:fx=\"").Append(FacturXNamespace).Append("\">\n");
        xmp.Append("   <fx:DocumentType>INVOICE</fx:DocumentType>\n");
        xmp.Append("   <fx:DocumentFileName>").Append(Escape(documentFileName)).Append("</fx:DocumentFileName>\n");
        xmp.Append("   <fx:Version>1.0</fx:Version>\n");
        xmp.Append("   <fx:ConformanceLevel>").Append(Escape(conformanceLevel)).Append("</fx:ConformanceLevel>\n");
        xmp.Append("  </rdf:Description>\n");

        xmp.Append(" </rdf:RDF>\n");
        xmp.Append("</x:xmpmeta>\n");
        xmp.Append("<?xpacket end=\"w\"?>");
        return xmp.ToString();
    }

    private static void AppendProperty(StringBuilder xmp, string name, string description)
    {
        xmp.Append("        <rdf:li rdf:parseType=\"Resource\">\n");
        xmp.Append("         <pdfaProperty:name>").Append(name).Append("</pdfaProperty:name>\n");
        xmp.Append("         <pdfaProperty:valueType>Text</pdfaProperty:valueType>\n");
        xmp.Append("         <pdfaProperty:category>external</pdfaProperty:category>\n");
        xmp.Append("         <pdfaProperty:description>").Append(description).Append("</pdfaProperty:description>\n");
        xmp.Append("        </rdf:li>\n");
    }

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
