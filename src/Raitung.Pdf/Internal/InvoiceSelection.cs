using System.Runtime.ExceptionServices;

namespace Raitung.Pdf.Internal;

/// <summary>Chooses the only embedded invoice, or the one that the XMP declares among several.</summary>
internal static class InvoiceSelection
{
    // The number of files decoded at most to find out whether they are embedded, and at most to compare them.
    private const int MaximumDecodedFiles = 8;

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

    private sealed record Decoded(InvoiceAttachment File, EmbeddedInvoice Invoice);

    internal static InvoiceExtractionResult WithXmp(IEnumerable<InvoiceAttachment> files, Func<string?> readDocumentFileName) =>
        Select(files, readDocumentFileName).Result;

    /// <summary>The selection with the file specification that supplied the invoice.</summary>
    internal static (InvoiceExtractionResult Result, InvoiceAttachment? File) Select(
        IEnumerable<InvoiceAttachment> files, Func<string?> readDocumentFileName)
    {
        var candidates = RankedNames(files).DistinctBy(match => match.File).ToArray();
        if (candidates.Length <= 1)
        {
            var invoice = candidates.FirstOrDefault()?.Read();
            return (new InvoiceExtractionResult { Invoice = invoice }, invoice is null ? null : candidates[0].File);
        }

        var embedded = new HashSet<InvoiceAttachment>();
        var declaredFilesCompete = false;
        var decodedFiles = 0;
        IEnumerable<Match> remaining = candidates;
        if (readDocumentFileName() is { Length: > 0 } declared)
        {
            var named = candidates.Select(candidate => MatchDeclaredName(candidate.File, declared))
                .OfType<Match>().ToDictionary(match => match.File);
            if ((ReadUnique(named.Values) ?? ReadIdentical(EmbeddedOnly(named.Values))) is { } selected)
            {
                return Selected(selected);
            }

            declaredFilesCompete = embedded.Count > 0;
            remaining = candidates.Where(candidate => !named.ContainsKey(candidate.File));
        }

        if (ReadUnique(remaining) is { } only)
        {
            return Selected(only);
        }

        // Embedded files with the declared name were compared above. They differ or could not be compared.
        var competing = EmbeddedOnly(candidates);
        return !declaredFilesCompete && ReadIdentical(competing) is { } same
            ? Selected(same)
            : (new InvoiceExtractionResult { CompetingFileNames = [.. competing.Select(match => match.Name)] }, null);

        static (InvoiceExtractionResult, InvoiceAttachment?) Selected(Decoded decoded) =>
            (new InvoiceExtractionResult { Invoice = decoded.Invoice }, decoded.File);

        Match[] EmbeddedOnly(IEnumerable<Match> matches) => [.. matches.Where(match => embedded.Contains(match.File))];

        // Probe only files whose status is unknown. Keep at most one decoded invoice across the
        // two passes, and count all embedded files in the original ranking when reporting ambiguity.
        // An external reference has no content to decode, so it doesn't count towards the limit. Once the limit is
        // reached, several invoices compete anyway, and each further file counts as embedded without a probe.
        Decoded? ReadUnique(IEnumerable<Match> matches)
        {
            Match? single = null;
            EmbeddedInvoice? decoded = null;
            foreach (var match in matches)
            {
                var known = match.File.IsKnownEmbedded || decodedFiles >= MaximumDecodedFiles;
                var invoice = known ? null : match.Read();
                if (known || invoice is not null)
                {
                    decodedFiles += known ? 0 : 1;
                    embedded.Add(match.File);
                    single = embedded.Count == 1 ? match : null;
                    decoded = single is null ? null : invoice;
                }
            }

            return single is not null && (decoded ?? single.Read()) is { } unique ? new Decoded(single.File, unique) : null;
        }
    }

    // A producer can register one invoice with two file specifications, for example one in the name tree and one in
    // the catalog's /AF. Files with the same bytes hold the same invoice, so there is nothing to choose.
    private static Decoded? ReadIdentical(Match[] matches)
    {
        if (matches.Length is 0 or > MaximumDecodedFiles)
        {
            return null;
        }

        Decoded? first = null;
        ExceptionDispatchInfo? failure = null;
        foreach (var match in matches)
        {
            EmbeddedInvoice? invoice;
            try
            {
                invoice = match.Read();
            }
            catch (Exception exception) when (exception is HybridPdfException or InvalidDataException or Blattkern.PdfException)
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
                continue;
            }

            // A file that cannot be read cannot be compared with one that can.
            if (invoice is null || failure is not null || (first is not null && !invoice.Xml.Span.SequenceEqual(first.Invoice.Xml.Span)))
            {
                return null;
            }

            first ??= new Decoded(match.File, invoice);
        }

        // Files that differ in name may still be different invoices.
        if (first is null && matches.All(match => string.Equals(match.Name, matches[0].Name, StringComparison.OrdinalIgnoreCase)))
        {
            failure?.Throw();
        }

        return failure is null ? first : null;
    }

    private static Match? MatchDeclaredName(InvoiceAttachment file, string declared)
    {
        var names = file.NameTreeKeys.Select(key => key.Text).Append(file.UnicodeFileName).Append(file.FileName);
        var name = names.FirstOrDefault(alias => string.Equals(alias?.Trim(), declared, StringComparison.OrdinalIgnoreCase));
        return name is null ? null : new Match(file, name);
    }

    private static IEnumerable<Match> RankedNames(IEnumerable<InvoiceAttachment> files) =>
        from candidate in Candidates(files)
        orderby candidate.Rank, candidate.Match.File.IsAssociatedFile descending, candidate.Position
        select candidate.Match;

    private static IEnumerable<(Match Match, int Rank, int Position)> Candidates(IEnumerable<InvoiceAttachment> files)
    {
        foreach (var file in files)
        {
            var (name, rank, position) = BestName(file);
            if (name is not null)
            {
                yield return (new Match(file, name), rank, position);
            }
        }
    }

    private static (string? Name, int Rank, int Position) BestName(InvoiceAttachment file)
    {
        (string? Name, int Rank, int Position) best = (null, int.MaxValue, int.MaxValue);
        var firstPosition = int.MaxValue;
        foreach (var key in file.NameTreeKeys)
        {
            firstPosition = Math.Min(firstPosition, key.Position);
            Consider(key.Text, key.Position);
        }

        // /UF and /F apply to every alias. Only their earliest position can win, with
        // the key itself taking precedence at the same rank and position.
        Consider(file.UnicodeFileName, firstPosition);
        Consider(file.FileName, firstPosition);
        return best;

        void Consider(string? name, int position)
        {
            if (name is null)
            {
                return;
            }

            var rank = Attachments.InvoiceNameRank(name);
            if (rank >= 0 && (rank < best.Rank || (rank == best.Rank && position < best.Position)))
            {
                best = (name, rank, position);
            }
        }
    }
}
