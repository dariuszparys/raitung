using Raitung.Cii;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

/// <summary>Used ToUnicode entries in otherwise readable invoices, including gaps inside values.</summary>
public sealed class PartialPageEvidenceTests
{
    [Theory]
    [InlineData("D83D", 0, true)]      // Lone high surrogate.
    [InlineData("DCDE", 0, true)]      // Lone low surrogate.
    [InlineData("D83DDCDE", 0, false)] // Telephone receiver.
    [InlineData("", 0, false)]         // Deliberately empty mapping.
    [InlineData("D83D", 3, false)]     // Invisible text layer.
    [InlineData("D83D", 7, false)]     // Clip only.
    public void Contact_icon_leaves_complete_matches_intact(string unicode, int mode, bool partial)
    {
        var invoice = TestInvoices.Simple();
        var pdf = Hybrid(invoice, invoice);
        var original = HybridPdf.CheckConsistency(pdf);

        var sample = CarrierFactory.WithMappedGlyph(pdf, unicode: unicode, mode: mode);
        using var document = Blattkern.PdfDocument.Open(sample, TestContext.Current.CancellationToken);
        var page = Assert.Single(document.ReadPageEvidence(TestContext.Current.CancellationToken, allowInvalidToUnicodeText: true));
        Assert.True(page.Error is null, page.ErrorMessage);
        Assert.Equal(partial || mode is 3 or 7, page.HasUnresolvedGlyphs);
        var report = CheckBoth(sample);

        Assert.True(report.IsConsistent);
        Assert.Null(report.NotCheckableReason);
        Assert.Equal(original.Checks, report.Checks);
        Assert.Empty(report.Findings);
        if (partial)
        {
            Assert.Equal([1], report.UnresolvedGlyphPages);
            Assert.Equal(["Page 1 contains visible glyphs without a usable Unicode mapping."], report.Notices);
        }
        else
        {
            Assert.Equal(original, report);
        }
    }

