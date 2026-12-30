using System.IO.Compression;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using Raitung.XRechnung;
using UglyToad.PdfPig.Tokens;
using static Raitung.Pdf.PdfMetadataField;

namespace Raitung.Pdf.Tests;

/// <summary>The labels of a hybrid PDF against its invoice XML, separate from the text and XML checks.</summary>
public sealed class MetadataCheckTests
{
    private static readonly byte[] s_carrier = CarrierFactory.Simple();
    private static readonly HybridPdfOptions s_options = new() { Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero) };

    public static TheoryData<string> ProfileNames => new(InvoiceProfiles.All.Select(x => x.Name));

    [Theory]
    [MemberData(nameof(ProfileNames))]
    public void A_created_pdf_is_consistent_for_every_profile(string name)
    {
        var profile = InvoiceProfiles.All.Single(x => x.Name == name);
        var pdf = HybridPdf.Create(s_carrier, Invoice(profile.SpecificationIdentifier), s_options);

        var report = HybridPdf.CheckMetadata(pdf);

        Assert.Equal(PdfMetadataStatus.Consistent, report.Status);
        Assert.Empty(report.Findings);
        Assert.Equal(Enum.GetValues<PdfMetadataField>(), report.Checks.Select(x => x.Field));
        Assert.Equal(profile.FacturXFileName, report.AttachmentName);
        Assert.Equal(profile.SpecificationIdentifier, report.SpecificationIdentifier);
        Assert.Equal(profile == InvoiceProfiles.XRechnung, report.Notices.Any(x => x.Contains("not one itself", StringComparison.Ordinal)));
        Assert.Equal(report, HybridPdf.CheckMetadata(new MemoryStream(pdf)));
    }

    [Fact]
    public void An_overridden_level_contradicts_the_invoice_while_the_text_check_passes()
    {
        var invoice = TestInvoices.Simple();
        var carrier = InvoiceCarrier.Render(invoice, CarrierStyle.German);
        var matching = HybridPdf.Create(carrier, invoice, s_options);
        var pdf = HybridPdf.Create(carrier, invoice, s_options with { Profile = InvoiceProfiles.En16931 with { FacturXConformanceLevel = "MINIMUM" } });

        var report = HybridPdf.CheckMetadata(pdf);

        Assert.Equal(PdfMetadataStatus.Contradictory, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((ConformanceLevel, PdfMetadataOutcome.Mismatch, "EN 16931", "MINIMUM"), (finding.Field, finding.Outcome, finding.Expected, finding.Actual));
        Assert.Equal(IssueSeverity.Warning, finding.Severity);
        Assert.Equal(HybridPdf.CheckConsistency(matching), HybridPdf.CheckConsistency(pdf));
    }

    [Fact]
    public void A_legacy_file_name_contradicts_the_profile()
    {
        var report = Check(s_options with { FileName = "zugferd-invoice.xml" });

        Assert.Equal(PdfMetadataStatus.Contradictory, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((AttachmentName, "factur-x.xml", "zugferd-invoice.xml"), (finding.Field, finding.Expected, finding.Actual));
    }

    [Theory]
    [InlineData("EN 16931", AttachmentRelationship.Data, PdfMetadataOutcome.NotAssessed, PdfMetadataStatus.Consistent)]
    [InlineData("EXTENDED", AttachmentRelationship.Source, PdfMetadataOutcome.NotAssessed, PdfMetadataStatus.Consistent)]
    [InlineData("XRECHNUNG", AttachmentRelationship.Source, PdfMetadataOutcome.NotAssessed, PdfMetadataStatus.Consistent)]
    [InlineData("EN 16931", AttachmentRelationship.Supplement, PdfMetadataOutcome.Mismatch, PdfMetadataStatus.Contradictory)]
    [InlineData("MINIMUM", AttachmentRelationship.Alternative, PdfMetadataOutcome.Mismatch, PdfMetadataStatus.Contradictory)]
    [InlineData("BASIC WL", AttachmentRelationship.Source, PdfMetadataOutcome.Mismatch, PdfMetadataStatus.Contradictory)]
    public void A_relationship_is_judged_without_assuming_a_country(
        string profile, AttachmentRelationship relationship, PdfMetadataOutcome outcome, PdfMetadataStatus status)
    {
        var report = Check(s_options with { Relationship = relationship }, InvoiceProfiles.All.Single(x => x.Name == profile).SpecificationIdentifier);

        Assert.Equal(status, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((Relationship, outcome, relationship.ToString()), (finding.Field, finding.Outcome, finding.Actual));
        Assert.Equal(outcome == PdfMetadataOutcome.Mismatch ? IssueSeverity.Warning : IssueSeverity.Information, finding.Severity);
    }

    [Fact]
    public void The_version_that_Raitung_1_wrote_for_an_XRechnung_is_only_information()
    {
        var report = Check(s_options with { Profile = InvoiceProfiles.XRechnung with { FacturXVersion = "1.0" } }, InvoiceProfiles.XRechnung.SpecificationIdentifier);

        Assert.Equal(PdfMetadataStatus.Consistent, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((PdfMetadataField.Version, PdfMetadataOutcome.Mismatch, IssueSeverity.Information, "3.0", "1.0"),
            (finding.Field, finding.Outcome, finding.Severity, finding.Expected, finding.Actual));
    }

    [Theory]
    [InlineData(XRechnungInvoice.ExtensionSpecificationIdentifier)]
    [InlineData(XRechnungInvoice.CvdSpecificationIdentifier)]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_2.3")]
    public void An_unknown_identifier_leaves_the_profile_unassessed(string identifier)
    {
        var report = Check(s_options with { Profile = InvoiceProfiles.XRechnung }, identifier);

        Assert.Equal(PdfMetadataStatus.Incomplete, report.Status);
        Assert.Equal([ConformanceLevel, PdfMetadataField.Version], report.Findings.Select(x => x.Field));
        Assert.All(report.Findings, x => Assert.Equal(PdfMetadataOutcome.NotAssessed, x.Outcome));
        Assert.Single(report.Notices);
    }

    [Fact]
    public void Xml_that_is_not_a_CII_invoice_leaves_the_profile_unassessed()
    {
        var report = HybridPdf.CheckMetadata(OneInvoice("<Invoice/>"u8.ToArray(), Labelled("factur-x.xml", "EN 16931")));

        Assert.Equal(PdfMetadataStatus.Incomplete, report.Status);
        Assert.Null(report.SpecificationIdentifier);
        Assert.Equal([ConformanceLevel, Relationship], report.Findings.Select(x => x.Field));

        // The label alone doesn't make the attachment an XRechnung.
        Assert.Empty(HybridPdf.CheckMetadata(OneInvoice("<Invoice/>"u8.ToArray(), Labelled("factur-x.xml", "XRECHNUNG"))).Notices);
    }

    [Fact]
    public void Oversized_xmp_hides_the_labels_of_one_invoice_and_fails_when_invoices_compete()
    {
        var first = CiiWriter.ToBytes(TestInvoices.Simple());
        var second = CiiWriter.ToBytes(TestInvoices.MultiRate());
        var one = WithOversizedXmp(OneInvoice(first, packet: null));
        var two = WithOversizedXmp(InvoiceAttachments.WithCandidates(s_carrier, first, second, packet: null));

        Assert.Equal(first, HybridPdf.Extract(one)!.Xml.ToArray());
        Assert.Equal(PdfMetadataStatus.Incomplete, HybridPdf.CheckMetadata(one).Status);
        Assert.True(Assert.Throws<HybridPdfException>(() => HybridPdf.ExtractWithXmp(two)).IsLimitExceeded);
        Assert.True(Assert.Throws<HybridPdfException>(() => HybridPdf.CheckMetadata(two)).IsLimitExceeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<broken")]
    public void Missing_or_unreadable_xmp_is_incomplete(string? packet)
    {
        var report = HybridPdf.CheckMetadata(OneInvoice(CiiWriter.ToBytes(TestInvoices.Simple()), packet));

        Assert.Equal(PdfMetadataStatus.Incomplete, report.Status);
        Assert.Equal([ConformanceLevel, DocumentFileName, DocumentType, PdfMetadataField.Version],
            report.Checks.Where(x => x.Outcome == PdfMetadataOutcome.Missing).Select(x => x.Field));
    }

    [Fact]
    public void Contradicting_labels_in_one_packet_are_a_mismatch()
    {
        var packet = InvoiceAttachments.Packet(Labels("factur-x.xml", "EN 16931") + Labels("other.xml", "BASIC"));

        var report = HybridPdf.CheckMetadata(OneInvoice(CiiWriter.ToBytes(TestInvoices.Simple()), packet));

        Assert.Equal(PdfMetadataStatus.Contradictory, report.Status);
        Assert.Equal("EN 16931, BASIC", report.Checks.Single(x => x.Field == ConformanceLevel).Actual);
        Assert.Equal("factur-x.xml, other.xml", report.Checks.Single(x => x.Field == DocumentFileName).Actual);
    }

    [Fact]
    public void The_xmp_may_use_any_name_of_the_attachment_and_another_spelling_of_the_level()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var alias = InvoiceAttachments.WithCandidates(s_carrier, xml, xml, Labelled("RE-1.xml", "EN16931"), secondName: null, firstUnicodeName: "RE-1.xml");
        var other = InvoiceAttachments.WithCandidates(s_carrier, xml, xml, Labelled("RE-2.xml", "EN 16931"), secondName: null, firstUnicodeName: "RE-1.xml");

        var report = HybridPdf.CheckMetadata(alias);
        Assert.Equal(PdfMetadataStatus.Consistent, report.Status);
        Assert.Equal(IssueSeverity.Information, report.Findings.Single(x => x.Field == ConformanceLevel).Severity);
        Assert.Equal(PdfMetadataOutcome.Mismatch, HybridPdf.CheckMetadata(other).Checks.Single(x => x.Field == DocumentFileName).Outcome);
    }

    [Theory]
    [InlineData("MINIMUM", "xrechnung.xml", PdfMetadataStatus.Contradictory, null)]
    [InlineData("EN 16931", "factur-x.xml", PdfMetadataStatus.Incomplete, PdfMetadataOutcome.Match)]
    [InlineData("EN 16931", "xrechnung.xml", PdfMetadataStatus.Incomplete, PdfMetadataOutcome.Match)]
    [InlineData("XRECHNUNG", "factur-x.xml", PdfMetadataStatus.Contradictory, PdfMetadataOutcome.Mismatch)]
    public void An_unknown_XRechnung_identifier_still_rules_out_other_labels(
        string level, string fileName, PdfMetadataStatus status, PdfMetadataOutcome? name)
    {
        var xml = CiiWriter.ToBytes(Invoice("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_2.3"));
        var report = HybridPdf.CheckMetadata(InvoiceAttachments.WithCandidates(s_carrier, xml, xml, Labelled(fileName, level),
            secondName: null, treeName: fileName, firstName: fileName));

        Assert.Equal(status, report.Status);
        Assert.Equal(name ?? PdfMetadataOutcome.Match, report.Checks.Single(x => x.Field == AttachmentName).Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\" dc:format=\"application/pdf\"/>")]
    public void The_ZUGFeRD_2_0_name_without_a_label_is_not_a_contradiction(string? description)
    {
        var xml = CiiWriter.ToBytes(Invoice("urn:cen.eu:en16931:2017#compliant#urn:zugferd.de:2p0:basic"));
        var report = HybridPdf.CheckMetadata(InvoiceAttachments.WithCandidates(s_carrier, xml, xml,
            description is null ? null : InvoiceAttachments.Packet(description),
            secondName: null, treeName: "zugferd-invoice.xml", firstName: "zugferd-invoice.xml"));

        Assert.Equal(PdfMetadataStatus.Incomplete, report.Status);
        Assert.Equal(PdfMetadataOutcome.NotAssessed, report.Checks.Single(x => x.Field == AttachmentName).Outcome);
    }

    [Fact]
    public void Empty_labels_are_missing_and_two_spellings_of_the_level_are_information()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var empty = HybridPdf.CheckMetadata(OneInvoice(xml, InvoiceAttachments.Packet(
            "<rdf:Description><fx:ConformanceLevel/><fx:DocumentFileName/><fx:DocumentType/><fx:Version/></rdf:Description>")));
        var spellings = HybridPdf.CheckMetadata(OneInvoice(xml, InvoiceAttachments.Packet(
            Labels("factur-x.xml", "EN 16931") + "<rdf:Description zf:ConformanceLevel=\"EN16931\"/>")));

        Assert.Equal(PdfMetadataStatus.Incomplete, empty.Status);
        Assert.Equal(4, empty.Checks.Count(x => x.Outcome == PdfMetadataOutcome.Missing));
        Assert.Equal(PdfMetadataStatus.Consistent, spellings.Status);
        Assert.Equal(IssueSeverity.Information, spellings.Checks.Single(x => x.Field == ConformanceLevel).Severity);
    }

    [Fact]
    public void Only_the_names_of_the_selected_attachment_count()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var pdf = CarrierPatch.Apply(s_carrier, patch =>
        {
            var embedded = patch.Builder.AddObject(InvoiceAttachments.FileSpecification(patch, "factur-x.xml", xml));
            var external = patch.Builder.AddObject(InvoiceAttachments.FileSpecification(patch, "factur-x.xml", null, "RE-2.xml"));
            patch.ChangeCatalog(catalog => patch.WithMetadata(catalog.With(NameToken.Af, new ArrayToken([embedded, external])), Labelled("RE-2.xml", "EN 16931"), false));
        });

        Assert.Equal(PdfMetadataOutcome.Mismatch, HybridPdf.CheckMetadata(pdf).Checks.Single(x => x.Field == DocumentFileName).Outcome);
    }

    [Fact]
    public void Any_name_of_the_attachment_can_be_the_one_of_its_profile()
    {
        var xml = CiiWriter.ToBytes(Invoice(InvoiceProfiles.XRechnung.SpecificationIdentifier));
        var report = HybridPdf.CheckMetadata(InvoiceAttachments.WithCandidates(s_carrier, xml, xml, Labelled("xrechnung.xml", "XRECHNUNG"),
            secondName: null, treeName: "factur-x.xml", firstName: "xrechnung.xml"));

        Assert.Equal(PdfMetadataStatus.Consistent, report.Status);
        Assert.Equal("xrechnung.xml", report.Checks.Single(x => x.Field == AttachmentName).Actual);
    }

    [Theory]
    [InlineData("alternative", PdfMetadataOutcome.Mismatch)]
    [InlineData("Unspecified", PdfMetadataOutcome.NotAssessed)]
    [InlineData(null, PdfMetadataOutcome.Missing)]
    public void An_undefined_relationship_differs_from_none(string? value, PdfMetadataOutcome outcome)
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var pdf = CarrierPatch.Apply(s_carrier, patch =>
        {
            var file = InvoiceAttachments.FileSpecification(patch, "factur-x.xml", xml).Without(NameToken.AfRelationship);
            file = value is null ? file : file.With(NameToken.AfRelationship, NameToken.Create(value));
            patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([patch.Builder.AddObject(file)])));
        });

        // The verdict doesn't depend on the labels: neither without XMP nor with an older ZUGFeRD block.
        var packet = InvoiceAttachments.Packet("<rdf:Description zf:ConformanceLevel=\"EN 16931\"/>");
        var older = CarrierPatch.Apply(pdf, patch => patch.ChangeCatalog(catalog => patch.WithMetadata(catalog, packet, false)));
        foreach (var bytes in value == "Unspecified" ? [pdf] : new[] { pdf, older })
        {
            var check = HybridPdf.CheckMetadata(bytes).Checks.Single(x => x.Field == Relationship);
            Assert.Equal((outcome, IssueSeverity.Warning, value), (check.Outcome, check.Severity, check.Actual));
        }
    }

    [Fact]
    public void An_ambiguous_or_missing_invoice_is_not_checkable()
    {
        var first = CiiWriter.ToBytes(TestInvoices.Simple());
        var second = CiiWriter.ToBytes(TestInvoices.MultiRate());
        var ambiguous = HybridPdf.CheckMetadata(InvoiceAttachments.WithCandidates(s_carrier, first, second, packet: null));
        var none = HybridPdf.CheckMetadata(s_carrier);

        Assert.Equal((PdfMetadataStatus.NotCheckable, null, 2), (ambiguous.Status, ambiguous.AttachmentName, ambiguous.CompetingFileNames.Count));
        Assert.Equal((PdfMetadataStatus.NotCheckable, null, 0), (none.Status, none.AttachmentName, none.CompetingFileNames.Count));
        Assert.Empty(ambiguous.Checks);
        Assert.Single(none.Notices);
    }

    [Fact]
    public void Consistent_labels_do_not_stand_for_visible_text()
    {
        var pdf = HybridPdf.Create(CarrierFactory.Classic(), TestInvoices.Simple(), s_options);

        Assert.Equal(PdfMetadataStatus.Consistent, HybridPdf.CheckMetadata(pdf).Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, HybridPdf.CheckConsistency(pdf).NotCheckableReason);
    }

    [Fact]
    public void An_attachment_outside_the_associated_files_is_incomplete()
    {
        var hybrid = HybridPdf.Create(s_carrier, TestInvoices.Simple(), s_options);
        var pdf = CarrierPatch.Apply(hybrid, patch => patch.ChangeCatalog(catalog => catalog.Without(NameToken.Af)));

        var report = HybridPdf.CheckMetadata(pdf);

        Assert.Equal(PdfMetadataStatus.Incomplete, report.Status);
        Assert.Equal((AssociatedFile, PdfMetadataOutcome.Missing), (Assert.Single(report.Findings).Field, report.Findings[0].Outcome));
    }

    private static Invoice Invoice(string identifier) => TestInvoices.Simple() with { SpecificationIdentifier = identifier };

    private static PdfMetadataReport Check(HybridPdfOptions options, string identifier = "urn:cen.eu:en16931:2017") =>
        HybridPdf.CheckMetadata(HybridPdf.Create(s_carrier, Invoice(identifier), options));

    private static byte[] WithOversizedXmp(byte[] pdf) => CarrierPatch.Apply(pdf, patch =>
    {
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
        {
            var block = new byte[1024 * 1024];
            for (var i = 0; i < 65; i++)
            {
                zlib.Write(block);
            }
        }

        var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.Metadata).With(NameToken.Subtype, NameToken.Xml)
            .With(NameToken.Filter, NameToken.FlateDecode);
        var metadata = patch.Builder.AddObject(new StreamToken(header, data.ToArray()));
        patch.ChangeCatalog(catalog => catalog.With(NameToken.Metadata, metadata));
    });

    private static string Labelled(string fileName, string level) => InvoiceAttachments.Packet(Labels(fileName, level));

    private static string Labels(string fileName, string level) =>
        $"<rdf:Description fx:DocumentType=\"INVOICE\" fx:DocumentFileName=\"{fileName}\" fx:Version=\"1.0\" fx:ConformanceLevel=\"{level}\"/>";

    private static byte[] OneInvoice(byte[] xml, string? packet) =>
        InvoiceAttachments.WithCandidates(s_carrier, xml, xml, packet, secondName: null);
}
