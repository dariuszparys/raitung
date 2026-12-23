using System.Xml;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;

namespace Raitung.Documents;

internal static class SupportingDocumentReader
{
    private const int BlockLength = 1024;

    private enum Field
    {
        Reference,
        Description,
        Location,
        Type,
        File,
    }

    internal static ValueList<SupportingDocumentInfo> Inspect(InvoiceDocument document)
    {
        var cii = document.Syntax == InvoiceXmlSyntax.Cii;
        var result = new List<SupportingDocumentInfo>();
        var ordinal = 0;
        foreach (var reference in References(document))
        {
            string? id = null, description = null, location = null, type = null, fileName = null, mimeCode = null;
            var attachment = -1;
            foreach (var (kind, field) in Fields(reference, cii))
            {
                switch (kind)
                {
                    case Field.Reference:
                        id = Token(field, cii);
                        break;
                    case Field.Type:
                        type = Token(field, cii);
                        break;
                    case Field.Location:
                        location = Token(field, cii);
                        break;
                    case Field.Description when cii || description is null:
                        var value = InvoiceReader.ReadText(field);
                        description = !cii && string.IsNullOrWhiteSpace(value) ? null : value;
                        break;
                    case Field.File:
                        attachment = ordinal++;
                        fileName = field.GetAttribute("filename");
                        mimeCode = field.GetAttribute("mimeCode")?.Trim();
                        break;
                }
            }

            if (!IsSupporting(type, id, cii))
            {
                continue;
            }

            result.Add(new SupportingDocumentInfo(document, attachment)
            {
                Reference = id,
                Description = description,
                ExternalLocation = location,
                FileName = fileName,
                MimeCode = mimeCode,
            });
        }

        return result.ToValueList();
    }

    // As in the model readers, 50 identifies a CII tender or a UBL credit note project.
    internal static bool IsSupporting(string? type, string? id, bool cii) =>
        type != ReferencedDocumentTypeCodes.TenderOrLot
        && (type != ReferencedDocumentTypeCodes.InvoicedObject || (cii && id is null));

    // Replay the same paths by position. Names need not be unique, and unselected files need not be decodable.
    internal static ReadOnlyMemory<byte> ReadContent(InvoiceDocument document, int ordinal, int maximumBytes)
    {
        foreach (var reference in References(document))
        {
            foreach (var (kind, field) in Fields(reference, document.Syntax == InvoiceXmlSyntax.Cii))
            {
                if (kind == Field.File && ordinal-- == 0)
                {
                    return Decode(field, maximumBytes);
                }
            }
        }

        throw new InvoiceDocumentException(InvoiceDocumentError.MalformedAttachment, "The supporting file is missing.");
    }

    private static string? Token(XmlReader reader, bool cii)
    {
        var value = InvoiceReader.ReadText(reader).Trim();
        return cii || value.Length > 0 ? value : null;
    }