    [Fact]
    public void An_odd_byte_count_is_still_a_page_error_even_when_the_values_are_readable()
    {
        var invoice = TestInvoices.Simple();
        var report = CheckBoth(CarrierFactory.WithMappedGlyph(Hybrid(invoice, invoice), unicode: "D8"));

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.PageNotReadable, report.NotCheckableReason);
        Assert.Empty(report.Checks);
        Assert.Empty(report.UnresolvedGlyphPages);
    }

    [Theory]
    [InlineData("RE-2026-0001")] // Do not infer the digit from the font encoding.
    [InlineData("RE-202-0001")]  // Do not discard it and join the two fragments.
    [InlineData("RE-202")]       // It cannot end a shorter identifier either.
    public void An_unresolved_digit_neither_matches_nor_separates_an_invoice_number(string number)
    {
        var invoice = TestInvoices.Simple() with { Number = number };
        var pdf = Hybrid(invoice, invoice with { Number = "" });
        var report = CheckBoth(CarrierFactory.WithMappedGlyph(pdf, "Invoice RE-202", (byte)'6', "-0001"));

        AssertUnresolved(report, "BT-1");
        var control = CheckBoth(CarrierFactory.WithMappedGlyph(pdf, "Invoice RE-202", (byte)'6', "-0001", "0036"));
        Assert.Equal(number == "RE-2026-0001" ? PdfConsistencyStatus.Consistent : PdfConsistencyStatus.Inconsistent, control.Status);
        Assert.Empty(control.UnresolvedGlyphPages);
    }

    [Theory]
    [InlineData("IBAN DE02 120", true)]
    [InlineData("IBAN DE02 1203", false)]
    public void A_gap_inside_a_grouped_iban_on_page_two_cannot_be_filled_or_skipped(string before, bool matchingDigit)
    {
        var invoice = TestInvoices.Simple();
        var pdf = Hybrid(invoice, invoice with { PaymentInstructions = null }, new CarrierLayout { TotalsPage = 2 });
        var broken = CarrierFactory.WithMappedGlyph(pdf, before, (byte)'3', " 0000 0000 2020 51", page: 2);

        var report = CheckBoth(broken);

        AssertUnresolved(report, "BT-84", page: 2);
        Assert.Equal(1, report.Checks.Single(c => c.Term == "BT-1").Page);
        Assert.Equal(2, report.Checks.Single(c => c.Term == "BT-112").Page);
        var control = CarrierFactory.WithMappedGlyph(pdf, before, (byte)'3', " 0000 0000 2020 51", "0033", page: 2);
        Assert.Equal(matchingDigit ? PdfConsistencyStatus.Consistent : PdfConsistencyStatus.Inconsistent, CheckBoth(control).Status);
    }

    [Fact]
    public void A_readable_different_iban_is_reported_but_the_expected_one_may_also_be_present()
    {
        const string other = "DE89370400440532013000";
        var invoice = TestInvoices.Simple();
        var printed = invoice with
        {
            PaymentInstructions = invoice.PaymentInstructions! with { CreditTransfers = [new CreditTransfer { Iban = other }] },
        };
        var pdf = Hybrid(invoice, printed, new CarrierLayout { TotalsPage = 2 });
        var complete = CheckBoth(pdf);
        Assert.Equal(PdfConsistencyStatus.Inconsistent, complete.Status);

        var report = CheckBoth(CarrierFactory.WithMappedGlyph(pdf));

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Equal(complete.Checks, report.Checks);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(PdfConsistencyOutcome.Mismatch, finding.Outcome);
        Assert.Equal("PDF-BT-84-MISMATCH", finding.Id);
        Assert.Equal(other, finding.PdfValue);
        Assert.Equal(2, finding.Page);
        Assert.Contains("The readable text cannot establish whether the PDF shows BT-84.", report.Notices);
    }

    [Fact]
    public void A_readable_repetition_on_another_page_can_establish_the_value()
    {
        var invoice = TestInvoices.Simple();
        var pdf = Hybrid(invoice, invoice with { Number = "" }, new CarrierLayout { TotalsPage = 2 });
        var broken = CarrierFactory.WithMappedGlyph(pdf, "Invoice RE-202", (byte)'6', "-0001");
        var repeated = CarrierFactory.WithMappedGlyph(broken, "Reference RE-202", (byte)'6', "-0001", "0036", page: 2);

        var report = CheckBoth(repeated);

        Assert.True(report.IsConsistent);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Equal(2, report.Checks.Single(c => c.Term == "BT-1").Page);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void An_unconfirmed_information_field_is_not_reported_as_absent()
    {
        var invoice = TestInvoices.Simple();
        var pdf = Hybrid(invoice, invoice with { PaymentDueDate = null });
        var report = CheckBoth(CarrierFactory.WithMappedGlyph(pdf, "Due 02.01.202", (byte)'7'));

        Assert.True(report.IsConsistent);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(IssueSeverity.Information, finding.Severity);
        Assert.Equal(PdfConsistencyOutcome.Unresolved, finding.Outcome);
        Assert.Equal("PDF-BT-9-UNRESOLVED", finding.Id);
        Assert.Equal([1], report.UnresolvedGlyphPages);
    }

    [Fact]
    public void Image_only_pages_and_unresolved_glyphs_are_reported_together_in_page_order()
    {
        var invoice = TestInvoices.Simple();
        var pdf = Hybrid(invoice, invoice with { Number = "" }, new CarrierLayout { TotalsPage = 2, ScannedLastPage = true });
        var second = CarrierFactory.WithMappedGlyph(pdf, page: 2);
        var report = CheckBoth(CarrierFactory.WithMappedGlyph(second));

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, report.NotCheckableReason);
        Assert.Equal([1, 2], report.UnresolvedGlyphPages);
        Assert.Equal(PdfConsistencyOutcome.Unresolved, Assert.Single(report.Findings).Outcome);
        Assert.Contains("page 3 shows images and no text", report.Notices[0], StringComparison.Ordinal);
        Assert.Equal("Pages 1 and 2 contain visible glyphs without a usable Unicode mapping.", report.Notices[1]);
    }

    private static void AssertUnresolved(PdfConsistencyReport report, string term, int page = 1)
    {
        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Equal([page], report.UnresolvedGlyphPages);
        var check = Assert.Single(report.Findings);
        Assert.Equal(term, check.Term);
        Assert.Equal(PdfConsistencyOutcome.Unresolved, check.Outcome);
        Assert.Equal($"PDF-{term}-UNRESOLVED", check.Id);
        Assert.Null(check.PdfValue);
        Assert.Null(check.Page);
        Assert.Contains($"The readable text cannot establish whether the PDF shows {term}.", report.Notices);
    }

    private static byte[] Hybrid(Invoice invoice, Invoice printed, CarrierLayout? layout = null) =>
        HybridPdf.Create(InvoiceCarrier.Render(printed, CarrierStyle.German, layout), CiiWriter.ToBytes(invoice),
            new HybridPdfOptions { Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero) });

    private static PdfConsistencyReport CheckBoth(byte[] pdf)
    {
        var report = HybridPdf.CheckConsistency(pdf);
        var selected = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Equal("factur-x.xml", selected.AttachmentName);
        Assert.Equal(report, selected.Report);
        return report;
    }
}
