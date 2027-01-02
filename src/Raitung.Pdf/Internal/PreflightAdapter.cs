using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>The carrier to write to, or the problems against it and the first reader error that stopped the inspection or a repair.</summary>
internal sealed record CarrierPreflight(ReadOnlyMemory<byte> Pdf, List<PdfProblem> Problems, ValueList<PdfAppliedRepair> AppliedRepairs,
    PdfException? Cause = null);

/// <summary>Combines Blattkern's PDF/A carrier findings with Raitung's invoice name and XMP checks.</summary>
internal static class PreflightAdapter
{
    private static readonly FacturXMetadata s_probe = new("INVOICE", "factur-x.xml", "1.0", "EN 16931");

    internal static CarrierPreflight Prepare(byte[] bytes, PdfOpenOptions? options, PdfCarrierRepairOptions? repairs)
    {
        var (original, cause) = Check(bytes, options);
        // A cause means that the PDF is damaged or unreadable. A finding of a later Blattkern patch has none.
        if (repairs is null || cause is not null
            || original.Any(p => p.Kind is PdfProblemKind.Encrypted or PdfProblemKind.DigitallySigned)
            || !HasRepairCandidate(original, repairs.Repairs))
        {
            return new(bytes, original, [], cause);
        }

        try
        {
            using var document = PdfDocument.Open(bytes, options: options);
            var result = document.RepairPdfA3Carrier(repairs);
            var fontProblems = result.Fonts.Where(f => f.Status != PdfFontEmbeddingStatus.Embedded).Select(FontProblem).ToList();
            original.AddRange(fontProblems);
            if (result.AppliedRepairs.Count > 0)
            {
                using var revised = PdfDocument.Open(result.Pdf, options: options);
                var (remaining, revisionCause) = Check(revised, result.Inspection);
                cause ??= revisionCause;
                if (remaining.Count == 0 && fontProblems.Count == 0)
                {
                    var fonts = result.Fonts.ToDictionary(f => (f.ObjectNumber, f.Generation), f => f.BaseFont);
                    return new(result.Pdf, remaining, result.AppliedRepairs.Select(r =>
                    {
                        var kind = RepairAdapter.Applied(r.Kind, repairs.Repairs);
                        return new PdfAppliedRepair(kind, r.ObjectNumber, r.Generation, r.Page)
                        {
                            BaseFont = kind.HasFlag(PdfRepairs.EmbedTrueTypeFonts) ? fonts[(r.ObjectNumber, r.Generation)] : null,
                        };
                    }).ToValueList());
                }

                // No hybrid will be written. Keep the original diagnostics and any additional findings from the revision.
                original.AddRange(remaining.Except(original).ToArray());
            }
        }
        catch (PdfException exception)
        {
            cause ??= exception;
            var failure = Problem(exception);
            if (!original.Contains(failure))
            {
                original.Add(failure);
            }
        }

        return new(bytes, original, [], cause);
    }

    private static bool HasRepairCandidate(List<PdfProblem> problems, PdfCarrierRepairs repairs) =>
        // Actions also removes additional actions from annotations that pass preflight.
        repairs.HasFlag(PdfCarrierRepairs.Actions)
        || (repairs.HasFlag(PdfCarrierRepairs.ImageInterpolation) && problems.Exists(p => p.Kind == PdfProblemKind.ForbiddenXObject))
        || (repairs.HasFlag(PdfCarrierRepairs.AnnotationPrintFlag) && problems.Exists(p => p.Kind == PdfProblemKind.ForbiddenAnnotation))
        || (repairs.HasFlag(PdfCarrierRepairs.EmbedTrueTypeFonts) && problems.Exists(p => p.Kind == PdfProblemKind.FontNotEmbedded));

    internal static PdfProblem FontProblem(PdfFontEmbeddingResult font)
    {
        var (kind, reason) = font.Status switch
        {
            PdfFontEmbeddingStatus.Unavailable => (PdfProblemKind.FontUnavailable, "no font program was supplied"),
            PdfFontEmbeddingStatus.EmbeddingForbidden => (PdfProblemKind.FontEmbeddingForbidden, "the font permissions forbid embedding"),
            PdfFontEmbeddingStatus.UnsupportedFont => (PdfProblemKind.UnsupportedFont, "the font type or program is unsupported"),
            PdfFontEmbeddingStatus.NameMismatch => (PdfProblemKind.FontNameMismatch, "the font name or style does not match unambiguously"),
            PdfFontEmbeddingStatus.UnsupportedEncoding => (PdfProblemKind.UnsupportedFontEncoding, "expected WinAnsi or MacRoman encoding, optionally with /Differences that name known characters"),
            PdfFontEmbeddingStatus.IncompatibleMapping => (PdfProblemKind.IncompatibleFontMapping, "a used character code has no matching character or glyph"),
            PdfFontEmbeddingStatus.IncompatibleMetrics => (PdfProblemKind.IncompatibleFontMetrics, "the glyph widths are missing or incompatible"),
            // A later Blattkern patch can report a status that this version does not know.
            _ => (PdfProblemKind.UnsupportedFont, $"the PDF engine reported {font.Status}"),
        };
        return new PdfProblem(kind, $"Cannot embed '{font.BaseFont}' (object {font.ObjectNumber} {font.Generation}, page {font.Page}): {reason}.")
        {
            BaseFont = font.BaseFont,
            ObjectNumber = font.ObjectNumber,
            Generation = font.Generation,
            Page = font.Page,
        };
    }

