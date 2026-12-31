using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Raitung.Pdf.Internal;

/// <summary>
/// Compares the visible text of a hybrid PDF with its embedded invoice: which fields are compared, their tier, the
/// outcomes, the status rule and the sentences of the report. The text comes from <see cref="PageTextReader"/>, the
/// matching from <see cref="ValueSearch"/>.
/// </summary>
internal static class ConsistencyCheck
{
    private const string Bt31 = "BT-31";
    private const string Bt84 = "BT-84";

    /// <summary>
    /// Checks the invoice attachment, then the text. The invoice reasons come first: without an invoice the PDF is not
    /// a hybrid invoice, whatever its text, and the text is not read.
    /// </summary>
    public static PdfConsistencyReport Run(EmbeddedInvoice? embedded, Func<DocumentText> readText)
    {
        ArgumentNullException.ThrowIfNull(readText);
        if (embedded is null)
        {
            return NotCheckable(PdfConsistencyNotCheckableReason.NoInvoice, "The PDF has no invoice attachment.");
        }

        Invoice invoice;
        try
        {
            invoice = embedded.ReadInvoice();
        }
        catch (InvoiceReadException exception)
        {
            return NotCheckable(
                PdfConsistencyNotCheckableReason.InvoiceNotReadable,
                $"The attachment {embedded.FileName} cannot be read as a CII invoice: {exception.Message}");
        }

        return Check(invoice, readText());
    }

    /// <summary>Compares a readable invoice with the text of the document.</summary>
    public static PdfConsistencyReport Check(Invoice invoice, DocumentText text)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(text);

        var report = CheckText(invoice, text);
        var pages = text.UnresolvedGlyphPages;
        if (pages.Count == 0)
        {
            return report;
        }

