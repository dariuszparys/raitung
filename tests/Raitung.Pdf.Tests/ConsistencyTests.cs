using System.Text;
using Raitung.Cii;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Raitung.Pdf.Tests;

/// <summary>
/// The test corpus of the consistency check (technical spec on #10, "Test corpus"): one test per row. "Printed" is the
/// invoice the carrier is rendered from; the embedded XML is always the unchanged invoice.
/// </summary>
public sealed class ConsistencyTests
{
    private static readonly HybridPdfOptions s_options = new() { Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero) };

    public static TheoryData<string, CarrierStyle> GeneratedInvoices
    {
        get
        {
            var data = new TheoryData<string, CarrierStyle>();
            foreach (var name in TestInvoices.Generated.Keys.Concat(XRechnungInvoices.Generated.Keys))
            {
                data.Add(name, CarrierStyle.German);
                data.Add(name, CarrierStyle.English);
            }

            return data;
        }
    }

    public static TheoryData<CarrierStyle> Styles => [CarrierStyle.German, CarrierStyle.English];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Null_page_properties_keep_inherited_invoice_text_and_bounds(bool indirect)
    {
        var invoice = TestInvoices.Simple();
        var hybrid = HybridPdf.Create(InvoiceCarrier.Render(invoice, CarrierStyle.German), invoice, s_options);
        var expected = HybridPdf.CheckConsistency(hybrid);
        Assert.True(expected.IsConsistent);
        Assert.Equal(ExpectedTerms(invoice), expected.Checks.Select(x => x.Term));

        // Exercise reading an existing invoice. PDF/A has separate restrictions on inherited named resources.
        var inherited = CarrierPatch.Apply(hybrid, patch => patch.InheritPageProperties(indirect, inheritResources: true));

        Assert.Equal(CiiWriter.ToBytes(invoice), HybridPdf.Extract(inherited)!.Xml.ToArray());
        Assert.Equal(expected, HybridPdf.CheckConsistency(inherited));

        // Losing either non-default value would produce a false match on the visible, horizontal control.
        var turned = CarrierPatch.Apply(hybrid, patch => patch.InheritPageProperties(indirect, rotation: 90));
        var clipped = CarrierPatch.Apply(hybrid, patch => patch.InheritPageProperties(indirect, clip: true));
        foreach (var pdf in new[] { turned, clipped })
        {
            AssertNotCheckable(HybridPdf.CheckConsistency(pdf), PdfConsistencyNotCheckableReason.NoText,
                "The PDF shows 0 visible letters; at least 20 are needed for a comparison.");
        }
    }

    [Theory]
    [InlineData("rotation")]
    [InlineData("real")]
    [InlineData("resources")]
    [InlineData("stream")]
    public void Malformed_page_evidence_cannot_produce_a_partial_match(string property)
    {
        var invoice = TestInvoices.Simple();
        var original = HybridPdf.Create(InvoiceCarrier.Render(invoice, CarrierStyle.German), invoice, s_options);
        byte[] WithInvalidDefault(bool useOverride) => CarrierPatch.Apply(original, patch =>
        {
            var leaf = patch.FirstPage();
            var page = (DictionaryToken)patch.Get(leaf)!;
            var parent = ((IndirectReferenceToken)page.Data["Parent"]).Data;
            var pages = (DictionaryToken)patch.Get(parent)!;
            // A stream header with a usable font dictionary must never supply page resources.
            var invalid = property switch
            {
                "rotation" => pages.With("Rotate", NameToken.Create("Wrong")),
                "real" => pages.With("Rotate", new NumericToken(0.5)),
                "resources" => pages.With("Resources", new NumericToken(42)),
                _ => pages.With("Resources", patch.Builder.AddObject(new StreamToken((DictionaryToken)page.Data["Resources"], Array.Empty<byte>()))),
            };
            patch.Builder.ReplaceObject(parent, invalid);
            var rotation = property is "rotation" or "real";
            IToken local = rotation ? new NumericToken(0) : page.Data["Resources"];
            patch.Builder.ReplaceObject(leaf, page.With(rotation ? "Rotate" : "Resources", useOverride ? local : NullToken.Instance));
        });

        var malformed = WithInvalidDefault(useOverride: false);
        if (property == "real")
        {
            // A real zero is still not an integer. Preserve offsets and the real token's lexical form.
            var start = malformed.AsSpan().LastIndexOf("/Rotate 0.5"u8);
            Assert.True(start >= 0);
            "/Rotate 0.0"u8.CopyTo(malformed.AsSpan(start));
        }

        var report = HybridPdf.CheckConsistency(malformed);
        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.PageNotReadable, "Page 1 could not be read.");
        Assert.Empty(report.Findings);
        Assert.Equal(CiiWriter.ToBytes(invoice), HybridPdf.Extract(malformed)!.Xml.ToArray());

        // A valid page override takes precedence over a malformed default.
        Assert.Equal(HybridPdf.CheckConsistency(original), HybridPdf.CheckConsistency(WithInvalidDefault(useOverride: true)));
    }

    [Fact]
    public void An_unpaired_surrogate_allows_comparison_but_cannot_establish_missing_values()
    {
        var carrier = CarrierFactory.WithOneGlyph("WinAnsiEncoding", 65, new NumericToken(677), unicode: "D83D");
        var invoice = TestInvoices.Simple();
        var hybrid = Hybrid(carrier, invoice, checkCarrier: false);
        Assert.Equal(CiiWriter.ToBytes(invoice), HybridPdf.Extract(hybrid)!.Xml.ToArray());
        var report = HybridPdf.CheckConsistency(hybrid);
        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Equal(PdfConsistencyOutcome.Unresolved, Term(report, "BT-1").Outcome);
        Assert.DoesNotContain(report.Checks, check => check.Outcome == PdfConsistencyOutcome.NotFound);
    }

    [Fact]
    public void A_malformed_blank_sibling_blocks_a_positive_invoice_match()
    {
        var invoice = TestInvoices.Simple();
        var original = HybridPdf.Create(InvoiceCarrier.Render(invoice, CarrierStyle.German), invoice, s_options);
        var hybrid = CarrierPatch.Apply(original, patch =>
        {
            var leaf = patch.FirstPage();
            var page = (DictionaryToken)patch.Get(leaf)!;
            var parent = (IndirectReferenceToken)page.Data["Parent"];
            var pages = (DictionaryToken)patch.Get(parent.Data)!;
            var blank = patch.Builder.AddObject(DictionaryToken.Empty.With("Type", NameToken.Page)
                .With("Parent", parent).With("MediaBox", page.Data["MediaBox"]).With("Resources", new NumericToken(42)));
            patch.Builder.ReplaceObject(parent.Data, pages.With("Count", new NumericToken(2))
                .With("Kids", new ArrayToken([new IndirectReferenceToken(leaf), blank])));
        });

        Assert.True(HybridPdf.CheckConsistency(original).IsConsistent);
        AssertNotCheckable(HybridPdf.CheckConsistency(hybrid), PdfConsistencyNotCheckableReason.PageNotReadable,
            "Page 2 could not be read.");
    }

    [Theory]
    [MemberData(nameof(GeneratedInvoices))]
    public void Rendered_invoice_is_consistent(string name, CarrierStyle style)
    {
        var invoice = TestInvoices.Generated.TryGetValue(name, out var create) ? create() : XRechnungInvoices.Generated[name]();

        var report = Check(InvoiceCarrier.Render(invoice, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Null(report.NotCheckableReason);
        Assert.All(report.Checks, check => Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome));
        Assert.Empty(report.Findings);
        Assert.Empty(report.Notices);
        Assert.Equal(ExpectedTerms(invoice), report.Checks.Select(x => x.Term));
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Minimum_invoice_has_no_checks_for_missing_fields(CarrierStyle style)
    {
        var invoice = TestInvoices.Minimum();

        var report = Check(InvoiceCarrier.Render(invoice, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(["BT-1", "BT-2", "BT-31", "BT-109", "BT-110", "BT-112"], report.Checks.Select(x => x.Term));
        Assert.All(report.Checks, check => Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome));
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Wrong_gross_total_is_not_found(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(WithGross(invoice, 1109.00m), style), invoice);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(
            new PdfConsistencyCheck
            {
                Term = "BT-112",
                Name = "Invoice total amount with VAT",
                Outcome = PdfConsistencyOutcome.NotFound,
                Severity = IssueSeverity.Warning,
                XmlValue = "1190.00",
                Id = "PDF-BT-112-NOTFOUND",
                Message = "BT-112: the PDF does not show the invoice total amount with VAT 1190.00 of the invoice XML.",
            },
            finding);
        Assert.Empty(report.Notices);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Gross_total_inside_a_longer_number_is_not_found(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(WithGross(invoice, 11190.00m), style), invoice);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-112").Outcome);
        Assert.Equal(["BT-112"], report.Findings.Select(x => x.Term));
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Wrong_iban_is_a_mismatch(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();
        var printed = invoice with
        {
            PaymentInstructions = invoice.PaymentInstructions! with { CreditTransfers = [new CreditTransfer { Iban = "DE89370400440532013000" }] },
        };

        var report = Check(InvoiceCarrier.Render(printed, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(
            new PdfConsistencyCheck
            {
                Term = "BT-84",
                Name = "Payment account identifier",
                Outcome = PdfConsistencyOutcome.Mismatch,
                Severity = IssueSeverity.Warning,
                XmlValue = "DE02120300000000202051",
                Id = "PDF-BT-84-MISMATCH",
                Message = "BT-84: the PDF shows the IBAN DE89370400440532013000 on page 1; the invoice XML has DE02120300000000202051.",
                PdfValue = "DE89370400440532013000",
                Page = 1,
            },
            finding);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Second_iban_beside_the_right_one_is_no_finding(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();
        var printed = invoice with
        {
            PaymentInstructions = invoice.PaymentInstructions! with
            {
                CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }, new CreditTransfer { Iban = "DE89370400440532013000" }],
            },
        };

        var report = Check(InvoiceCarrier.Render(printed, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(PdfConsistencyOutcome.Found, Term(report, "BT-84").Outcome);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Wrong_seller_vat_id_is_a_mismatch(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();
        var printed = invoice with { Seller = invoice.Seller with { VatIdentifier = "DE987654321" } };

        var report = Check(InvoiceCarrier.Render(printed, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal("BT-31", finding.Term);
        Assert.Equal(PdfConsistencyOutcome.Mismatch, finding.Outcome);
        Assert.Equal("DE987654321", finding.PdfValue);
        Assert.Equal(1, finding.Page);
        Assert.Equal("PDF-BT-31-MISMATCH", finding.Id);
        Assert.Equal("BT-31: the PDF shows the VAT identifier DE987654321 on page 1; the invoice XML has DE123456789.", finding.Message);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Wrong_invoice_number_is_not_found(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(invoice with { Number = "RE-2026-0002" }, style), invoice);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal("BT-1", finding.Term);
        Assert.Equal(PdfConsistencyOutcome.NotFound, finding.Outcome);
        Assert.Equal("PDF-BT-1-NOTFOUND", finding.Id);
    }

    [Theory]
    [InlineData(70, 680, PdfConsistencyOutcome.Found)]
    [InlineData(70, 600, PdfConsistencyOutcome.NotFound)]
    [InlineData(330, 680, PdfConsistencyOutcome.NotFound)]
    public void Adjacent_invoice_number_fragments_need_overlapping_columns_and_nearby_baselines(
        double secondX, double secondY, PdfConsistencyOutcome expected)
    {
        var invoice = TestInvoices.Simple() with { Number = "ORDER-Q7-4815" };
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Document: ORDER-Q7-", 10, new PdfPoint(60, 700), font);
        page.AddText("4815 (customer copy)", 10, new PdfPoint(secondX, secondY), font);

        // The standard font makes the glyph positions independent of the renderer's bundled font and layout.
        var report = Check(builder.Build(), invoice, checkCarrier: false);
        var number = Term(report, "BT-1");
        Assert.Equal(expected, number.Outcome);
        Assert.Equal(expected == PdfConsistencyOutcome.Found ? 1 : (int?)null, number.Page);
    }

    [Theory]
    [InlineData(300, 60, PdfConsistencyOutcome.NotFound)]
    [InlineData(82, 60, PdfConsistencyOutcome.NotFound)]
    [InlineData(300, 300, PdfConsistencyOutcome.Found)]
    public void Other_table_cells_do_not_extend_the_column_of_a_wrapped_invoice_number(
        double prefixX, double continuationX, PdfConsistencyOutcome expected)
    {
        var invoice = TestInvoices.Simple() with { Number = "INV-123" };
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        // The three digits are 16.68 pt wide. At x=82 the gap between the cells is only 5.32 pt.
        page.AddText("999", 10, new PdfPoint(60, 700), font);
        page.AddText("INV-", 10, new PdfPoint(prefixX, 700), font);
        page.AddText("123", 10, new PdfPoint(continuationX, 685), font);
        page.AddText("Customer reference", 10, new PdfPoint(continuationX + 22, 685), font);

        var report = Check(builder.Build(), invoice, checkCarrier: false);

        Assert.Equal(expected, Term(report, "BT-1").Outcome);
    }

    [Fact]
    public void Spaces_used_to_pad_table_cells_do_not_extend_a_wrapped_invoice_number()
    {
        var invoice = TestInvoices.Simple() with { Number = "INV-123" };
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("999             INV-", 10, new PdfPoint(60, 700), font);
        page.AddText("123             Customer reference", 10, new PdfPoint(60, 685), font);

        var report = Check(builder.Build(), invoice, checkCarrier: false);

        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-1").Outcome);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Value_on_a_later_page_reports_that_page(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(invoice, style, new CarrierLayout { TotalsPage = 3 }), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(1, Term(report, "BT-1").Page);
        Assert.Equal(3, Term(report, "BT-112").Page);
        Assert.Equal(3, Term(report, "BT-84").Page);

        // BT-109 is not asserted on page 3: the line's net amount on page 1 equals it, and a value is found anywhere.
        Assert.Equal(1, Term(report, "BT-109").Page);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Wrong_gross_total_of_a_non_eur_invoice_is_information(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple() with { CurrencyCode = "USD" };

        var report = Check(InvoiceCarrier.Render(WithGross(invoice, 1109.00m), style), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal("BT-112", finding.Term);
        Assert.Equal(PdfConsistencyOutcome.NotFound, finding.Outcome);
        Assert.Equal(IssueSeverity.Information, finding.Severity);
        Assert.Equal("PDF-BT-112-NOTFOUND", finding.Id);
    }

    [Fact]
    public void Existing_carrier_disagrees_with_its_invoice()
    {
        var report = Check(CarrierFactory.Simple(), TestInvoices.Simple());

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        Assert.Equal(["BT-1", "BT-2", "BT-9", "BT-31", "BT-84", "BT-109", "BT-110", "BT-112"], report.Checks.Select(x => x.Term));
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-1").Outcome);
        Assert.Equal(PdfConsistencyOutcome.Found, Term(report, "BT-31").Outcome);
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-84").Outcome);
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-112").Outcome);
        Assert.All(["BT-2", "BT-9", "BT-109", "BT-110"], term => Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, term).Outcome));
    }

    [Fact]
    public void Pdf_without_attachment_is_not_checkable()
    {
        var report = HybridPdf.CheckConsistency(CarrierFactory.Simple());

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.NoInvoice, "The PDF has no invoice attachment.");
    }

    [Fact]
    public void Attachment_that_is_not_cii_is_not_checkable()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
            patch.Builder.AddEmbeddedFile(
                "xrechnung.xml",
                Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>"),
                new EmbeddedFileOptions { MimeType = "text/xml", ModifiedDate = s_options.Timestamp!.Value }));

        var report = HybridPdf.CheckConsistency(pdf);

        Assert.Equal(PdfConsistencyNotCheckableReason.InvoiceNotReadable, report.NotCheckableReason);
        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Empty(report.Checks);
        var notice = Assert.Single(report.Notices);
        Assert.StartsWith("The attachment xrechnung.xml cannot be read as a CII invoice: ", notice, StringComparison.Ordinal);
    }

    [Fact]
    public void Image_only_pdf_is_not_checkable()
    {
        var report = Check(CarrierFactory.ImageOnly(), TestInvoices.Simple(), checkCarrier: false);

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.NoText, "The PDF shows 0 visible letters; at least 20 are needed for a comparison.");
    }

    [Fact]
    public void Image_only_pdf_without_attachment_reports_no_invoice()
    {
        var report = HybridPdf.CheckConsistency(CarrierFactory.ImageOnly());

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.NoInvoice, "The PDF has no invoice attachment.");
    }

    [Fact]
    public void Invisible_text_is_not_checkable()
    {
        var invoice = TestInvoices.Simple();
        var carrier = CarrierFactory.InvisibleText(InvoiceCarrier.Render(invoice, CarrierStyle.German));

        var report = Check(carrier, invoice, checkCarrier: false);

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.NoText, "The PDF shows 0 visible letters; at least 20 are needed for a comparison.");
    }

    [Fact]
    public void Text_without_unicode_mapping_is_not_checkable()
    {
        var report = Check(CarrierFactory.WithoutUnicodeMapping(CarrierFactory.Simple()), TestInvoices.Simple(), checkCarrier: false);

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Empty(report.Checks);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Contains("Page 1 contains visible glyphs without a usable Unicode mapping.", report.Notices);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Rendered_invoice_without_unicode_mapping_is_not_checkable(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();
        var carrier = CarrierFactory.WithoutUnicodeMapping(InvoiceCarrier.Render(invoice, style));

        var report = Check(carrier, invoice, checkCarrier: false);

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Contains("Page 1 contains visible glyphs without a usable Unicode mapping.", report.Notices);
    }

    [Theory]
    [InlineData("MIN-1X")]
    [InlineData("MIN-1")]
    public void One_unmapped_visible_glyph_hides_the_invoice_number_or_its_boundary(string xmlNumber)
    {
        var invoice = TestInvoices.Minimum() with { Number = xmlNumber };
        var carrier = CarrierFactory.InvoiceWithItalicSuffix(repeatNumber: false);
        var mapped = Check(carrier, invoice);
        Assert.Equal(xmlNumber == "MIN-1X" ? PdfConsistencyStatus.Consistent : PdfConsistencyStatus.Inconsistent, mapped.Status);

        var report = Check(CarrierFactory.WithoutUnicodeMapping(carrier, "Italic"), invoice);

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.UnreliableText, report.NotCheckableReason);
        Assert.Equal(PdfConsistencyOutcome.Unresolved, Term(report, "BT-1").Outcome);
        Assert.Contains("The readable text cannot establish whether the PDF shows BT-1.", report.Notices);
        Assert.Equal([1], report.UnresolvedGlyphPages);
    }

    [Fact]
    public void A_second_mapped_printing_establishes_the_invoice_number()
    {
        var invoice = TestInvoices.Minimum() with { Number = "MIN-1X" };
        var carrier = CarrierFactory.InvoiceWithItalicSuffix(repeatNumber: true);

        var report = Check(CarrierFactory.WithoutUnicodeMapping(carrier, "Italic"), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Empty(report.Findings);
        Assert.Equal([1], report.UnresolvedGlyphPages);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Missing_value_with_a_scanned_page_is_not_checkable(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(WithGross(invoice, 1109.00m), style, new CarrierLayout { ScannedLastPage = true }), invoice);

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, report.NotCheckableReason);
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-112").Outcome);
        Assert.Equal(["BT-112"], report.Findings.Select(x => x.Term));
        Assert.Equal(["The BT-112 value of the invoice XML was not found, and page 2 shows images and no text, where it may stand."], report.Notices);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Scanned_page_without_missing_value_is_consistent(CarrierStyle style)
    {
        var invoice = TestInvoices.Simple();

        var report = Check(InvoiceCarrier.Render(invoice, style, new CarrierLayout { ScannedLastPage = true }), invoice);

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Empty(report.Findings);
        Assert.Equal(["Page 2 shows images and no text; it was not compared."], report.Notices);
    }

    [Fact]
    public void Bytes_that_are_not_a_pdf_throw()
    {
        var bytes = "not a PDF"u8.ToArray();

        Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistency(bytes));
        Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistency(new MemoryStream(bytes)));
    }

    [Fact]
    public void Pdf_that_needs_a_password_throws()
    {
        var pdf = CarrierFactory.Encrypt(Hybrid(CarrierFactory.Simple(), TestInvoices.Simple()), userPassword: "secret");

        var exception = Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistency(pdf));
        Assert.Equal(PdfProblemKind.Encrypted, Assert.Single(exception.Problems).Kind);
    }

    [Fact]
    public void Encrypted_pdf_with_an_empty_password_is_checked()
    {
        var invoice = TestInvoices.Simple();
        var pdf = CarrierFactory.Encrypt(Hybrid(InvoiceCarrier.Render(invoice, CarrierStyle.German), invoice), userPassword: string.Empty);

        Assert.Equal(PdfConsistencyStatus.Consistent, HybridPdf.CheckConsistency(pdf).Status);
    }

    [Fact]
    public void Null_argument_throws()
    {
        Assert.Throws<ArgumentNullException>(() => HybridPdf.CheckConsistency((byte[])null!));
        Assert.Throws<ArgumentNullException>(() => HybridPdf.CheckConsistency((Stream)null!));
    }

    [Fact]
    public void Stream_overload_gives_the_same_report()
    {
        var pdf = Hybrid(CarrierFactory.Simple(), TestInvoices.Simple());

        Assert.Equal(HybridPdf.CheckConsistency(pdf), HybridPdf.CheckConsistency(new MemoryStream(pdf)));
    }

    [Fact]
    public void Same_input_gives_an_equal_report()
    {
        var invoice = TestInvoices.Simple();
        var printed = invoice with
        {
            PaymentInstructions = invoice.PaymentInstructions! with { CreditTransfers = [new CreditTransfer { Iban = "DE89370400440532013000" }] },
        };
        var pdf = Hybrid(InvoiceCarrier.Render(printed, CarrierStyle.German), invoice);

        var first = HybridPdf.CheckConsistency(pdf);
        var second = HybridPdf.CheckConsistency(pdf);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    private static PdfConsistencyReport Check(byte[] carrier, Invoice embedded, bool checkCarrier = true)
        => HybridPdf.CheckConsistency(Hybrid(carrier, embedded, checkCarrier));

    private static byte[] Hybrid(byte[] carrier, Invoice embedded, bool checkCarrier = true)
        => HybridPdf.CreateCore(carrier, CiiWriter.ToBytes(embedded), s_options, checkCarrier);

    private static Invoice WithGross(Invoice invoice, decimal gross)
        => invoice with { Totals = invoice.Totals with { TaxInclusiveTotal = gross, AmountDue = gross } };

    /// <summary>The terms of the fields the invoice has, in report order.</summary>
    private static List<string> ExpectedTerms(Invoice invoice)
    {
        var totals = invoice.Totals;
        (string Term, bool Present)[] fields =
        [
            ("BT-1", true),
            ("BT-2", true),
            ("BT-9", invoice.PaymentDueDate is not null),
            ("BT-31", invoice.Seller.VatIdentifier is not null),
            ("BT-48", invoice.Buyer.VatIdentifier is not null),
            ("BT-84", invoice.PaymentInstructions?.CreditTransfers.Any(x => x.Iban is not null) == true),
            ("BT-109", true),
            ("BT-110", totals.VatTotal is not null),
            ("BT-112", true),
            ("BT-115", totals.AmountDue != totals.TaxInclusiveTotal),
        ];
        return [.. fields.Where(x => x.Present).Select(x => x.Term)];
    }

    private static PdfConsistencyCheck Term(PdfConsistencyReport report, string term) => report.Checks.Single(x => x.Term == term);

    private static void AssertNotCheckable(PdfConsistencyReport report, PdfConsistencyNotCheckableReason reason, string notice)
    {
        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(reason, report.NotCheckableReason);
        Assert.False(report.IsConsistent);
        Assert.Empty(report.Checks);
        Assert.Equal([notice], report.Notices);
    }
}
