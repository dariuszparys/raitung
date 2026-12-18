using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Validation.Pdf.Tests;

public sealed class XmpSelectionTests
{
    private const string FacturX = "factur-x.xml";
    private const string Zugferd = "ZUGFeRD-invoice.xml";
    private static readonly InvoiceValidator Validator = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_declared_invoice_differs_from_the_filename_default(bool partial)
    {
        var visible = TestInvoices.Simple();
        var other = visible with { Number = "WRONG", Totals = visible.Totals with { TaxInclusiveTotal = 1m } };
        var xml = CiiWriter.ToBytes(visible);
        var otherXml = CiiWriter.ToBytes(other);
        var carrier = InvoiceCarrier.Render(visible, CarrierStyle.German);
        var pdf = InvoiceAttachments.WithCandidates(partial ? CarrierFactory.WithMappedGlyph(carrier) : carrier,
            otherXml, xml, Packet(Zugferd));

        Assert.Equal(otherXml, HybridPdf.Extract(pdf)!.Xml.ToArray());
        Assert.Equal(other, HybridPdf.Extract(pdf)!.ReadInvoice());
        var byName = Validator.ValidatePdf(pdf);
        Assert.Equal(FacturX, byName.AttachmentName);
        Assert.Equal(Validator.Validate(otherXml) with { AttachmentName = FacturX }, byName);
        Assert.Equal(ValidationStatus.Invalid, byName.Status);
        Assert.Contains(byName.Findings, finding => finding.RuleId == "BR-CO-15");
        var defaultReport = HybridPdf.CheckConsistency(pdf);
        Assert.Equal(partial ? PdfConsistencyStatus.NotCheckable : PdfConsistencyStatus.Inconsistent, defaultReport.Status);
        Assert.Equal(partial ? PdfConsistencyNotCheckableReason.UnreliableText : null, defaultReport.NotCheckableReason);
        Assert.Equal(other.Number, defaultReport.Checks.Single(c => c.Term == "BT-1").XmlValue);

        var selected = HybridPdf.ExtractWithXmp(pdf).Invoice;
        Assert.NotNull(selected);
        Assert.Equal(Zugferd, selected.FileName);
        Assert.Equal(xml, selected.Xml.ToArray());

        var validation = Validator.ValidatePdfWithXmp(pdf);
        Assert.Equal(selected.FileName, validation.AttachmentName);
        Assert.Empty(validation.CompetingFileNames);
        Assert.True(validation.Report.IsValid);
        Assert.Equal(Validator.Validate(xml) with { AttachmentName = Zugferd }, validation.Report);

        var consistency = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Equal(selected.FileName, consistency.AttachmentName);
        Assert.Empty(consistency.CompetingFileNames);
        Assert.True(consistency.Report.IsConsistent);
        Assert.Equal(partial ? [1] : Array.Empty<int>(), consistency.Report.UnresolvedGlyphPages);
        Assert.Equal(defaultReport.UnresolvedGlyphPages, consistency.Report.UnresolvedGlyphPages);
        Assert.Equal(visible.Number, consistency.Report.Checks.Single(c => c.Term == "BT-1").XmlValue);
        CheckStreams(pdf);
    }

    [Theory]
    [InlineData(null, Zugferd)]
    [InlineData("unknown.xml", Zugferd)]
    [InlineData(FacturX, FacturX)]
    public void Ambiguity_stops_both_checks_and_keeps_each_competing_name(string? declared, string second)
    {
        var pdf = InvoiceAttachments.WithCandidates(CarrierFactory.Simple(), "bad"u8.ToArray(), "also bad"u8.ToArray(),
            declared is null ? null : Packet(declared), second);
        var selection = HybridPdf.ExtractWithXmp(pdf);
        Assert.Null(selection.Invoice);
        Assert.Equal([FacturX, second], selection.CompetingFileNames.ToArray());

        var validation = Validator.ValidatePdfWithXmp(pdf);
        Assert.Null(validation.AttachmentName);
        Assert.Equal(selection.CompetingFileNames, validation.CompetingFileNames);
        Assert.Equal(ValidationStatus.Invalid, validation.Report.Status);
        Assert.Null(validation.Report.AttachmentName);
        Assert.Single(validation.Report.FormatFindings);
        Assert.Empty(validation.Report.RuleSets);

        var consistency = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Null(consistency.AttachmentName);
        Assert.Equal(selection.CompetingFileNames, consistency.CompetingFileNames);
        Assert.Equal(PdfConsistencyStatus.NotCheckable, consistency.Report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.AmbiguousInvoice, consistency.Report.NotCheckableReason);
        Assert.Empty(consistency.Report.Checks);
        CheckStreams(pdf);
    }

