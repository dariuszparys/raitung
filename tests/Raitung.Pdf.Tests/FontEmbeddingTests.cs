using System.Buffers.Binary;
using Raitung.Cii;
using Raitung.Pdf.Internal;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

public sealed class FontEmbeddingTests
{
    private static readonly HybridPdfOptions s_options = new()
    {
        FontResolver = CarrierFactory.ResolveLato,
        Timestamp = ConformanceExportTests.Timestamp,
    };

    private static readonly HybridPdfOptions s_scanOptions = new()
    {
        MaximumParsedValues = 600_000,
        Timestamp = ConformanceExportTests.Timestamp,
    };

    [Fact]
    public void Invisible_OCR_stays_searchable_without_embedding_or_resolving_either_font()
    {
        var carrier = CarrierFactory.SearchableScan();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        Assert.Empty(HybridPdf.Check(carrier, s_scanOptions));
        var result = HybridPdf.CreateWithReport(carrier, xml, s_scanOptions);
        Assert.Empty(result.AppliedRepairs);
        Assert.True(result.Pdf.AsSpan().StartsWith(carrier));
        Assert.Equal(xml, HybridPdf.Extract(result.Pdf)!.Xml.ToArray());
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, HybridPdf.CheckConsistency(result.Pdf).NotCheckableReason);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        var page = pdf.GetPage(1, TestContext.Current.CancellationToken);
        Assert.Equal("AA", page.Text);
        Assert.All(page.Letters, letter => Assert.Equal(UglyToad.PdfPig.Core.TextRenderingMode.Neither, letter.RenderingMode));

