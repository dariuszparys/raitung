using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>The settings of one hybrid invoice, resolved from the options and the profile.</summary>
internal sealed record HybridSettings(
    string FileName,
    AttachmentRelationship Relationship,
    DateTimeOffset Timestamp,
    FacturXMetadata FacturX);

/// <summary>
/// Turns a checked carrier into a PDF/A-3b hybrid invoice. Raitung builds the XMP packet (merged into the carrier's, or
/// new from its document information) and supplies the fallback sRGB profile; Blattkern writes the incremental update
/// with the metadata, the output intent if needed, and the invoice XML as an associated file.
/// </summary>
internal static class WriterAdapter
{
    private static readonly Lazy<byte[]> s_srgb = new(LoadProfile);

    public static byte[] Write(ReadOnlyMemory<byte> carrier, byte[] invoice, HybridSettings settings, PdfOpenOptions? options)
    {
        using var pdf = PdfDocument.Open(carrier, options: options);
        using var existing = new MemoryStream();
        var packet = pdf.TryCopyCatalogXmpTo(existing)
            ? XmpPacket.Merge(existing.ToArray(), settings.FacturX)
            : null;

        if (packet is null)
        {
            var info = pdf.ReadInformation();
            packet = XmpPacket.Create(
                new DocumentInfo(info.Title, info.Author, info.Subject, info.Keywords, info.Creator,
                    info.Producer, info.CreationDate, info.ModificationDate),
                settings.Timestamp, settings.FacturX);
        }

        using var payload = new MemoryStream(invoice, writable: false);
        using var result = new MemoryStream();
        var request = new PdfAttachmentRequest(settings.FileName, "text/xml", payload, payload.Length)
        {
            Relationship = settings.Relationship.ToString(),
            ModificationTime = settings.Timestamp,
            Description = $"Invoice XML ({settings.FacturX.ConformanceLevel})",
        };
        pdf.WriteWithAttachment(request, result, new PdfWriteOptions
        {
            Conversion = new PdfA3ConversionOptions(s_srgb.Value),
            ReplacementXmp = packet,
        });
        return result.ToArray();
    }

    private static byte[] LoadProfile()
    {
        using var stream = typeof(WriterAdapter).Assembly.GetManifestResourceStream("Raitung.Pdf/sRGB-v2-micro.icc")
            ?? throw new InvalidOperationException("The bundled sRGB profile is missing.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
