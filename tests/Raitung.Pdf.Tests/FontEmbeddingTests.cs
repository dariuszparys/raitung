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
    public void A_supplied_font_above_the_size_limit_is_reported_as_an_exceeded_limit()
    {
        // The carrier itself passes the reader. Only the repair exceeds a limit.
        var options = s_options with { FontResolver = _ => new byte[(8 << 20) + 1] };

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(CarrierFactory.UnembeddedTrueType(), TestInvoices.Simple(), options));

        Assert.Equal([PdfProblemKind.FontNotEmbedded, PdfProblemKind.Unreadable], error.Problems.Select(p => p.Kind));
        Assert.True(error.IsLimitExceeded);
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
    [InlineData("Lato", "Lato,Bold")]
    [InlineData("Lato-Regular", "Lato-Bold")]
    public void Regular_and_bold_keep_the_carrier_names_for_resolution_and_reporting(string regular, string bold)
    {
        var carrier = CarrierFactory.TrueTypePair(regular, bold);
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var fonts = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [regular] = CarrierFactory.ResolveLato(regular)!,
            [bold] = CarrierFactory.ResolveLato(bold)!,
        };
        var options = s_options with { FontResolver = name => fonts[name] };
        Assert.Equal([PdfProblemKind.FontNotEmbedded, PdfProblemKind.FontNotEmbedded], HybridPdf.Check(carrier).Select(p => p.Kind));
        Assert.Empty(HybridPdf.Check(carrier, options));
        var result = HybridPdf.CreateWithReport(carrier, xml, options);
        Assert.Equal(
        [
            new PdfAppliedRepair(PdfRepairs.EmbedTrueTypeFonts, 5, 0, 2) { BaseFont = regular },
            new PdfAppliedRepair(PdfRepairs.EmbedTrueTypeFonts, 7, 0, 2) { BaseFont = bold },
        ], result.AppliedRepairs.ToArray());
        Assert.True(result.Pdf.AsSpan().StartsWith(carrier));
        Assert.Equal(result.Pdf, HybridPdf.Create(carrier, xml, options));
        Assert.Equal(xml, HybridPdf.Extract(result.Pdf)!.Xml.ToArray());
        var baseline = HybridPdf.CreateCore(carrier, xml, options, checkCarrier: false);
        Assert.Equal(HybridPdf.CheckConsistency(baseline), HybridPdf.CheckConsistency(result.Pdf));

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.Equal(2, pdf.NumberOfPages);
        var page = pdf.GetPage(2, TestContext.Current.CancellationToken);
        Assert.Equal("AA", page.Text);
        Assert.Equal(["Lato-Regular", "Lato-Bold"], page.Letters.Select(l => l.FontName));
    }

    [Fact]
    public void A_verified_bold_face_cannot_override_a_conflicting_descriptor_name()
    {
        var carrier = CarrierFactory.TrueTypePair(boldDescriptorName: "Lato");
        var problems = HybridPdf.Check(carrier, s_options);
        var refusal = Assert.Single(problems, p => p.BaseFont is not null);
        Assert.Equal(PdfProblemKind.FontNameMismatch, refusal.Kind);
        Assert.Equal("Lato,Bold", refusal.BaseFont);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options));
        Assert.Equal(problems, error.Problems);
    }

    [Fact]
    public void A_custom_encoding_with_known_glyph_names_is_embedded_and_kept()
    {
        // Code 65 draws B in the bold font, so its width is that of B.
        var carrier = CarrierFactory.TrueTypePair(boldWidth: 658.5, differences: "65 /B");

        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options);

        Assert.Equal(["Lato", "Lato,Bold"], result.AppliedRepairs.Select(r => r.BaseFont));
        using var pdf = Blattkern.PdfDocument.Open(result.Pdf, TestContext.Current.CancellationToken);
        Assert.Equal("AB", string.Concat(pdf.ReadPageEvidence(TestContext.Current.CancellationToken)[1].Glyphs.Select(g => g.Unicode)));
    }

    [Theory]
    [InlineData(PdfProblemKind.FontNameMismatch, 677)] // Match the supplied Regular face's advance exactly.
    [InlineData(PdfProblemKind.UnsupportedFontEncoding, 694.5)]
    [InlineData(PdfProblemKind.IncompatibleFontMetrics, 750)]
    [InlineData(PdfProblemKind.FontEmbeddingForbidden, 694.5)]
    public void A_refused_bold_alias_blocks_both_repairs(PdfProblemKind kind, double width)
    {
        var carrier = CarrierFactory.TrueTypePair(boldWidth: width,
            differences: kind == PdfProblemKind.UnsupportedFontEncoding ? "65 /NoSuchGlyph" : null);
        var regular = CarrierFactory.ResolveLato("Lato")!;
        var bold = kind == PdfProblemKind.FontNameMismatch ? regular : CarrierFactory.ResolveLato("Lato,Bold")!;
        if (kind == PdfProblemKind.FontEmbeddingForbidden)
        {
            SetEmbeddingPermissions(bold, 0x0002);
        }

        var options = s_options with { FontResolver = name => name == "Lato" ? regular : bold };
        var problems = HybridPdf.Check(carrier, options);
        var refusal = Assert.Single(problems, p => p.BaseFont is not null);
        Assert.Equal(kind, refusal.Kind);
        Assert.Equal("Lato,Bold", refusal.BaseFont);
        Assert.Equal(2, refusal.Page);
        Assert.Equal(7, refusal.ObjectNumber);
        Assert.Equal(0, refusal.Generation);
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, xml, options));
        Assert.Equal(problems, error.Problems);
        using var input = new MemoryStream(carrier);
        using var invoice = new MemoryStream(xml);
        using var output = new MemoryStream();
        Assert.Throws<HybridPdfException>(() => HybridPdf.Create(input, invoice, output, options));
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(PdfProblemKind.FontUnavailable)]
    [InlineData(PdfProblemKind.IncompatibleFontMetrics)]
    [InlineData(PdfProblemKind.FontNameMismatch)]
    [InlineData(PdfProblemKind.UnsupportedFont)]
    public void Check_and_create_identify_the_refused_font_and_the_reason(PdfProblemKind kind)
    {
        string name = kind == PdfProblemKind.FontNameMismatch ? "AnotherFont" : CarrierFactory.LatoName;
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
