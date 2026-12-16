using Raitung.Cii;
using Raitung.Pdf.Internal;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

public sealed class RepairTests
{
    private const PdfRepairs AllRepairs = PdfRepairs.Interpolate | PdfRepairs.AnnotationFlags | PdfRepairs.Actions;
    private static readonly HybridPdfOptions s_options = new() { Timestamp = ConformanceExportTests.Timestamp };

    [Theory]
    [InlineData("interpolated-image", PdfRepairs.Interpolate, 1, 1)]
    [InlineData("link-without-flags", PdfRepairs.AnnotationFlags, 1, 1)]
    [InlineData("javascript-open-action", PdfRepairs.Actions, 1, 0)]
    [InlineData("launch-open-action", PdfRepairs.Actions, 2, 0)]
    [InlineData("chained-open-action", PdfRepairs.Actions, 2, 0)]
    [InlineData("page-additional-action", PdfRepairs.Actions, 1, 1)]
    public void Only_the_requested_repair_allows_embedding_and_preserves_the_page_evidence(
        string name, PdfRepairs kind, int repairedObjects, int objectsOnFirstPage)
    {
        var carrier = CarrierFactory.Get(name).Create();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var options = s_options with { Repairs = kind };
        var disabled = s_options with { Repairs = AllRepairs & ~kind };
        var originalProblems = HybridPdf.Check(carrier);
        Assert.NotEmpty(originalProblems);
        Assert.Equal(originalProblems, HybridPdf.Check(carrier, disabled));
        Assert.Equal(originalProblems, Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, xml, disabled)).Problems);
        Assert.Empty(HybridPdf.Check(carrier, options));

        var repaired = HybridPdf.CreateWithReport(carrier, xml, options);
        var repeated = HybridPdf.CreateWithReport(carrier, xml, options);

        Assert.Equal(repairedObjects, repaired.AppliedRepairs.Count);
        Assert.Equal(repairedObjects, repaired.AppliedRepairs.Select(x => x.ObjectNumber).Distinct().Count());
        Assert.Equal(objectsOnFirstPage, repaired.AppliedRepairs.Count(x => x.Page == 1));
        Assert.Equal(repairedObjects - objectsOnFirstPage, repaired.AppliedRepairs.Count(x => x.Page is null));
        Assert.All(repaired.AppliedRepairs, repair =>
        {
            Assert.Equal(kind, repair.Kind);
            Assert.True(repair.ObjectNumber > 0);
            Assert.Equal(0, repair.Generation);
        });
        Assert.Equal(repaired.AppliedRepairs.ToArray(), repeated.AppliedRepairs.ToArray());
        Assert.Equal(repaired.Pdf, repeated.Pdf);
        Assert.Equal(repaired.Pdf, HybridPdf.Create(carrier, xml, options));
        Assert.True(repaired.Pdf.AsSpan().StartsWith(carrier));
        Assert.Equal(xml, HybridPdf.Extract(repaired.Pdf)!.Xml.ToArray());
        Assert.Equal(PdfProblemKind.AlreadyHybridInvoice, Assert.Single(HybridPdf.Check(repaired.Pdf)).Kind);

        using var before = Blattkern.PdfDocument.Open(carrier, TestContext.Current.CancellationToken);
        using var after = Blattkern.PdfDocument.Open(repaired.Pdf, TestContext.Current.CancellationToken);
        Assert.Equal(PageTextReader.Read(before), PageTextReader.Read(after));
        var uncheckedHybrid = HybridPdf.CreateCore(carrier, xml, s_options, checkCarrier: false);
        var baseline = HybridPdf.CheckConsistency(uncheckedHybrid);
        Assert.NotEmpty(baseline.Checks);
        Assert.Equal(baseline, HybridPdf.CheckConsistency(repaired.Pdf));
    }

    [Fact]
    public void Removing_a_page_action_preserves_the_XObject_drawn_by_AA_Do()
    {
        var carrier = CarrierFactory.ActionLikeResourceNames();
        using var source = UglyToad.PdfPig.PdfDocument.Open(carrier);
        var page = source.GetPage(1, TestContext.Current.CancellationToken);

        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options with { Repairs = PdfRepairs.Actions });
        var repair = Assert.Single(result.AppliedRepairs);
        Assert.Equal(PdfRepairs.Actions, repair.Kind);
        Assert.Equal(1, repair.Page);
        using var hybrid = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        var repairedPage = hybrid.GetPage(1, TestContext.Current.CancellationToken);
        Assert.False(repairedPage.Dictionary.Data.ContainsKey("AA"));
        Assert.NotEmpty(page.Paths);
        Assert.Equal(page.Paths.Count, repairedPage.Paths.Count);
    }

    [Fact]
    public void Removing_a_forbidden_chain_preserves_the_shared_link_action()
    {
        var carrier = CarrierFactory.ChainedOpenAction();
        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options with { Repairs = PdfRepairs.Actions });

        using var hybrid = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.False(hybrid.Structure.Catalog.CatalogDictionary.Data.ContainsKey("OpenAction"));
        var link = Assert.Single(hybrid.GetPage(1, TestContext.Current.CancellationToken).GetAnnotations());
        var reference = Assert.IsType<IndirectReferenceToken>(link.AnnotationDictionary.Data["A"]);
        var action = Assert.IsType<DictionaryToken>(hybrid.Structure.TokenScanner.Get(reference.Data)!.Data);
        Assert.Equal("https://example.org/invoice", Assert.IsType<StringToken>(action.Data["URI"]).Data);
    }

    [Fact]
    public void The_report_identifies_both_the_catalog_and_the_retired_indirect_action()
    {
        var carrier = CarrierFactory.LaunchOpenAction();
        using var source = UglyToad.PdfPig.PdfDocument.Open(carrier);
        var catalog = source.Structure.Trailer.Root;
        var action = ((IndirectReferenceToken)source.Structure.Catalog.CatalogDictionary.Data["OpenAction"]).Data;
        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options with { Repairs = PdfRepairs.Actions });

        var expected = new[] { catalog, action }
            .Select(x => new PdfAppliedRepair(PdfRepairs.Actions, checked((int)x.ObjectNumber), x.Generation, null));
        Assert.Equal(expected.OrderBy(x => x.ObjectNumber), result.AppliedRepairs.OrderBy(x => x.ObjectNumber));
        using var hybrid = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.False(hybrid.Structure.Catalog.CatalogDictionary.Data.ContainsKey("OpenAction"));
        Assert.IsType<NullToken>(hybrid.Structure.TokenScanner.Get(action)!.Data);
    }

    [Fact]
    public void Each_annotation_has_its_own_report_entry_even_when_the_diagnostic_is_identical()
    {
        var annotationNumbers = new List<long>();
        var carrier = CarrierPatch.Apply(CarrierFactory.LinkWithoutFlags(), patch =>
        {
            var page = patch.FirstPage();
            var dictionary = (DictionaryToken)patch.Get(page)!;
            var first = (IndirectReferenceToken)((ArrayToken)dictionary.Data["Annots"])[0];
            var second = patch.Builder.AddObject((DictionaryToken)patch.Get(first.Data)!);
            annotationNumbers.Add(first.Data.ObjectNumber);
            annotationNumbers.Add(second.Data.ObjectNumber);
            patch.Builder.ReplaceObject(page, dictionary.With("Annots", new ArrayToken([first, second])));
        });

        var result = HybridPdf.CreateWithReport(carrier, CiiWriter.ToBytes(TestInvoices.Simple()), s_options with { Repairs = AllRepairs });

        Assert.Equal(annotationNumbers.Order(), result.AppliedRepairs.Select(x => (long)x.ObjectNumber).Order());
        Assert.All(result.AppliedRepairs, x =>
        {
            Assert.Equal(1, x.Page);
            Assert.Equal(PdfRepairs.AnnotationFlags, x.Kind);
        });
    }

    [Fact]
    public void An_inline_image_remains_a_blocker_even_if_an_image_XObject_can_be_repaired()
    {
        var carrier = CarrierPatch.Apply(CarrierFactory.InterpolatedImage(), patch =>
            patch.AppendToFirstPage("q BI /W 1 /H 1 /CS /G /BPC 8 /I true ID x EI Q\n"));
        var original = HybridPdf.Check(carrier);
        Assert.Equal(2, original.Count);
        Assert.All(original, problem => Assert.Equal(PdfProblemKind.ForbiddenXObject, problem.Kind));

        var options = s_options with { Repairs = AllRepairs };
        Assert.Equal(original, HybridPdf.Check(carrier, options));
        using var input = new MemoryStream(carrier);
        using var invoice = new MemoryStream(CiiWriter.ToBytes(TestInvoices.Simple()));
        using var output = new MemoryStream();
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(input, invoice, output, options));
        Assert.Equal(original, error.Problems);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Identical_findings_on_a_direct_and_an_indirect_annotation_still_prevent_creation()
    {
        var carrier = CarrierPatch.Apply(CarrierFactory.LinkWithoutFlags(), patch =>
        {
            var page = patch.FirstPage();
            var dictionary = (DictionaryToken)patch.Get(page)!;
            var indirect = (IndirectReferenceToken)((ArrayToken)dictionary.Data["Annots"])[0];
            var direct = (DictionaryToken)patch.Get(indirect.Data)!;
            patch.Builder.ReplaceObject(page, dictionary.With("Annots", new ArrayToken([indirect, direct])));
        });
        var original = HybridPdf.Check(carrier);
        Assert.Equal(PdfProblemKind.ForbiddenAnnotation, Assert.Single(original).Kind);

        var options = s_options with { Repairs = PdfRepairs.AnnotationFlags };
        Assert.Equal(original, HybridPdf.Check(carrier, options));
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), options));
        Assert.Equal(original, error.Problems);
    }

    [Theory]
    [InlineData("encrypted", PdfProblemKind.Encrypted)]
    [InlineData("certified", PdfProblemKind.DigitallySigned)]
    [InlineData("orphan-widget", PdfProblemKind.DigitallySigned)]
    public void Protected_carriers_cannot_be_embedded_with_repairs_enabled(string name, PdfProblemKind expected)
    {
        var carrier = CarrierFactory.Get(name).Create();
        var options = s_options with { Repairs = AllRepairs };

        Assert.Equal(expected, Assert.Single(HybridPdf.Check(carrier, options)).Kind);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), options));
        Assert.Equal(expected, Assert.Single(error.Problems).Kind);
    }

    [Theory]
    [InlineData((PdfRepairs)128, false)]
    [InlineData((PdfRepairs)16 | PdfRepairs.Actions, true)]
    [InlineData((PdfRepairs)(-1), true)]
    public void Unknown_repair_flags_are_rejected(PdfRepairs repairs, bool withResolver)
    {
        var carrier = CarrierFactory.Simple();
        var options = s_options with
        {
            Repairs = repairs,
            FontResolver = withResolver ? name => throw new InvalidOperationException(name) : null,
        };

        var check = Assert.Throws<ArgumentOutOfRangeException>(nameof(options.Repairs), () => HybridPdf.Check(carrier, options));
        var create = Assert.Throws<ArgumentOutOfRangeException>(nameof(options.Repairs), () => HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), options));
        Assert.Equal(repairs, check.ActualValue);
        Assert.Equal(repairs, create.ActualValue);
    }

    [Fact]
    public void Actions_removes_additional_navigation_from_a_link_that_passes_preflight()
    {
        var carrier = CarrierPatch.Apply(CarrierFactory.LinkWithPrintFlag(), patch =>
        {
            var page = (DictionaryToken)patch.Get(patch.FirstPage())!;
            var link = ((IndirectReferenceToken)((ArrayToken)page.Data["Annots"])[0]).Data;
            var navigation = DictionaryToken.Empty.With("S", NameToken.Create("Named")).With("N", NameToken.Create("NextPage"));
            var annotation = (DictionaryToken)patch.Get(link)!;
            patch.Builder.ReplaceObject(link, annotation.With("AA", DictionaryToken.Empty.With("U", navigation)));
        });
        Assert.Empty(HybridPdf.Check(carrier));

        var result = HybridPdf.CreateWithReport(carrier, TestInvoices.Simple(), s_options with { Repairs = PdfRepairs.Actions });

        Assert.Equal(PdfRepairs.Actions, Assert.Single(result.AppliedRepairs).Kind);
        using var hybrid = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        var linkAnnotation = Assert.Single(hybrid.GetPage(1, TestContext.Current.CancellationToken).GetAnnotations());
        Assert.False(linkAnnotation.AnnotationDictionary.Data.ContainsKey("AA"));
    }

    [Fact]
    public void A_clean_carrier_produces_the_same_bytes_and_an_empty_repair_report()
    {
        var carrier = CarrierFactory.LinkWithPrintFlag();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());

        var result = HybridPdf.CreateWithReport(carrier, xml, s_options with { Repairs = AllRepairs });

        Assert.Empty(result.AppliedRepairs);
        Assert.Equal(HybridPdf.Create(carrier, xml, s_options), result.Pdf);
    }
}
