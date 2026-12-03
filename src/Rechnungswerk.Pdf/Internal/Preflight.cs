using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>
/// Checks, before anything is written, whether an appended update can turn the carrier into a PDF/A-3b hybrid
/// invoice. It reports what the update cannot fix: the update adds metadata, an output intent and the attachment, but
/// does not touch the carrier's content.
/// </summary>
internal static class Preflight
{
    private static readonly FacturXMetadata s_probe = new("INVOICE", "factur-x.xml", "1.0", "EN 16931");

    public static List<PdfProblem> Check(Carrier carrier, out LastSection? last)
    {
        var problems = new List<PdfProblem>();
        CheckHeader(carrier.Bytes, problems);

        if (carrier.Document.IsEncrypted)
        {
            problems.Add(new PdfProblem(PdfProblemKind.Encrypted, "The PDF is encrypted; PDF/A forbids encryption."));
        }

        last = LastSection.Find(carrier.Bytes, carrier.Document);
        if (last is null)
        {
            problems.Add(new PdfProblem(
                PdfProblemKind.Damaged,
                "The cross-reference section the file's last startxref points to could not be read; the parser had to search the file."));
        }

        var objects = carrier.Objects;
        foreach (var attachment in Attachments.Find(objects))
        {
            var name = attachment.Names.FirstOrDefault(x => Attachments.InvoiceNameRank(x) >= 0);
            if (name is not null)
            {
                problems.Add(new PdfProblem(
                    PdfProblemKind.AlreadyHybridInvoice,
                    $"The PDF already has an invoice attachment '{name}'."));
            }
        }

        var catalog = objects.Dictionary(new IndirectReferenceToken(objects.Root));
        if (objects.Resolve(catalog?.Data.GetValueOrDefault("Metadata")) is StreamToken metadata)
        {
            var packet = objects.Decode(metadata);
            var merged = packet is null ? null : XmpPacket.Merge(packet, s_probe);
            if (merged is null)
            {
                problems.Add(new PdfProblem(
                    PdfProblemKind.InvalidMetadata,
                    "The document's XMP metadata cannot be decoded or is not an XMP packet with rdf:RDF, so it cannot be merged."));
            }
            else
            {
                foreach (var ns in XmpPacket.UndefinedNamespaces(merged))
                {
                    problems.Add(new PdfProblem(
                        PdfProblemKind.UndefinedMetadataProperty,
                        $"The document's XMP metadata has properties in the namespace '{ns}', which no extension schema describes."));
                }
            }
        }

        foreach (var owner in Attachments.DirectFileSpecificationOwners(objects))
        {
            problems.Add(new PdfProblem(
                PdfProblemKind.UnsupportedAttachment,
                $"The object {owner.ObjectNumber} {owner.Generation} R holds an embedded file's specification as a direct dictionary."));
        }

        ContentCheck.Run(objects, problems);
        return problems;
    }

    /// <summary>
    /// PDF/A-3 (ISO 19005-3, 6.1.2): the file starts with <c>%PDF-1.n</c> (n from 0 to 7) and an end-of-line marker,
    /// followed by a comment of at least four bytes above 127.
    /// </summary>
    private static void CheckHeader(byte[] bytes, List<PdfProblem> problems)
    {
        var header = "%PDF-1."u8;
        var position = header.Length;
        var valid = bytes.AsSpan().StartsWith(header)
            && bytes.Length > position
            && bytes[position] is >= (byte)'0' and <= (byte)'7';
        position++;

        if (valid)
        {
            // One end-of-line marker: CR, LF or CR LF.
            if (position < bytes.Length && bytes[position] == '\r')
            {
                position++;
                if (position < bytes.Length && bytes[position] == '\n')
                {
                    position++;
                }
            }
            else if (position < bytes.Length && bytes[position] == '\n')
            {
                position++;
            }
            else
            {
                valid = false;
            }
        }

        if (valid)
        {
            valid = position + 5 <= bytes.Length
                && bytes[position] == '%'
                && bytes.AsSpan(position + 1, 4).IndexOfAnyInRange((byte)0, (byte)127) < 0;
        }

        if (!valid)
        {
            var version = bytes.AsSpan(0, Math.Min(8, bytes.Length));
            problems.Add(new PdfProblem(
                PdfProblemKind.UnsupportedHeader,
                $"The file header '{System.Text.Encoding.ASCII.GetString(version)}' is not %PDF-1.0 to %PDF-1.7 followed by a comment of four binary bytes, as PDF/A-3 requires."));
        }
    }
}