        // Force a repair pass even though the carrier has no findings.
        var repairs = s_scanOptions with { Repairs = PdfRepairs.Actions, FontResolver = name => throw new InvalidOperationException(name) };
        Assert.Empty(HybridPdf.Check(carrier, repairs));
        Assert.Equal(result.Pdf, HybridPdf.CreateWithReport(carrier, xml, repairs).Pdf);
    }

    [Fact]
    public void Painting_both_scan_fonts_reports_both_missing_programs()
    {
        var carrier = CarrierFactory.SearchableScan(mode: 0);
        var problems = HybridPdf.Check(carrier, s_scanOptions);
        Assert.Equal([PdfProblemKind.FontNotEmbedded, PdfProblemKind.FontNotEmbedded], problems.Select(p => p.Kind));
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_scanOptions));
        Assert.Equal(problems, error.Problems);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(0, true)]
    [InlineData(7, true)]
    public void Painting_or_clipping_after_invisible_text_requires_only_the_reused_font(int mode, bool laterPage)
    {
        var carrier = CarrierFactory.SearchableScan(reuseMode: mode, laterPage: laterPage);
        var problems = HybridPdf.Check(carrier, s_scanOptions);
        Assert.Equal(PdfProblemKind.FontNotEmbedded, Assert.Single(problems).Kind);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_scanOptions));
        Assert.Equal(problems, error.Problems);

        var repair = s_scanOptions with { Repairs = PdfRepairs.EmbedTrueTypeFonts };
        var missing = Assert.Single(HybridPdf.Check(carrier, repair), p => p.Kind == PdfProblemKind.FontUnavailable);
        Assert.Equal("Arial", missing.BaseFont);
        Assert.Equal(laterPage ? 2 : 1, missing.Page);
    }

    [Fact]
    public void A_tiling_pattern_that_paints_with_the_OCR_font_requires_embedding()
    {
        var carrier = CarrierFactory.ScanWithTilingPattern();
        var problems = HybridPdf.Check(carrier, s_scanOptions);
        Assert.Equal(PdfProblemKind.FontNotEmbedded, Assert.Single(problems).Kind);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_scanOptions));
        Assert.Equal(problems, error.Problems);

        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options);
        var repair = Assert.Single(result.AppliedRepairs);
        Assert.Equal(PdfRepairs.EmbedTrueTypeFonts, repair.Kind);
        Assert.Equal(CarrierFactory.LatoName, repair.BaseFont);
        Assert.Equal(1, repair.Page);
        Assert.True(result.Pdf.AsSpan().StartsWith(carrier));
    }

    [Fact]
    public void The_resolver_alone_embeds_the_font_and_preserves_the_printed_invoice_number()
    {
        var carrier = CarrierFactory.UnembeddedTrueType();
        var invoice = TestInvoices.Simple();
        var xml = CiiWriter.ToBytes(invoice);
        Assert.Empty(HybridPdf.Check(carrier, s_options));
        var result = HybridPdf.CreateWithReport(carrier, invoice, s_options);
        var repair = Assert.Single(result.AppliedRepairs);
        Assert.Equal(PdfRepairs.EmbedTrueTypeFonts, repair.Kind);
        Assert.Equal(CarrierFactory.LatoName, repair.BaseFont);
        Assert.Equal(1, repair.Page);
        Assert.Equal(0, repair.Generation);
        Assert.True(repair.ObjectNumber > 0);
        Assert.True(result.Pdf.AsSpan().StartsWith(carrier));
        Assert.Equal(result.Pdf, HybridPdf.Create(carrier, xml, s_options));
        Assert.Equal(xml, HybridPdf.Extract(result.Pdf)!.Xml.ToArray());

        using var before = Blattkern.PdfDocument.Open(carrier, TestContext.Current.CancellationToken);
        using var after = Blattkern.PdfDocument.Open(result.Pdf, TestContext.Current.CancellationToken);
        Assert.Equal(PageTextReader.Read(before), PageTextReader.Read(after));
        var baseline = HybridPdf.CreateCore(carrier, xml, s_options, checkCarrier: false);
        var report = HybridPdf.CheckConsistency(result.Pdf);
        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(HybridPdf.CheckConsistency(baseline), report);
    }

    [Theory]
    [InlineData(PdfProblemKind.FontUnavailable)]
    [InlineData(PdfProblemKind.IncompatibleFontMetrics)]
    [InlineData(PdfProblemKind.IncompatibleFontMapping)]
    [InlineData(PdfProblemKind.UnsupportedFont)]
    public void Check_and_create_identify_the_refused_font_and_the_reason(PdfProblemKind kind)
    {
        string name = kind == PdfProblemKind.IncompatibleFontMapping ? "AnotherFont" : CarrierFactory.LatoName;
        var carrier = CarrierFactory.WithTrueTypeNumber(CarrierFactory.LinkWithPrintFlag(), name,
            zeroWidth: kind == PdfProblemKind.IncompatibleFontMetrics ? 900 : 580);
        var font = CarrierFactory.ResolveLato(CarrierFactory.LatoName)!;
        var options = s_options with
        {
            FontResolver = _ => kind switch
            {
                PdfProblemKind.FontUnavailable => null,
                PdfProblemKind.UnsupportedFont => [],
                _ => font,
            },
        };
        var problems = HybridPdf.Check(carrier, options);
        var refusal = Assert.Single(problems, p => p.Kind == kind);
        Assert.Equal(name, refusal.BaseFont);
        Assert.True(refusal.ObjectNumber > 0);
        Assert.Equal(0, refusal.Generation);
        Assert.Equal(1, refusal.Page);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), options));
        Assert.Equal(problems, error.Problems);
    }

    [Theory]
    [InlineData(0x0002)] // Restricted License Embedding
    [InlineData(0x0200)] // Bitmap embedding only
    public void Forbidden_outline_embedding_identifies_the_font_and_writes_nothing(ushort fsType)
    {
        var carrier = CarrierFactory.UnembeddedTrueType();
        var font = CarrierFactory.ResolveLato(CarrierFactory.LatoName)!;
        SetEmbeddingPermissions(font, fsType);
        var options = s_options with { FontResolver = _ => font };

        var problems = HybridPdf.Check(carrier, options);
        var refusal = Assert.Single(problems, p => p.Kind == PdfProblemKind.FontEmbeddingForbidden);
        Assert.Equal(CarrierFactory.LatoName, refusal.BaseFont);
        Assert.True(refusal.ObjectNumber > 0);
        Assert.Equal(0, refusal.Generation);
        Assert.Equal(1, refusal.Page);
        using var input = new MemoryStream(carrier);
        using var xml = new MemoryStream(CiiWriter.ToBytes(TestInvoices.Simple()));
        using var output = new MemoryStream();
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(input, xml, output, options));
        Assert.Equal(problems, error.Problems);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void MacRoman_currency_with_a_matching_ToUnicode_map_can_be_embedded()
    {
        var carrier = CarrierFactory.WithOneGlyph("MacRomanEncoding", 0xDB, new NumericToken(580), unicode: "00A4");
        Assert.Empty(HybridPdf.Check(carrier, s_options));
        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options);
        Assert.Equal(CarrierFactory.LatoName, Assert.Single(result.AppliedRepairs).BaseFont);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.Contains("¤", pdf.GetPage(1, TestContext.Current.CancellationToken).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ToUnicode_map_cannot_make_an_undefined_MacRoman_byte_embeddable()
    {
        var carrier = CarrierFactory.WithOneGlyph("MacRomanEncoding", 0xBD, new NumericToken(808), unicode: "03A9");
        AssertFontRefusal(carrier, PdfProblemKind.IncompatibleFontMapping);
    }

    [Fact]
    public void A_nonnumeric_width_is_reported_on_its_font_dictionary()
    {
        var carrier = CarrierFactory.WithOneGlyph("WinAnsiEncoding", 0x30, NameToken.Create("bad-width"));
        AssertFontRefusal(carrier, PdfProblemKind.IncompatibleFontMetrics);
    }

    [Fact]
    public void Only_the_font_that_shows_text_needs_embedding()
    {
        var carrier = CarrierFactory.WithOneGlyph("WinAnsiEncoding", 0x30, new NumericToken(580), selectUnused: true);
        Assert.Empty(HybridPdf.Check(carrier, s_options));
        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options);
        Assert.Equal(CarrierFactory.LatoName, Assert.Single(result.AppliedRepairs).BaseFont);
    }

    [Fact]
    public void Font_and_dictionary_repairs_share_one_report()
    {
        var carrier = CarrierFactory.WithTrueTypeNumber(CarrierFactory.LinkWithoutFlags());
        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options with { Repairs = PdfRepairs.AnnotationFlags });
        Assert.Equal(2, result.AppliedRepairs.Count);
        Assert.Null(Assert.Single(result.AppliedRepairs, r => r.Kind == PdfRepairs.AnnotationFlags).BaseFont);
        Assert.Equal(CarrierFactory.LatoName, Assert.Single(result.AppliedRepairs, r => r.Kind == PdfRepairs.EmbedTrueTypeFonts).BaseFont);
    }

    [Fact]
    public void A_refusal_for_each_font_dictionary_prevents_a_partial_write()
    {
        var carrier = CarrierFactory.WithTrueTypeNumber(CarrierFactory.UnembeddedTrueType(), "MissingFont");
        carrier = CarrierFactory.WithTrueTypeNumber(carrier, "MissingFont");
        using var input = new MemoryStream(carrier);
        using var xml = new MemoryStream(CiiWriter.ToBytes(TestInvoices.Simple()));
        using var output = new MemoryStream();
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(input, xml, output, s_options));
        var refusals = error.Problems.Where(p => p.Kind == PdfProblemKind.FontUnavailable).ToArray();
        Assert.Equal(2, refusals.Length);
        Assert.All(refusals, p => Assert.Equal("MissingFont", p.BaseFont));
        Assert.NotEqual(refusals[0].ObjectNumber, refusals[1].ObjectNumber);
        Assert.Equal(0, output.Length);
    }

    private static void AssertFontRefusal(byte[] carrier, PdfProblemKind expected)
    {
        var problems = HybridPdf.Check(carrier, s_options);
        var refusal = Assert.Single(problems, p => p.Kind == expected);
        Assert.Equal(CarrierFactory.LatoName, refusal.BaseFont);
        Assert.True(refusal.ObjectNumber > 0);
        Assert.Equal(0, refusal.Generation);
        Assert.Equal(1, refusal.Page);
        Assert.DoesNotContain(problems, p => p.Kind == PdfProblemKind.Unreadable);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(carrier, TestInvoices.Simple(), s_options));
        Assert.Equal(problems, error.Problems);
    }

    private static void SetEmbeddingPermissions(byte[] font, ushort fsType)
    {
        int tables = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < tables; i++)
        {
            var entry = font.AsSpan(12 + i * 16, 16);
            if (entry[..4].SequenceEqual("OS/2"u8))
            {
                int offset = BinaryPrimitives.ReadInt32BigEndian(entry[8..]);
                BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(offset + 8), fsType);
                return;
            }
        }

        throw new InvalidDataException("Test font has no OS/2 table.");
    }
}