    private static IEnumerable<XmlReader> References(InvoiceDocument document)
    {
        using var stream = XmlInput.FromMemory(document.Xml);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        });

        var transaction = false;
        var agreement = false;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (document.Syntax == InvoiceXmlSyntax.Cii)
            {
                switch (reader.Depth)
                {
                    case 1:
                        transaction = reader.IsStartElement("SupplyChainTradeTransaction", CiiNamespaces.Rsm);
                        break;
                    case 2:
                        agreement = transaction && reader.IsStartElement("ApplicableHeaderTradeAgreement", CiiNamespaces.Ram);
                        break;
                    case 3 when agreement && reader.IsStartElement("AdditionalReferencedDocument", CiiNamespaces.Ram):
                        yield return reader;
                        break;
                }
            }
            else if (reader.Depth == 1 && reader.IsStartElement("AdditionalDocumentReference", UblNamespaces.Cac))
            {
                yield return reader;
            }
        }
    }

    private static IEnumerable<(Field Kind, XmlReader Reader)> Fields(XmlReader reference, bool cii)
    {
        using var reader = reference.ReadSubtree();
        var attachment = false;
        var external = false;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth == 1)
            {
                attachment = !cii && reader.IsStartElement("Attachment", UblNamespaces.Cac);
                external = false;
            }
            else if (reader.Depth == 2)
            {
                external = attachment && reader.IsStartElement("ExternalReference", UblNamespaces.Cac);
            }

            var kind = (cii, reader.Depth, reader.NamespaceURI, reader.LocalName) switch
            {
                (true, 1, CiiNamespaces.Ram, "IssuerAssignedID") or (false, 1, UblNamespaces.Cbc, "ID") => Field.Reference,
                (true, 1, CiiNamespaces.Ram, "TypeCode") or (false, 1, UblNamespaces.Cbc, "DocumentTypeCode") => Field.Type,
                (true, 1, CiiNamespaces.Ram, "Name") or (false, 1, UblNamespaces.Cbc, "DocumentDescription") => Field.Description,
                (true, 1, CiiNamespaces.Ram, "URIID") => Field.Location,
                (true, 1, CiiNamespaces.Ram, "AttachmentBinaryObject") => Field.File,
                (false, 2, UblNamespaces.Cbc, "EmbeddedDocumentBinaryObject") when attachment => Field.File,
                (false, 3, UblNamespaces.Cbc, "URI") when external => Field.Location,
                _ => (Field?)null,
            };
            if (kind.HasValue)
            {
                yield return (kind.Value, reader);
            }
        }
    }

    // XmlReader.ReadElementContentAsBase64 accepts incomplete padding. Use the same decoder as
    // the model readers, in whole groups of four across whitespace, comments and CDATA.
    private static ReadOnlyMemory<byte> Decode(XmlReader reader, int limit)
    {
        if (reader.IsEmptyElement)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        // Always offer the XML reader room for a surrogate pair, including at a Base64 block boundary.
        var input = new char[4096];
        Span<char> chars = stackalloc char[BlockLength];
        var buffered = 0;
        var padded = false;
        using var bytes = new MemoryStream();
        while (reader.Read() && reader.NodeType != XmlNodeType.EndElement)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                throw Malformed();
            }

            int count;
            while ((count = reader.ReadValueChunk(input, 0, input.Length)) > 0)
            {
                foreach (var value in input.AsSpan(0, count))
                {
                    if (value is ' ' or '\t' or '\r' or '\n')
                    {
                        continue;
                    }

                    if (padded)
                    {
                        throw Malformed();
                    }

                    chars[buffered++] = value;
                    if (buffered == chars.Length)
                    {
                        WriteBlock(chars, bytes, limit);
                        padded = chars[^1] == '=';
                        buffered = 0;
                    }
                }
            }
        }

        WriteBlock(chars[..buffered], bytes, limit);
        return bytes.GetBuffer().AsMemory(0, (int)bytes.Length);
    }

    private static void WriteBlock(ReadOnlySpan<char> chars, MemoryStream bytes, int limit)
    {
        Span<byte> block = stackalloc byte[BlockLength / 4 * 3];
        if (!Convert.TryFromBase64Chars(chars, block, out var length))
        {
            throw Malformed();
        }

        if (length > limit - bytes.Length)
        {
            throw new InvoiceDocumentException(InvoiceDocumentError.LimitExceeded, "The supporting file exceeds the byte limit.");
        }

        // Do not let MemoryStream double its capacity past a caller's limit.
        if (bytes.Length + length > bytes.Capacity && Math.Max(256, bytes.Capacity * 2) > limit)
        {
            bytes.Capacity = limit;
        }

        bytes.Write(block[..length]);
    }

    private static InvoiceDocumentException Malformed() =>
        new(InvoiceDocumentError.MalformedAttachment, "The supporting file is not valid Base64.");
}
