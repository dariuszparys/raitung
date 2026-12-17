using System.Text;
using System.Xml;
using Raitung.Cii;
using Raitung.Ubl;

namespace Raitung.Documents;

/// <summary>Identifies and opens incoming invoice documents without a filename, model or validation rules.</summary>
public static partial class InvoiceReader
{
    // XmlReader retains state per open element. The byte limit alone permits millions of nested tags.
    private const int MaximumXmlDepth = 256;
    private static ReadOnlySpan<byte> PdfSignature => "%PDF-"u8;

    /// <summary>Identifies a PDF signature or the syntax and specification identifier of a standalone invoice.</summary>
    /// <param name="input">The document bytes.</param>
    /// <returns>Format information only. A PDF signature says nothing about its attachments or readability.</returns>
    /// <exception cref="InvoiceDocumentException">Unsupported input, unreadable XML, XML over 64 MiB or nesting over 256 elements.</exception>
    public static InvoiceDocumentInfo Detect(byte[] input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var stream = new MemoryStream(input, writable: false);
        return Detect(stream);
    }

    /// <summary>Identifies a document from its contents without seeking or closing the stream.</summary>
    /// <param name="input">Read from the current position through the five-byte PDF signature or the end of the XML.</param>
    /// <returns>Format information as for <see cref="Detect(byte[])"/>.</returns>
    /// <exception cref="InvoiceDocumentException">Unsupported input, unreadable XML, XML over 64 MiB or nesting over 256 elements.</exception>
    public static InvoiceDocumentInfo Detect(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var prefix = new byte[PdfSignature.Length];
        var length = input.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        if (prefix.AsSpan(0, length).SequenceEqual(PdfSignature))
        {
            return new InvoiceDocumentInfo { Container = InvoiceContainer.Pdf };
        }

        using var xml = new XmlInput(input, prefix.AsMemory(0, length), InvoiceReaderOptions.XmlCeiling);
        var (syntax, identifier) = DetectXml(xml);
        return new InvoiceDocumentInfo { Container = InvoiceContainer.Xml, Syntax = syntax, SpecificationIdentifier = identifier };
    }

    private static (InvoiceXmlSyntax Syntax, string? Identifier) DetectXml(XmlInput xml)
    {
        try
        {
            using var reader = XmlReader.Create(xml, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            });
            reader.MoveToContent();
            var syntax = (reader.NamespaceURI, reader.LocalName) switch
            {
                (CiiNamespaces.Rsm, CiiNamespaces.RootElement) => InvoiceXmlSyntax.Cii,
                (UblNamespaces.Invoice, "Invoice") => InvoiceXmlSyntax.UblInvoice,
                (UblNamespaces.CreditNote, "CreditNote") => InvoiceXmlSyntax.UblCreditNote,
                _ => (InvoiceXmlSyntax?)null,
            };

            // Finish parsing even after finding BT-24. A truncated or concatenated document must fail.
            var identifier = syntax.HasValue ? ReadIdentifier(reader, syntax.Value) : null;
            while (ReadNode(reader)) { }

            return (syntax ?? throw new InvoiceDocumentException(
                "The XML root is not a CII invoice, UBL invoice or UBL credit note."), identifier);
        }
        catch (XmlException exception)
        {
            throw xml.LooksLikeXml
                ? new InvoiceDocumentException(InvoiceDocumentError.MalformedXml, "The invoice XML cannot be read.", exception)
                : new InvoiceDocumentException("Expected a PDF signature or an invoice XML document.", exception);
        }
    }

    private static bool ReadNode(XmlReader reader)
    {
        if (!reader.Read())
        {
            return false;
        }

        if (reader.NodeType == XmlNodeType.Element && reader.Depth >= MaximumXmlDepth)
        {
            throw new InvoiceDocumentException(InvoiceDocumentError.LimitExceeded, "The invoice XML is nested too deeply.");
        }

        return true;
    }

    private static string? ReadIdentifier(XmlReader reader, InvoiceXmlSyntax syntax)
    {
        var context = false;
        var guideline = false;
        while (ReadNode(reader))
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (syntax == InvoiceXmlSyntax.Cii)
            {
                switch (reader.Depth)
                {
                    case 1:
                        context = reader.IsStartElement("ExchangedDocumentContext", CiiNamespaces.Rsm);
                        break;
                    case 2:
                        guideline = context && reader.IsStartElement("GuidelineSpecifiedDocumentContextParameter", CiiNamespaces.Ram);
                        break;
                    case 3 when guideline && reader.IsStartElement("ID", CiiNamespaces.Ram):
                        return ReadText(reader);
                }
            }
            else if (reader.Depth == 1 && reader.IsStartElement("CustomizationID", UblNamespaces.Cbc))
            {
                return ReadText(reader);
            }
        }

        return null;
    }

    // Match the validator's XML string value, including CDATA and excluding comments.
    internal static string ReadText(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        var depth = reader.Depth;
        string? first = null;
        StringBuilder? parts = null;
        while (ReadNode(reader) && reader.Depth > depth)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                if (first is null)
                {
                    first = reader.Value;
                }
                else
                {
                    (parts ??= new StringBuilder(first)).Append(reader.Value);
                }
            }
        }

        return parts?.ToString() ?? first ?? string.Empty;
    }
}
