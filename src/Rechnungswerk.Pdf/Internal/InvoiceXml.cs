using System.Xml;
using System.Xml.Linq;
using Rechnungswerk.Cii;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>Reads the specification identifier (BT-24) of a CII invoice and checks well-formedness through the end of the document.</summary>
internal static class InvoiceXml
{
    /// <exception cref="ArgumentException">The XML is not well-formed, or not a CII invoice.</exception>
    public static string? SpecificationIdentifier(byte[] xml)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            reader.MoveToContent();
            if (reader.LocalName != CiiNamespaces.RootElement || reader.NamespaceURI != CiiNamespaces.Rsm)
            {
                throw new ArgumentException(
                    $"The invoice XML is not a CII invoice: its root element is '{reader.Name}' in namespace '{reader.NamespaceURI}'.",
                    nameof(xml));
            }

            string? identifier = null;
            while (reader.Read())
            {
                if (identifier is null && reader.Depth == 1 && reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "ExchangedDocumentContext" && reader.NamespaceURI == CiiNamespaces.Rsm)
                {
                    using var context = reader.ReadSubtree();
                    var header = XElement.Load(context);
                    XNamespace ram = CiiNamespaces.Ram;
                    identifier = header.Element(ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(ram + "ID")?.Value.Trim();
                }
            }

            return identifier;
        }
        catch (XmlException exception)
        {
            throw new ArgumentException($"The invoice XML is not well-formed: {exception.Message}", nameof(xml), exception);
        }
    }
}
