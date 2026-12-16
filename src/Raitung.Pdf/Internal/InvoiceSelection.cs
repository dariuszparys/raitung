namespace Raitung.Pdf.Internal;

/// <summary>Chooses an invoice by filename priority or by the XMP declaration among eligible files.</summary>
internal static class InvoiceSelection
{
    private sealed record Match(InvoiceAttachment File, string Name)
    {
        internal EmbeddedInvoice? Read() => File.ReadPayload() is { } bytes ? new EmbeddedInvoice
        {
            FileName = Name,
            Xml = bytes,
            Relationship = File.Relationship,
            IsAssociatedFile = File.IsAssociatedFile,
        } : null;
    }

    internal static EmbeddedInvoice? ByFileName(IEnumerable<InvoiceAttachment> files) =>
        RankedNames(files).FirstOrDefault()?.Read();

    internal static InvoiceExtractionResult WithXmp(IEnumerable<InvoiceAttachment> files, Func<string?> readDocumentFileName)
    {
        var candidates = RankedNames(files).DistinctBy(match => match.File).ToArray();
        if (candidates.Length <= 1)
        {
            return new InvoiceExtractionResult { Invoice = candidates.FirstOrDefault()?.Read() };
        }

        var embedded = new HashSet<InvoiceAttachment>();
        IEnumerable<Match> remaining = candidates;
        if (readDocumentFileName() is { Length: > 0 } declared)
        {
            var named = candidates.Select(candidate => MatchDeclaredName(candidate.File, declared))
                .OfType<Match>().ToDictionary(match => match.File);
            if (ReadUnique(named.Values) is { } selected)
            {
                return new InvoiceExtractionResult { Invoice = selected };
            }

            remaining = candidates.Where(candidate => !named.ContainsKey(candidate.File));
        }

        if (ReadUnique(remaining) is { } only)
        {
            return new InvoiceExtractionResult { Invoice = only };
        }

        var competingNames = candidates.Where(match => embedded.Contains(match.File)).Select(match => match.Name);
        return new InvoiceExtractionResult { CompetingFileNames = [.. competingNames] };

        // Probe only files whose status is unknown. Keep at most one decoded invoice across the
        // two passes, and count all embedded files in the original ranking when reporting ambiguity.
        EmbeddedInvoice? ReadUnique(IEnumerable<Match> matches)
        {
            Match? single = null;
            EmbeddedInvoice? decoded = null;
            foreach (var match in matches)
            {
                var invoice = match.File.IsKnownEmbedded ? null : match.Read();
                if (match.File.IsKnownEmbedded || invoice is not null)
                {
                    embedded.Add(match.File);
                    single = embedded.Count == 1 ? match : null;
                    decoded = single is null ? null : invoice;
                }
            }

            return decoded ?? single?.Read();
        }
    }

    private static Match? MatchDeclaredName(InvoiceAttachment file, string declared)
    {
        var names = file.NameTreeKeys.Select(key => key.Text).Append(file.UnicodeFileName).Append(file.FileName);
        var name = names.FirstOrDefault(alias => string.Equals(alias?.Trim(), declared, StringComparison.OrdinalIgnoreCase));
        return name is null ? null : new Match(file, name);
    }

    private static IEnumerable<Match> RankedNames(IEnumerable<InvoiceAttachment> files) =>
        from file in files
        from key in file.NameTreeKeys.DefaultIfEmpty((Text: null, Position: int.MaxValue))
        from name in new[] { key.Text, file.UnicodeFileName, file.FileName }.OfType<string>()
        let rank = Attachments.InvoiceNameRank(name)
        where rank >= 0
        orderby rank, file.IsAssociatedFile descending, key.Position
        select new Match(file, name);
}
