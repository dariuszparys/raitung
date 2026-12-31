using System.IO.Compression;
using System.Text;
using Raitung.Cii;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;
using static Raitung.Pdf.Tests.Carriers.InvoiceAttachments;

namespace Raitung.Pdf.Tests;

/// <summary>Extraction from PDFs made by other writers: every historical file name, in any case, in either place.</summary>
public sealed class ExtractionTests
{
    private static readonly byte[] s_xml = CiiWriter.ToBytes(TestInvoices.Simple());
    private static readonly byte[] s_otherXml = CiiWriter.ToBytes(TestInvoices.MultiRate());
    private const string FacturX = "factur-x.xml";
    private const string Zugferd = "ZUGFeRD-invoice.xml";

    [Theory]
    [InlineData("factur-x.xml")]
    [InlineData("zugferd-invoice.xml")]
    [InlineData("ZUGFeRD-invoice.xml")]
    [InlineData("xrechnung.xml")]
    [InlineData("FACTUR-X.XML")]
    [InlineData("XRechnung.xml")]
    public void Invoice_in_the_embedded_files_tree_is_found_by_name(string fileName)
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
            patch.Builder.AddEmbeddedFile(fileName, s_xml, new EmbeddedFileOptions { MimeType = "text/xml" }));

        var extracted = HybridPdf.Extract(pdf);

        Assert.NotNull(extracted);
        Assert.Equal(fileName, extracted.FileName);
        Assert.False(extracted.IsAssociatedFile);
        Assert.Equal(s_xml, extracted.Xml.ToArray());
        Assert.Equal(TestInvoices.Simple(), extracted.ReadInvoice());
    }

    [Fact]
    public void A_compressed_invoice_requiring_a_preset_dictionary_is_unreadable()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var header = DictionaryToken.Empty.With("Type", NameToken.EmbeddedFile).With("Filter", NameToken.Create("FlateDecode"));
            var stream = patch.Builder.AddObject(new StreamToken(header, CarrierFactory.PresetDictionaryData()));
            var specification = FileSpecification(patch, FacturX, null).With("EF", DictionaryToken.Empty.With("F", stream));
            patch.ChangeCatalog(catalog => catalog.With("AF", new ArrayToken([patch.Builder.AddObject(specification)])));
        });

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(error.Problems).Kind);
        Assert.Equal(error.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.ExtractWithXmp(pdf)).Problems);
        Assert.Equal(error.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistency(pdf)).Problems);
    }

    /// <summary>ZUGFeRD-csharp ends the compressed invoice without its four-byte checksum.</summary>
    [Fact]
    public void A_compressed_invoice_without_its_checksum_is_read()
    {
        var pdf = WithCompressedInvoice(data => data[..^4]);

        var extracted = HybridPdf.Extract(pdf);

        Assert.NotNull(extracted);
        Assert.Equal(s_xml, extracted.Xml.ToArray());
        Assert.Equal(s_xml, HybridPdf.ExtractWithXmp(pdf).Invoice?.Xml.ToArray());
        Assert.Equal(s_xml, HybridPdf.ExtractWithXmp(pdf, s_xml.Length, TestContext.Current.CancellationToken).Invoice?.Xml.ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(100)]
    public void A_compressed_invoice_that_is_cut_off_elsewhere_is_unreadable(int missingBytes)
    {
        var pdf = WithCompressedInvoice(data => data[..^missingBytes]);

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(error.Problems).Kind);
        var limited = Assert.Throws<HybridPdfException>(() =>
            HybridPdf.ExtractWithXmp(pdf, s_xml.Length, TestContext.Current.CancellationToken));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(limited.Problems).Kind);
    }

    [Fact]
    public void A_compressed_invoice_with_a_wrong_checksum_is_unreadable()
    {
        var pdf = WithCompressedInvoice(data => [.. data[..^1], (byte)(data[^1] ^ 1)]);

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf));

        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(error.Problems).Kind);
    }

    [Fact]
    public void Invoice_only_in_the_associated_files_is_found()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var specification = patch.Builder.AddObject(FileSpecification(patch, "Factur-X.xml", s_xml));
            patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([specification])));
        });

        var extracted = HybridPdf.Extract(pdf);

        Assert.NotNull(extracted);
        Assert.Equal("Factur-X.xml", extracted.FileName);
        Assert.True(extracted.IsAssociatedFile);
        Assert.Equal(AttachmentRelationship.Data, extracted.Relationship);
        Assert.Equal(s_xml, extracted.Xml.ToArray());
    }

    [Theory]
    [InlineData("Alternative", AttachmentRelationship.Alternative)]
    [InlineData("Data", AttachmentRelationship.Data)]
    [InlineData("Source", AttachmentRelationship.Source)]
    [InlineData("Supplement", AttachmentRelationship.Supplement)]
    [InlineData("Unspecified", AttachmentRelationship.Unspecified)]
    [InlineData("data", null)]
    [InlineData("1", null)]
    [InlineData("999", null)]
    [InlineData("Data,Source", null)]
    public void Only_exact_PDF_relationship_names_have_a_known_meaning(string name, AttachmentRelationship? expected)
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var file = FileSpecification(patch, FacturX, s_xml).With(NameToken.AfRelationship, NameToken.Create(name));
            patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([patch.Builder.AddObject(file)])));
        });

        var byName = HybridPdf.Extract(pdf);
        var withXmp = HybridPdf.ExtractWithXmp(pdf).Invoice;
        Assert.NotNull(byName);
        Assert.NotNull(withXmp);
        Assert.Equal(expected, byName.Relationship);
        Assert.Equal(expected, withXmp.Relationship);
    }

    [Fact]
    public void Several_invoices_without_xmp_are_refused_with_their_names()
    {
        var older = "<rsm:CrossIndustryDocument/>"u8.ToArray();
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            patch.Builder.AddEmbeddedFile("ZUGFeRD-invoice.xml", older, new EmbeddedFileOptions { MimeType = "text/xml" });
            patch.Builder.AddEmbeddedFile("factur-x.xml", s_xml, new EmbeddedFileOptions { MimeType = "text/xml" });
        });

        var failure = Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf));
        Assert.Equal(PdfProblemKind.AmbiguousInvoice, Assert.Single(failure.Problems).Kind);
        Assert.EndsWith(": factur-x.xml, ZUGFeRD-invoice.xml.", failure.Message, StringComparison.Ordinal);
        Assert.False(failure.IsLimitExceeded);
        Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(new MemoryStream(pdf)));
        Assert.Equal(PdfConsistencyNotCheckableReason.AmbiguousInvoice, HybridPdf.CheckConsistency(pdf).NotCheckableReason);
    }

    [Fact]
    public void One_invoice_registered_by_two_specifications_is_found()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            patch.Builder.AddEmbeddedFile(FacturX, s_xml, new EmbeddedFileOptions { MimeType = "text/xml" });
            var associated = patch.Builder.AddObject(FileSpecification(patch, FacturX, s_xml));
            patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([associated])));
        });

        Assert.Equal(s_xml, HybridPdf.Extract(pdf)?.Xml.ToArray());
        Assert.Empty(HybridPdf.ExtractWithXmp(pdf).CompetingFileNames);
        Assert.NotEqual(PdfConsistencyNotCheckableReason.AmbiguousInvoice, HybridPdf.CheckConsistency(pdf).NotCheckableReason);
    }

    [Theory]
    [InlineData("<rdf:Description><fx:DocumentFileName>factur-x.xml</fx:DocumentFileName></rdf:Description>", FacturX)]
    [InlineData("<rdf:Description><fx:DocumentFileName>ZUGFeRD-invoice.xml</fx:DocumentFileName></rdf:Description>", Zugferd)]
    [InlineData("<rdf:Description zf:DocumentFileName='ZUGFeRD-invoice.xml'/>", Zugferd)]
    [InlineData("<rdf:Description fx:DocumentFileName='ZUGFERD-INVOICE.XML'/>", Zugferd)]
    [InlineData("<rdf:Description fx:DocumentFileName='ZUGFeRD-invoice.xml'/>", Zugferd, true)]
    public void Xmp_selects_the_declared_payload(string description, string expectedName, bool indirectNames = false)
    {
        var pdf = WithCandidates(Packet(description), indirectNames: indirectNames);
        using var stream = new MemoryStream(pdf);

        foreach (var result in new[] { HybridPdf.ExtractWithXmp(pdf), HybridPdf.ExtractWithXmp(stream) })
        {
            Assert.Empty(result.CompetingFileNames);
            Assert.NotNull(result.Invoice);
            Assert.Equal(expectedName, result.Invoice.FileName);
            Assert.Equal(expectedName == FacturX ? s_xml : s_otherXml, result.Invoice.Xml.ToArray());
            Assert.True(result.Invoice.IsAssociatedFile);
            Assert.Equal(AttachmentRelationship.Data, result.Invoice.Relationship);
        }

        Assert.Equal(0, stream.Position);
        Assert.Equal(expectedName, HybridPdf.Extract(pdf)?.FileName);
        Assert.Equal(expectedName == FacturX ? s_xml : s_otherXml, HybridPdf.Extract(pdf)?.Xml.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<rdf:Description/>")]
    [InlineData("<rdf:Description fx:DocumentFileName='unmatched.xml'/>")]
    [InlineData("<rdf:Description xmlns:other='urn:example' other:DocumentFileName='factur-x.xml'/>")]
    [InlineData("<rdf:Description fx:DocumentFileName='factur-x.xml' zf:DocumentFileName='ZUGFeRD-invoice.xml'/>")]
    [InlineData("<broken")]
    public void Unresolved_xmp_reports_each_competing_specification(string? description)
    {
        var pdf = WithCandidates(description is null ? null : Packet(description));

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Null(result.Invoice);
        Assert.Equal([FacturX, Zugferd], result.CompetingFileNames.ToArray());
    }

    [Fact]
    public void File_in_both_name_tree_and_associated_files_counts_once_without_xmp()
    {
        var result = HybridPdf.ExtractWithXmp(WithCandidates(packet: null, secondName: null));

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(FacturX, result.Invoice.FileName);
        Assert.True(result.Invoice.IsAssociatedFile);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Zugferd)]
    public void External_file_reference_does_not_compete_with_an_embedded_invoice(string? declared)
    {
        var pdf = WithCandidates(declared is null ? null : Packet($"<rdf:Description fx:DocumentFileName='{declared}'/>"),
            secondIsExternal: true);

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(FacturX, result.Invoice.FileName);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_preferred_external_reference_is_skipped(bool direct)
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var embedded = FileSpecification(patch, Zugferd, s_xml);
            var external = patch.Builder.AddObject(FileSpecification(patch, FacturX, null));
            patch.ChangeCatalog(catalog => catalog.Without(NameToken.Metadata)
                .With(NameToken.Af, new ArrayToken([direct ? embedded : patch.Builder.AddObject(embedded), external])));
        });

        Assert.Equal(s_xml, HybridPdf.Extract(pdf)?.Xml.ToArray());
        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(Zugferd, result.Invoice.FileName);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
    }

    [Fact]
    public void Association_then_the_matching_tree_position_break_ties_between_specifications()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var later = patch.Builder.AddObject(FileSpecification(patch, "invoice.xml", s_otherXml));
            var earlier = patch.Builder.AddObject(FileSpecification(patch, "FACTUR-X.XML", s_xml));
            var unassociated = patch.Builder.AddObject(FileSpecification(patch, "Factur-X.xml", s_otherXml));
            var tree = DictionaryToken.Empty.With(NameToken.Names, new ArrayToken([
                new StringToken("a"), later, new StringToken("b"), unassociated,
                new StringToken("c"), earlier, new StringToken(FacturX), later,
            ]));
            patch.ChangeCatalog(catalog => catalog.Without(NameToken.Metadata)
                .With(NameToken.Names, DictionaryToken.Empty.With(NameToken.EmbeddedFiles, tree))
                .With(NameToken.Af, new ArrayToken([later, earlier])));
        });

        Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf));
        var result = HybridPdf.ExtractWithXmp(pdf);
        Assert.Null(result.Invoice);
        Assert.Equal(["FACTUR-X.XML", FacturX, "Factur-X.xml"], result.CompetingFileNames.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Xmp_can_select_a_lower_ranked_file_without_decoding_the_broken_first_choice(bool direct)
    {
        var pdf = WithUnreadableCandidate(direct, unreadable: FacturX, declared: Zugferd);
        Assert.Equal(s_otherXml, HybridPdf.Extract(pdf)?.Xml.ToArray());

        var result = HybridPdf.ExtractWithXmp(pdf);
        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(Zugferd, result.Invoice.FileName);
        Assert.Equal(s_otherXml, result.Invoice.Xml.ToArray());
        Assert.True(result.Invoice.IsAssociatedFile);
        Assert.Equal(AttachmentRelationship.Data, result.Invoice.Relationship);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unreadable_xmp_choice_never_falls_back_to_the_default_invoice(bool direct)
    {
        var pdf = WithUnreadableCandidate(direct, unreadable: Zugferd, declared: Zugferd);
        var failure = Assert.Throws<HybridPdfException>(() => HybridPdf.ExtractWithXmp(pdf));
        Assert.Equal(failure.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf)).Problems);
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(failure.Problems).Kind);
        Assert.Equal(failure.Problems, Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistencyWithXmp(pdf)).Problems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ambiguity_needs_no_decoding_when_stream_headers_confirm_both_payloads(bool direct)
    {
        var pdf = WithUnreadableCandidate(direct, unreadable: Zugferd, declared: null);
        var result = HybridPdf.ExtractWithXmp(pdf);
        Assert.Null(result.Invoice);
        Assert.Equal([FacturX, Zugferd], result.CompetingFileNames.ToArray());
    }

    [Fact]
    public void An_inconclusive_stream_header_still_requires_a_payload_probe()
    {
        var pdf = WithUnreadableCandidate(direct: true, unreadable: Zugferd, declared: null, includeMediaType: false);
        var failure = Assert.Throws<HybridPdfException>(() => HybridPdf.ExtractWithXmp(pdf));
        Assert.Equal(PdfProblemKind.Unreadable, Assert.Single(failure.Problems).Kind);
    }

    [Fact]
    public void Distinct_specifications_with_the_same_declared_name_remain_ambiguous()
    {
        var pdf = WithCandidates(Packet("<rdf:Description fx:DocumentFileName='factur-x.xml'/>"), secondName: FacturX);

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Null(result.Invoice);
        Assert.Equal([FacturX, FacturX], result.CompetingFileNames.ToArray());
    }

    [Theory]
    [InlineData("xrechnung.xml")]
    [InlineData("invoice-42.xml")]
    public void Xmp_can_select_a_specification_by_its_name_tree_alias(string alias)
    {
        var pdf = WithCandidates(Packet($"<rdf:Description fx:DocumentFileName='{alias}'/>"), treeName: alias);

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(alias, result.Invoice.FileName);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
    }

    [Theory]
    [InlineData("invoice-42.xml")]
    [InlineData("Rechnung-42.xml")]
    public void Recognized_tree_key_makes_both_filespec_names_eligible_for_xmp(string declared)
    {
        var pdf = WithCandidates(Packet($"<rdf:Description fx:DocumentFileName='{declared}'/>"),
            firstName: "invoice-42.xml", firstUnicodeName: "Rechnung-42.xml");

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(declared, result.Invoice.FileName);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
    }

    [Fact]
    public void No_recognized_attachment_gives_an_empty_result()
    {
        var result = HybridPdf.ExtractWithXmp(CarrierFactory.ExistingAttachment());

        Assert.Null(result.Invoice);
        Assert.Empty(result.CompetingFileNames);
    }

    [Fact]
    public void A_custom_budget_keeps_external_and_ambiguous_specifications_distinct()
    {
        var external = WithCandidates(packet: null, secondIsExternal: true);
        var selected = HybridPdf.ExtractWithXmp(external, s_xml.Length, TestContext.Current.CancellationToken);
        Assert.Equal(s_xml, selected.Invoice!.Xml.ToArray());
        var ambiguous = WithUnreadableCandidate(direct: true, unreadable: Zugferd, declared: null);
        var result = HybridPdf.ExtractWithXmp(ambiguous, 1, TestContext.Current.CancellationToken);
        Assert.Equal([FacturX, Zugferd], result.CompetingFileNames.ToArray());
        Assert.Null(result.Invoice);
    }

    [Fact]
    public void A_bounded_extraction_preserves_the_Unicode_payload_preference()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile);
            var first = patch.Builder.AddObject(new StreamToken(header, s_xml));
            var unicode = patch.Builder.AddObject(new StreamToken(header, s_otherXml));
            var payloads = DictionaryToken.Empty.With(NameToken.F, first).With(NameToken.Uf, unicode);
            var specification = FileSpecification(patch, FacturX, null).With(NameToken.Ef, payloads);
            patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([patch.Builder.AddObject(specification)])));
        });

        Assert.Equal(s_otherXml, HybridPdf.ExtractWithXmp(pdf).Invoice!.Xml.ToArray());
        Assert.Equal(s_otherXml, HybridPdf.ExtractWithXmp(pdf, s_otherXml.Length, TestContext.Current.CancellationToken).Invoice!.Xml.ToArray());
        var exceeded = Assert.Throws<HybridPdfException>(() =>
            HybridPdf.ExtractWithXmp(pdf, s_otherXml.Length - 1, TestContext.Current.CancellationToken));
        Assert.True(exceeded.IsLimitExceeded);
    }

    [Fact]
    public void Bounds_and_cancellation_are_checked_before_reading_PDF_syntax()
    {
        var input = ReadOnlyMemory<byte>.Empty;
        Assert.Throws<ArgumentOutOfRangeException>("maximumXmlBytes", () =>
            HybridPdf.ExtractWithXmp(input, 0, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>("maximumXmlBytes", () =>
            HybridPdf.ExtractWithXmp(input, (64 << 20) + 1, TestContext.Current.CancellationToken));
        var token = new CancellationToken(canceled: true);
        var error = Assert.Throws<OperationCanceledException>(() => HybridPdf.ExtractWithXmp(input, 1, token));
        Assert.Equal(token, error.CancellationToken);
    }

    private static byte[] WithCompressedInvoice(Func<byte[], byte[]> change)
    {
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(s_xml);
        }

        return CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var header = DictionaryToken.Empty.With("Type", NameToken.EmbeddedFile).With("Filter", NameToken.Create("FlateDecode"));
            var stream = patch.Builder.AddObject(new StreamToken(header, change(data.ToArray())));
            var specification = FileSpecification(patch, FacturX, null).With("EF", DictionaryToken.Empty.With("F", stream));
            patch.ChangeCatalog(catalog => catalog.With("AF", new ArrayToken([patch.Builder.AddObject(specification)])));
        });
    }

    private static byte[] WithUnreadableCandidate(bool direct, string unreadable, string? declared, bool includeMediaType = true) =>
        CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            IToken Candidate(string name, byte[] xml)
            {
                var specification = FileSpecification(patch, name, name == unreadable ? null : xml);
                if (name == unreadable)
                {
                    var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile)
                        .With("Filter", NameToken.Create("FlateDecode"));
                    if (includeMediaType)
                    {
                        header = header.With(NameToken.Subtype, NameToken.Create("text/xml"));
                    }
                    var stream = patch.Builder.AddObject(new StreamToken(header, CarrierFactory.PresetDictionaryData()));
                    specification = specification.With("EF", DictionaryToken.Empty.With("F", stream));
                }

                return direct ? specification : patch.Builder.AddObject(specification);
            }

            var files = new ArrayToken([Candidate(FacturX, s_xml), Candidate(Zugferd, s_otherXml)]);
            var catalog = patch.Catalog.Without(NameToken.Metadata).With(NameToken.Af, files);
            if (declared is not null)
            {
                var packet = Packet($"<rdf:Description fx:DocumentFileName='{declared}'/>");
                catalog = patch.WithMetadata(catalog, packet, indirectNames: false);
            }

            patch.ChangeCatalog(_ => catalog);
        });

    private static byte[] WithCandidates(string? packet, string? secondName = Zugferd, string treeName = FacturX,
        string firstName = FacturX, string? firstUnicodeName = null, bool secondIsExternal = false, bool indirectNames = false) =>
        InvoiceAttachments.WithCandidates(CarrierFactory.Simple(), s_xml, s_otherXml,
            packet, secondName, treeName, firstName, firstUnicodeName, secondIsExternal, indirectNames);
}
