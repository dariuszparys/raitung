using Blattkern;
using Raitung.Pdf.Internal;

namespace Raitung.Pdf.Tests;

public sealed class RepairAdapterTests
{
    [Fact]
    public void Published_permission_values_are_stable()
    {
        Assert.Equal(0, (int)PdfRepairs.None);
        Assert.Equal(1, (int)PdfRepairs.Interpolate);
        Assert.Equal(2, (int)PdfRepairs.AnnotationFlags);
        Assert.Equal(4, (int)PdfRepairs.Actions);
        Assert.Equal(8, (int)PdfRepairs.EmbedTrueTypeFonts);
        Assert.Null(RepairAdapter.Requested(null));
        Assert.Null(RepairAdapter.Requested(new HybridPdfOptions()));
    }

    [Fact]
    public void Every_permission_combination_maps_both_ways_and_a_resolver_adds_only_font_embedding()
    {
        byte[] font = [1, 2, 3];
        for (var mask = 0; mask <= 15; mask++)
        {
            var options = new HybridPdfOptions { Repairs = (PdfRepairs)mask };
            var request = RepairAdapter.Requested(options);
            Assert.Null(request?.FontResolver);
            AssertMapping(mask, request?.Repairs ?? PdfCarrierRepairs.None);

            var withFont = RepairAdapter.Requested(options with { FontResolver = name => name == "Example" ? font : null });
            Assert.NotNull(withFont);
            AssertMapping(mask | (int)PdfRepairs.EmbedTrueTypeFonts, withFont.Repairs);
            Assert.NotNull(withFont.FontResolver);
            Assert.Equal(font, withFont.FontResolver("Example")?.ToArray());
            Assert.Null(withFont.FontResolver("Missing"));
        }
    }

    [Fact]
    public void Unknown_operations_invalidate_the_report_even_if_the_engine_includes_them_in_the_request()
    {
        var unknown = ~EngineFlags(15);
        AssertRejected(unknown, unknown);
        AssertRejected(unknown | PdfCarrierRepairs.Actions, unknown | PdfCarrierRepairs.Actions);
    }

    private static void AssertMapping(int granted, PdfCarrierRepairs requested)
    {
        Assert.Equal(EngineFlags(granted), requested);
        for (var applied = 0; applied <= 15; applied++)
        {
            var report = EngineFlags(applied);
            if (applied == 0 || (applied & ~granted) != 0)
            {
                AssertRejected(report, requested);
            }
            else
            {
                Assert.Equal((PdfRepairs)applied, RepairAdapter.Applied(report, requested));
            }
        }
    }

    // The numbers are Raitung's published bits. The engine is free to assign other values.
    private static PdfCarrierRepairs EngineFlags(int mask) =>
        ((mask & 1) != 0 ? PdfCarrierRepairs.ImageInterpolation : PdfCarrierRepairs.None)
        | ((mask & 2) != 0 ? PdfCarrierRepairs.AnnotationPrintFlag : PdfCarrierRepairs.None)
        | ((mask & 4) != 0 ? PdfCarrierRepairs.Actions : PdfCarrierRepairs.None)
        | ((mask & 8) != 0 ? PdfCarrierRepairs.EmbedTrueTypeFonts : PdfCarrierRepairs.None);

    private static void AssertRejected(PdfCarrierRepairs kind, PdfCarrierRepairs requested)
    {
        var error = Assert.Throws<PdfException>(() => RepairAdapter.Applied(kind, requested));
        Assert.Equal(PdfErrorCode.UnsupportedFeature, error.Code);
    }
}
