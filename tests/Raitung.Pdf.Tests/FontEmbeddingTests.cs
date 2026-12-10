using System.Buffers.Binary;
using Raitung.Cii;
using Raitung.Pdf.Internal;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

public sealed class FontEmbeddingTests
{
    private static readonly HybridPdfOptions s_options = new()
    {
        FontResolver = CarrierFactory.ResolveLato,
        Timestamp = ConformanceExportTests.Timestamp,
    };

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
    [InlineData(PdfProblemKind.FontEmbeddingForbidden)]
    [InlineData(PdfProblemKind.IncompatibleFontMetrics)]
    [InlineData(PdfProblemKind.IncompatibleFontMapping)]
    [InlineData(PdfProblemKind.UnsupportedFont)]
    public void Check_and_create_identify_the_refused_font_and_the_reason(PdfProblemKind kind)
    {
        string name = kind == PdfProblemKind.IncompatibleFontMapping ? "AnotherFont" : CarrierFactory.LatoName;
        var carrier = CarrierFactory.WithTrueTypeNumber(CarrierFactory.LinkWithPrintFlag(), name,
            zeroWidth: kind == PdfProblemKind.IncompatibleFontMetrics ? 900 : 580);
        var font = CarrierFactory.ResolveLato(CarrierFactory.LatoName)!;
        if (kind == PdfProblemKind.FontEmbeddingForbidden)
        {
            RestrictEmbedding(font);
        }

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

    private static void RestrictEmbedding(byte[] font)
    {
        // Set the OS/2 fsType field to Restricted License Embedding in this test's private copy.
        int tables = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < tables; i++)
        {
            var entry = font.AsSpan(12 + i * 16, 16);
            if (entry[..4].SequenceEqual("OS/2"u8))
            {
                int offset = BinaryPrimitives.ReadInt32BigEndian(entry[8..]);
                BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(offset + 8), 2);
                return;
            }
        }

        throw new InvalidDataException("Test font has no OS/2 table.");
    }
}