        var notice = $"{Capitalize(PagesPhrase(pages))} {(pages.Count == 1 ? "contains" : "contain")} visible glyphs without a usable Unicode mapping.";
        return report with
        {
            UnresolvedGlyphPages = pages,
            Notices = [.. report.Notices, notice],
        };
    }

    private static PdfConsistencyReport CheckText(Invoice invoice, DocumentText text)
    {
        switch (text.Readability)
        {
            case TextReadability.NotPermitted:
                return NotCheckable(
                    PdfConsistencyNotCheckableReason.TextExtractionNotPermitted,
                    "The PDF does not permit copying its text.");
            case TextReadability.PageNotReadable:
                return NotCheckable(
                    PdfConsistencyNotCheckableReason.PageNotReadable,
                    $"{Capitalize(PagesPhrase(text.UnreadablePages))} could not be read.");
            case TextReadability.NoText:
                return NotCheckable(
                    PdfConsistencyNotCheckableReason.NoText,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The PDF shows {text.VisibleLetters} visible {(text.VisibleLetters == 1 ? "letter" : "letters")}; at least {PageTextReader.MinimumVisibleLetters} are needed for a comparison."));
            case TextReadability.UnreliableText:
                return NotCheckable(
                    PdfConsistencyNotCheckableReason.UnreliableText,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{text.Pages.Sum(x => x.UnreliableLetters)} of the {text.VisibleLetters} visible letters cannot be trusted, more than {PageTextReader.UnreliableLetterPercent} %; the fonts may have no Unicode mapping."));
            case TextReadability.Readable:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(text), text.Readability, "Unknown readability.");
        }

        var checks = Compare(invoice, text);
        var missing = checks
            .Where(x => x.Severity == IssueSeverity.Warning && x.Outcome != PdfConsistencyOutcome.Found)
            .Select(x => x.Term)
            .ToList();
        var imageOnly = text.ImageOnlyPages;

        // The value may stand on a page whose text cannot be read; the comparison has run, so its checks are kept.
        if (imageOnly.Count > 0 && missing.Count > 0)
        {
            return new PdfConsistencyReport
            {
                Status = PdfConsistencyStatus.NotCheckable,
                NotCheckableReason = PdfConsistencyNotCheckableReason.NoText,
                Checks = checks,
                Notices =
                [
                    $"The {Join(missing)} {(missing.Count == 1 ? "value" : "values")} of the invoice XML {(missing.Count == 1 ? "was" : "were")} not found, and {PagesPhrase(imageOnly)} {(imageOnly.Count == 1 ? "shows" : "show")} images and no text, where {(missing.Count == 1 ? "it" : "they")} may stand.",
                ],
            };
        }

        if (missing.Count > 0 && text.UnresolvedGlyphPages.Count > 0)
        {
            // A different, fully readable IBAN or VAT identifier is useful evidence, but the expected value
            // could still occur in the unresolved text. Retain the comparison without ruling it out.
            return new PdfConsistencyReport
            {
                Status = PdfConsistencyStatus.NotCheckable,
                NotCheckableReason = PdfConsistencyNotCheckableReason.UnreliableText,
                Checks = checks,
                Notices = [$"The readable text cannot establish whether the PDF shows {Join(missing)}."],
            };
        }

        return new PdfConsistencyReport
        {
            Status = missing.Count > 0 ? PdfConsistencyStatus.Inconsistent : PdfConsistencyStatus.Consistent,
            Checks = checks,
            Notices = imageOnly.Count == 0
                ? []
                : [$"{Capitalize(PagesPhrase(imageOnly))} {(imageOnly.Count == 1 ? "shows" : "show")} images and no text; {(imageOnly.Count == 1 ? "it was" : "they were")} not compared."],
        };
    }

    /// <summary>Compares every field the invoice has, in report order.</summary>
    internal static ValueList<PdfConsistencyCheck> Compare(Invoice invoice, DocumentText text)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(text);

        var checks = new List<PdfConsistencyCheck>();
        var totals = invoice.Totals;

        if (HasText(invoice.Number))
        {
            var matches = ValueSearch.IdentifierMatcher(invoice.Number);
            checks.Add(Search(text, "BT-1", "Invoice number", "invoice number", IssueSeverity.Warning, invoice.Number,
                page => matches(page.TextForInvoiceNumber())));
        }

        checks.Add(SearchDate(text, "BT-2", "Invoice issue date", "invoice issue date", invoice.IssueDate));
        if (invoice.PaymentDueDate is { } due)
        {
            checks.Add(SearchDate(text, "BT-9", "Payment due date", "payment due date", due));
        }

        var sellerVat = invoice.Seller.VatIdentifier;
        if (HasText(sellerVat))
        {
            string?[] own = [sellerVat, invoice.Buyer.VatIdentifier, invoice.TaxRepresentative?.VatIdentifier];
            var check = Search(text, Bt31, "Seller VAT identifier", "seller VAT identifier", IssueSeverity.Warning, sellerVat,
                page => page.Lines.Any(line => ValueSearch.ContainsVatId(line, sellerVat)));
            checks.Add(check.Outcome == PdfConsistencyOutcome.Found
                ? check
                : WithMismatch(check, text, "VAT identifier", line => ValueSearch.VatIdCandidates(line, sellerVat), Compact(own, " .")));
        }

        var buyerVat = invoice.Buyer.VatIdentifier;
        if (HasText(buyerVat))
        {
            checks.Add(Search(text, "BT-48", "Buyer VAT identifier", "buyer VAT identifier", IssueSeverity.Information, buyerVat,
                page => page.Lines.Any(line => ValueSearch.ContainsVatId(line, buyerVat))));
        }

        var payment = invoice.PaymentInstructions;
        var ibans = payment?.CreditTransfers.Select(x => x.Iban).Where(HasText).Select(x => x!).ToList() ?? [];
        if (ibans.Count > 0)
        {
            var own = ibans.Append(payment!.DirectDebit?.DebitedAccountIdentifier);
            var check = Search(text, Bt84, "Payment account identifier", ibans.Count == 1 ? "IBAN" : "IBANs", IssueSeverity.Warning,
                string.Join(", ", ibans), page => page.Lines.Any(line => ibans.Any(iban => ValueSearch.ContainsIban(line, iban))), several: ibans.Count > 1);
            checks.Add(check.Outcome == PdfConsistencyOutcome.Found
                ? check
                : WithMismatch(check, text, "IBAN", ValueSearch.IbanCandidates, Compact(own, " ")));
        }

        checks.Add(SearchAmount(text, "BT-109", "Invoice total amount without VAT", "invoice total amount without VAT", IssueSeverity.Information, totals.TaxExclusiveTotal));
        if (totals.VatTotal is { } vat)
        {
            checks.Add(SearchAmount(text, "BT-110", "Invoice total VAT amount", "invoice total VAT amount", IssueSeverity.Information, vat));
        }

        var grossSeverity = string.Equals(invoice.CurrencyCode, "EUR", StringComparison.Ordinal) ? IssueSeverity.Warning : IssueSeverity.Information;
        checks.Add(SearchAmount(text, "BT-112", "Invoice total amount with VAT", "invoice total amount with VAT", grossSeverity, totals.TaxInclusiveTotal));
        if (totals.AmountDue != totals.TaxInclusiveTotal)
        {
            checks.Add(SearchAmount(text, "BT-115", "Amount due for payment", "amount due for payment", IssueSeverity.Information, totals.AmountDue));
        }

        return [.. checks];
    }

    private static PdfConsistencyCheck SearchDate(DocumentText text, string term, string name, string noun, DateOnly value)
        => Search(text, term, name, noun, IssueSeverity.Information, value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            page => page.Lines.Any(line => ValueSearch.ContainsDate(line, value)));

    private static PdfConsistencyCheck SearchAmount(DocumentText text, string term, string name, string noun, IssueSeverity severity, decimal value)
        => Search(text, term, name, noun, severity, value.ToString(CultureInfo.InvariantCulture),
            page => page.Lines.Any(line => ValueSearch.ContainsAmount(line, value)));

    /// <summary>Finds the first match. Only a search without unresolved glyphs can establish absence.</summary>
    private static PdfConsistencyCheck Search(
        DocumentText text,
        string term,
        string name,
        string noun,
        IssueSeverity severity,
        string xmlValue,
        Func<PageText, bool> matches,
        bool several = false)
    {
        foreach (var page in text.Pages)
        {
            if (matches(page))
            {
                return new PdfConsistencyCheck
                {
                    Term = term,
                    Name = name,
                    Outcome = PdfConsistencyOutcome.Found,
                    Severity = severity,
                    XmlValue = xmlValue,
                    Page = page.Number,
                };
            }
        }

        var unresolved = text.UnresolvedGlyphPages.Count > 0;
        var message = (unresolved, several) switch
        {
            (true, _) => $"{term}: unresolved glyphs may hide the {noun} {xmlValue} of the invoice XML.",
            (false, true) => $"{term}: the PDF shows none of the {noun} {xmlValue} of the invoice XML.",
            (false, false) => $"{term}: the PDF does not show the {noun} {xmlValue} of the invoice XML.",
        };
        return new PdfConsistencyCheck
        {
            Term = term,
            Name = name,
            Outcome = unresolved ? PdfConsistencyOutcome.Unresolved : PdfConsistencyOutcome.NotFound,
            Severity = severity,
            XmlValue = xmlValue,
            Id = unresolved ? $"PDF-{term}-UNRESOLVED" : $"PDF-{term}-NOTFOUND",
            Message = message,
        };
    }

    /// <summary>
    /// Reports a mismatch when the readable text shows a candidate that is none of the invoice's own values:
    /// the first such candidate, by page, line and position.
    /// </summary>
    private static PdfConsistencyCheck WithMismatch(
        PdfConsistencyCheck check,
        DocumentText text,
        string noun,
        Func<string, IReadOnlyList<TextCandidate>> candidates,
        HashSet<string> own)
    {
        foreach (var page in text.Pages)
        {
            foreach (var line in page.Lines)
            {
                foreach (var candidate in candidates(line))
                {
                    if (!own.Contains(candidate.Value))
                    {
                        return check with
                        {
                            Outcome = PdfConsistencyOutcome.Mismatch,
                            Id = $"PDF-{check.Term}-MISMATCH",
                            Message = string.Create(
                                CultureInfo.InvariantCulture,
                                $"{check.Term}: the PDF shows the {noun} {candidate.Value} on page {page.Number}; the invoice XML has {check.XmlValue}."),
                            PdfValue = candidate.Value,
                            Page = page.Number,
                        };
                    }
                }
            }
        }

        return check;
    }

    /// <summary>The values in upper case without the given separators, as candidates spell them.</summary>
    private static HashSet<string> Compact(IEnumerable<string?> values, string separators)
        => new(
            values.Where(HasText).Select(x => string.Concat(x!.Where(c => !separators.Contains(c, StringComparison.Ordinal))).ToUpperInvariant()),
            StringComparer.Ordinal);

    private static bool HasText([NotNullWhen(true)] string? value) => !string.IsNullOrWhiteSpace(value);

    private static PdfConsistencyReport NotCheckable(PdfConsistencyNotCheckableReason reason, string notice) => new()
    {
        Status = PdfConsistencyStatus.NotCheckable,
        NotCheckableReason = reason,
        Notices = [notice],
    };

    /// <summary>"page 2", "pages 2 and 3", "pages 2, 3 and 5".</summary>
    private static string PagesPhrase(ValueList<int> pages)
        => (pages.Count == 1 ? "page " : "pages ") + Join(pages.Select(x => x.ToString(CultureInfo.InvariantCulture)).ToList());

    private static string Join(List<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}",
    };

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
