using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Supplies document-scoped file specifications, embedded bytes and XMP from Blattkern.</summary>
internal static class ExtractionAdapter
{
    internal static EmbeddedInvoice? Extract(PdfDocument document) =>
        InvoiceSelection.ByFileName(Describe(document, document.ListFileSpecifications()));

    internal static InvoiceExtractionResult ExtractWithXmp(PdfDocument document) =>
        InvoiceSelection.WithXmp(Describe(document, FilesForXmp(document)), () => ReadDocumentFileName(document));

    private static IEnumerable<InvoiceAttachment> Describe(PdfDocument document, IReadOnlyList<PdfAttachment> files)
    {
        // Blattkern combines the tree keys and /AF registration of each indirect specification.
        // ReadEmbeddedFile enforces the 64 MiB decoded limit and returns null for external files.
        foreach (var file in files)
        {
            yield return new InvoiceAttachment(() => document.ReadEmbeddedFile(file.Handle))
            {
                NameTreeKeys = [.. file.NameTreeKeys.Select(key => (key.Text, key.Position))],
                UnicodeFileName = file.UnicodeFileName,
                FileName = file.FileName,
                IsAssociatedFile = file.Sources.HasFlag(PdfAttachmentSources.CatalogAf),
                Relationship = Relationship(file.Relationship),
                // Only a resolved stream header supplies these properties. Their absence is inconclusive.
                IsKnownEmbedded = file.MediaType is not null || file.DeclaredSize.HasValue,
            };
        }
    }

    // A PDF name is a single case-sensitive token. Enum.TryParse also accepts numbers and lists.
    private static AttachmentRelationship? Relationship(string? name) => name switch
    {
        "Alternative" => AttachmentRelationship.Alternative,
        "Data" => AttachmentRelationship.Data,
        "Source" => AttachmentRelationship.Source,
        "Supplement" => AttachmentRelationship.Supplement,
        "Unspecified" => AttachmentRelationship.Unspecified,
        _ => null,
    };

    private static IReadOnlyList<PdfAttachment> FilesForXmp(PdfDocument document)
    {
        try
        {
            var files = document.ListAttachments();
            if (files.All(file => file.FileName is not null && file.NameTreeKeys.All(key => key.Text is not null)))
            {
                return files;
            }
        }
        catch (PdfException exception) when (exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            // The specification reader also accepts direct dictionaries and unsorted name trees.
        }

        // It also decodes PDFDocEncoding aliases that the attachment reader can leave unset.
        return document.ListFileSpecifications();
    }

    private static string? ReadDocumentFileName(PdfDocument document)
    {
        using var buffer = new MemoryStream();
        try
        {
            if (!document.TryCopyCatalogXmpTo(buffer))
            {
                return null;
            }
        }
        catch (PdfException exception) when (exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            return null;
        }

        buffer.Position = 0;
        return XmpPacket.DocumentFileName(buffer);
    }

    internal static T Read<T>(byte[] pdf, Func<PdfDocument, T> extract)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            using var document = PdfDocument.OpenReadOnlyWithEmptyPassword(pdf);
            return extract(document);
        }
        catch (PdfException exception)
        {
            throw Failure(exception);
        }
    }

    internal static HybridPdfException Failure(PdfException exception) => new(
        [exception.Code == PdfErrorCode.ProtectedDocument
            ? new PdfProblem(PdfProblemKind.Encrypted, "The PDF is encrypted and needs a password to open.")
            : new PdfProblem(PdfProblemKind.Unreadable, $"The PDF cannot be read ({exception.Code}): {exception.Message}")],
        exception);
}
