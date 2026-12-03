using System.Xml;
using Rechnungswerk.Cii;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>Reads the specification identifier (BT-24) of a CII invoice without reading the whole invoice.</summary>
internal static class InvoiceXml
{
    /// <exception cref="ArgumentException">The XML is not well-formed, not a CII invoice, or has no BT-24.</exception>
    public static string SpecificationIdentifier(byte[] xml)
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

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "GuidelineSpecifiedDocumentContextParameter"
                    && reader.NamespaceURI == CiiNamespaces.Ram)
                {
                    using var parameter = reader.ReadSubtree();
                    while (parameter.Read())
                    {
                        if (parameter.NodeType == XmlNodeType.Element && parameter.LocalName == "ID" && parameter.NamespaceURI == CiiNamespaces.Ram)
                        {
                            return parameter.ReadElementContentAsString().Trim();
                        }
                    }
                }
            }
        }
        catch (XmlException exception)
        {
            throw new ArgumentException($"The invoice XML is not well-formed: {exception.Message}", nameof(xml), exception);
        }

        throw new ArgumentException("The invoice XML has no specification identifier (BT-24, GuidelineSpecifiedDocumentContextParameter/ID).", nameof(xml));
    }
}