    private static (List<PdfProblem> Problems, PdfException? Cause) Check(byte[] bytes, PdfOpenOptions? options)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        try
        {
            using var document = PdfDocument.OpenReadOnlyWithEmptyPassword(bytes, options: options);
            return Check(document);
        }
        catch (PdfException exception)
        {
            return ([Problem(exception)], exception);
        }
    }

    private static (List<PdfProblem> Problems, PdfException? Cause) Check(PdfDocument document, PdfA3Inspection? inspection = null)
    {
        var problems = new List<PdfProblem>();
        if (document.IsEncrypted)
        {
            problems.Add(new PdfProblem(PdfProblemKind.Encrypted, "The PDF is encrypted; PDF/A forbids encryption."));
        }

        try
        {
            Inspect(document, inspection, problems);
        }
        catch (PdfException exception)
        {
            problems.Add(Problem(exception));
            return (problems, exception);
        }

        return (problems, null);
    }

    private static void Inspect(PdfDocument document, PdfA3Inspection? inspection, List<PdfProblem> problems)
    {
        try
        {
            inspection ??= document.InspectPdfA3Carrier();
        }
        catch (PdfException exception) when (exception.Code == PdfErrorCode.UnsupportedFeature)
        {
            // An existing hybrid is ineligible for another invoice even if its object delimiters
            // prevent an archival update. Its attachment names can still be read independently.
            CheckInvoiceNames(document, problems);
            if (problems.Any(p => p.Kind == PdfProblemKind.AlreadyHybridInvoice))
            {
                return;
            }

            throw;
        }

        if (!inspection.HasPdfA3Header)
        {
            problems.Add(new PdfProblem(PdfProblemKind.UnsupportedHeader,
                $"PDF/A-3 requires %PDF-1.0 through %PDF-1.7 immediately followed by one line ending and a comment starting with four binary bytes. Check the version and spacing after '{inspection.Header}'."));
        }

        CheckInvoiceNames(document, problems);
        CheckXmp(document, problems);
        foreach (var finding in inspection.Findings)
        {
            if (finding.Kind != PdfA3FindingKind.Encrypted)
            {
                problems.Add(new PdfProblem(KindOf(finding.Kind.ToString()), finding.Message));
            }
        }
    }

    /// <summary>
    /// Each finding kind other than Encrypted has a <see cref="PdfProblemKind"/> of the same name, including DigitallySigned.
    /// A later Blattkern patch can add kinds, which still stop the update.
    /// </summary>
    internal static PdfProblemKind KindOf(string finding) =>
        Enum.GetNames<PdfProblemKind>().Contains(finding) ? Enum.Parse<PdfProblemKind>(finding) : PdfProblemKind.Unreadable;

    private static void CheckInvoiceNames(PdfDocument document, List<PdfProblem> problems)
    {
        var placements = from file in document.ListFileSpecifications()
                         from key in file.NameTreeKeys.DefaultIfEmpty()
                         orderby key?.Position ?? int.MaxValue
                         select new { File = file, Key = key?.Text };
        foreach (var placement in placements)
        {
            var names = new[] { placement.Key, placement.File.UnicodeFileName, placement.File.FileName };
            if (names.FirstOrDefault(name => name is not null && Attachments.InvoiceNameRank(name) >= 0) is { } name)
            {
                problems.Add(new PdfProblem(PdfProblemKind.AlreadyHybridInvoice,
                    $"The PDF already has an invoice attachment '{name}'."));
            }
        }
    }

    private static PdfProblem Problem(PdfException exception)
    {
        if (exception.IsInvalidFinalCrossReference)
        {
            return new PdfProblem(PdfProblemKind.Damaged,
                "The cross-reference section the file's last startxref points to could not be read; the parser had to search the file.");
        }

        return exception.Code switch
        {
            PdfErrorCode.ProtectedDocument => ExtractionAdapter.Protected(exception),
            PdfErrorCode.UnsupportedFeature => new PdfProblem(PdfProblemKind.Unreadable,
                $"The PDF cannot be used as a PDF/A-3 carrier ({exception.Code}): {exception.Message}"),
            _ => new PdfProblem(PdfProblemKind.Unreadable, $"The PDF cannot be read ({exception.Code}): {exception.Message}"),
        };
    }

    private static void CheckXmp(PdfDocument document, List<PdfProblem> problems)
    {
        using var buffer = new MemoryStream();
        byte[]? merged;
        try
        {
            if (!document.TryCopyCatalogXmpTo(buffer))
            {
                return;
            }

            merged = XmpPacket.Merge(buffer.ToArray(), s_probe);
        }
        catch (PdfException exception) when (exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            merged = null;
        }

        if (merged is null)
        {
            problems.Add(new PdfProblem(PdfProblemKind.InvalidMetadata,
                "The document's XMP metadata cannot be decoded or is not an XMP packet with rdf:RDF, so it cannot be merged."));
            return;
        }

        foreach (var ns in XmpPacket.UndefinedNamespaces(merged))
        {
            problems.Add(new PdfProblem(PdfProblemKind.UndefinedMetadataProperty,
                $"The document's XMP metadata has properties in the namespace '{ns}', which no extension schema describes."));
        }
    }
}