    [Fact]
    public void Missing_is_distinct_from_ambiguous()
    {
        var pdf = CarrierFactory.ExistingAttachment();
        var validation = Validator.ValidatePdfWithXmp(pdf);
        var consistency = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Null(validation.AttachmentName);
        Assert.Null(consistency.AttachmentName);
        Assert.Empty(validation.CompetingFileNames);
        Assert.Empty(consistency.CompetingFileNames);
        Assert.Equal(Validator.ValidatePdf(pdf), validation.Report);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoInvoice, consistency.Report.NotCheckableReason);
        Assert.Equal(HybridPdf.CheckConsistency(pdf), consistency.Report);
        CheckStreams(pdf);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, Zugferd, true)]
    [InlineData(Zugferd, Zugferd, true)]
    [InlineData("alias.xml", Zugferd, false)]
    public void A_single_payload_external_references_and_aliases_follow_extraction(
        string? declared, string? second, bool external)
    {
        var visible = TestInvoices.Simple();
        var xml = CiiWriter.ToBytes(visible);
        var pdf = InvoiceAttachments.WithCandidates(InvoiceCarrier.Render(visible, CarrierStyle.English),
            xml, "bad"u8.ToArray(), declared is null ? null : Packet(declared), second,
            treeName: "alias.xml", secondIsExternal: external);

        var selected = HybridPdf.ExtractWithXmp(pdf).Invoice;
        Assert.NotNull(selected);
        Assert.Equal(xml, selected.Xml.ToArray());
        var validation = Validator.ValidatePdfWithXmp(pdf);
        var consistency = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Equal(selected.FileName, validation.AttachmentName);
        Assert.Equal(selected.FileName, consistency.AttachmentName);
        Assert.Equal(Validator.Validate(xml) with { AttachmentName = selected.FileName }, validation.Report);
        Assert.True(consistency.Report.IsConsistent);
        CheckStreams(pdf);
    }

    [Fact]
    public void An_unreadable_selected_invoice_does_not_fall_back_to_a_valid_one()
    {
        var pdf = InvoiceAttachments.WithCandidates(CarrierFactory.Simple(), CiiWriter.ToBytes(TestInvoices.Simple()),
            "<broken"u8.ToArray(), Packet(Zugferd));

        Assert.True(Validator.ValidatePdf(pdf).IsValid);
        var validation = Validator.ValidatePdfWithXmp(pdf);
        Assert.Equal(Zugferd, validation.AttachmentName);
        Assert.Equal(Zugferd, validation.Report.AttachmentName);
        Assert.Single(validation.Report.FormatFindings);
        var consistency = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Equal(Zugferd, consistency.AttachmentName);
        Assert.Equal(PdfConsistencyNotCheckableReason.InvoiceNotReadable, consistency.Report.NotCheckableReason);
        CheckStreams(pdf);
    }

    [Fact]
    public void Unreadable_input_retains_the_failure_contract_of_each_check()
    {
        byte[] pdf = "broken"u8.ToArray();
        var validation = Validator.ValidatePdfWithXmp(pdf);
        Assert.Null(validation.AttachmentName);
        Assert.Empty(validation.CompetingFileNames);
        Assert.Equal(Validator.ValidatePdf(pdf), validation.Report);
        Assert.Equal(validation, Validator.ValidatePdfWithXmp(new MemoryStream(pdf)));
        var expected = Assert.Throws<HybridPdfException>(() => HybridPdf.ExtractWithXmp(pdf));
        Assert.Equal(expected.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistencyWithXmp(pdf)).Problems);
        Assert.Equal(expected.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistencyWithXmp(new MemoryStream(pdf))).Problems);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        InvoiceValidator validator = null!;
        Assert.Throws<ArgumentNullException>("validator", () => validator.ValidatePdfWithXmp(Array.Empty<byte>()));
        Assert.Throws<ArgumentNullException>("validator", () => validator.ValidatePdfWithXmp(Stream.Null));
        Assert.Throws<ArgumentNullException>("pdf", () => Validator.ValidatePdfWithXmp((byte[])null!));
        Assert.Throws<ArgumentNullException>("pdf", () => Validator.ValidatePdfWithXmp((Stream)null!));
        Assert.Throws<ArgumentNullException>("pdf", () => HybridPdf.CheckConsistencyWithXmp((byte[])null!));
        Assert.Throws<ArgumentNullException>("pdf", () => HybridPdf.CheckConsistencyWithXmp((Stream)null!));
    }

    private static void CheckStreams(byte[] pdf)
    {
        using var stream = new MemoryStream(pdf);
        Assert.Equal(HybridPdf.CheckConsistencyWithXmp(pdf), HybridPdf.CheckConsistencyWithXmp(stream));
        Assert.Equal(0, stream.Position);
        Assert.Equal(Validator.ValidatePdfWithXmp(pdf), Validator.ValidatePdfWithXmp(stream));
        Assert.Equal(stream.Length, stream.Position);

        using var prefixed = new MemoryStream([0, .. pdf]) { Position = 1 };
        Assert.Equal(HybridPdf.CheckConsistencyWithXmp(pdf), HybridPdf.CheckConsistencyWithXmp(prefixed));
        Assert.Equal(prefixed.Length, prefixed.Position);
        prefixed.Position = 1;
        Assert.Equal(Validator.ValidatePdfWithXmp(pdf), Validator.ValidatePdfWithXmp(prefixed));
        Assert.Equal(prefixed.Length, prefixed.Position);
    }

    private static string Packet(string name) =>
        InvoiceAttachments.Packet($"<rdf:Description fx:DocumentFileName='{name}'/>");
}
