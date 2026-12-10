using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Raitung chooses the invoice. Blattkern opens, enumerates and decodes the PDF.</summary>
internal static class ExtractionAdapter
{
    private sealed record Match(PdfAttachment File, string Name);

    internal static EmbeddedInvoice? Extract(PdfDocument document) => ReadInvoice(document, RankedNames(document).FirstOrDefault());

    internal static InvoiceExtractionResult ExtractWithXmp(PdfDocument document)
    {
        // Blattkern gives one handle to a file specification shared by the name tree and /AF.
        // Keep all of its recognized names so XMP can select it by any of them.
        var candidates = RankedNames(document).GroupBy(match => match.File.Handle).ToList();
        if (candidates.Count <= 1)
        {
            return new InvoiceExtractionResult { Invoice = ReadInvoice(document, candidates.FirstOrDefault()?.First()) };
        }

        if (ReadDocumentFileName(document) is { } declared)
        {
            var matches = candidates.Select(group => group.FirstOrDefault(match =>
                    string.Equals(match.Name.Trim(), declared, StringComparison.OrdinalIgnoreCase)))
                .OfType<Match>().Take(2).ToArray();
            if (matches.Length == 1)
            {
                return new InvoiceExtractionResult { Invoice = ReadInvoice(document, matches[0]) };
            }
        }

        return new InvoiceExtractionResult { CompetingFileNames = [.. candidates.Select(group => group.First().Name)] };
    }

    private static IEnumerable<Match> RankedNames(PdfDocument document) =>
        from file in document.ListFileSpecifications()
        let associated = file.Sources.HasFlag(PdfAttachmentSources.CatalogAf)
        from key in file.NameTreeKeys.DefaultIfEmpty()
        from name in new[] { key?.Text, file.UnicodeFileName, file.FileName }.OfType<string>()
        let rank = Attachments.InvoiceNameRank(name)
        where rank >= 0
        orderby rank, associated descending, key?.Position ?? int.MaxValue
        select new Match(file, name);

    private static EmbeddedInvoice? ReadInvoice(PdfDocument document, Match? match) =>
        match is null || document.ReadEmbeddedFile(match.File.Handle) is not { } bytes ? null : new EmbeddedInvoice
        {
            FileName = match.Name,
            Xml = bytes,
            Relationship = Enum.TryParse<AttachmentRelationship>(match.File.Relationship, out var value) ? value : null,
            IsAssociatedFile = match.File.Sources.HasFlag(PdfAttachmentSources.CatalogAf),
        };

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
