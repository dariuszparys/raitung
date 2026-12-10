using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Raitung chooses the invoice. Blattkern opens, enumerates and decodes the PDF.</summary>
internal static class ExtractionAdapter
{
    private sealed record Match(PdfAttachment File, string Name);

    internal static EmbeddedInvoice? Extract(PdfDocument document) =>
        ReadInvoice(document, RankedNames(document.ListFileSpecifications()).FirstOrDefault());

    internal static InvoiceExtractionResult ExtractWithXmp(PdfDocument document)
    {
        var candidates = RankedNames(FilesForXmp(document)).DistinctBy(match => match.File.Handle).ToArray();
        if (candidates.Length <= 1)
        {
            return new InvoiceExtractionResult { Invoice = ReadInvoice(document, candidates.FirstOrDefault()) };
        }

        var embedded = new HashSet<PdfAttachmentHandle>();
        IEnumerable<Match> remaining = candidates;
        if (ReadDocumentFileName(document) is { Length: > 0 } declared)
        {
            var named = candidates.Select(candidate => MatchDeclaredName(candidate.File, declared))
                .OfType<Match>().ToDictionary(match => match.File.Handle);
            if (ReadUnique(named.Values) is { } selected)
            {
                return new InvoiceExtractionResult { Invoice = selected };
            }

            remaining = candidates.Where(candidate => !named.ContainsKey(candidate.File.Handle));
        }

        if (ReadUnique(remaining) is { } only)
        {
            return new InvoiceExtractionResult { Invoice = only };
        }

        var competingNames = candidates.Where(match => embedded.Contains(match.File.Handle)).Select(match => match.Name);
        return new InvoiceExtractionResult { CompetingFileNames = [.. competingNames] };

        // A recognized name can point to an external file. Count each handle only when it has a payload.
        EmbeddedInvoice? ReadUnique(IEnumerable<Match> matches)
        {
            Match? single = null;
            EmbeddedInvoice? decoded = null;
            foreach (var match in matches)
            {
                // Blattkern supplies these properties only after resolving an embedded stream header.
                // With neither property, ReadEmbeddedFile distinguishes an external reference from a payload.
                var hasStreamHeader = match.File.MediaType is not null || match.File.DeclaredSize.HasValue;
                var invoice = hasStreamHeader ? null : ReadInvoice(document, match);
                if (hasStreamHeader || invoice is not null)
                {
                    embedded.Add(match.File.Handle);
                    single = embedded.Count == 1 ? match : null;
                    decoded = single is null ? null : invoice;
                }
            }

            return single is null ? null : decoded ?? ReadInvoice(document, single);
        }
    }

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

    private static Match? MatchDeclaredName(PdfAttachment file, string declared)
    {
        var names = file.NameTreeKeys.Select(key => key.Text).Append(file.UnicodeFileName).Append(file.FileName);
        var name = names.FirstOrDefault(alias => string.Equals(alias?.Trim(), declared, StringComparison.OrdinalIgnoreCase));
        return name is null ? null : new Match(file, name);
    }

    private static IEnumerable<Match> RankedNames(IReadOnlyList<PdfAttachment> files) =>
        from file in files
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
