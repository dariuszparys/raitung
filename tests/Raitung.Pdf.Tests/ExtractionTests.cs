using System.Text;
using Raitung.Cii;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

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

    [Fact]
    public void Factur_x_name_wins_over_older_names()
    {
        var older = "<rsm:CrossIndustryDocument/>"u8.ToArray();
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            patch.Builder.AddEmbeddedFile("ZUGFeRD-invoice.xml", older, new EmbeddedFileOptions { MimeType = "text/xml" });
            patch.Builder.AddEmbeddedFile("factur-x.xml", s_xml, new EmbeddedFileOptions { MimeType = "text/xml" });
        });

        var extracted = HybridPdf.Extract(pdf);

        Assert.Equal("factur-x.xml", extracted?.FileName);
        Assert.Equal(s_xml, extracted?.Xml.ToArray());
    }

    [Theory]
    [InlineData("<rdf:Description><fx:DocumentFileName>factur-x.xml</fx:DocumentFileName></rdf:Description>", FacturX)]
    [InlineData("<rdf:Description><fx:DocumentFileName>ZUGFeRD-invoice.xml</fx:DocumentFileName></rdf:Description>", Zugferd)]
    [InlineData("<rdf:Description zf:DocumentFileName='ZUGFeRD-invoice.xml'/>", Zugferd)]
    [InlineData("<rdf:Description fx:DocumentFileName='ZUGFERD-INVOICE.XML'/>", Zugferd)]
    public void Xmp_selects_the_declared_payload(string description, string expectedName)
    {
        var pdf = WithCandidates(Packet(description));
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
        Assert.Equal(s_xml, HybridPdf.Extract(pdf)?.Xml.ToArray());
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

    [Fact]
    public void Direct_associated_invoice_can_be_selected_alongside_an_external_reference()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var embedded = FileSpecification(patch, Zugferd, s_xml);
            var external = patch.Builder.AddObject(FileSpecification(patch, FacturX, null));
            patch.ChangeCatalog(catalog => catalog.Without(NameToken.Metadata)
                .With(NameToken.Af, new ArrayToken([embedded, external])));
        });

        var result = HybridPdf.ExtractWithXmp(pdf);

        Assert.Empty(result.CompetingFileNames);
        Assert.NotNull(result.Invoice);
        Assert.Equal(Zugferd, result.Invoice.FileName);
        Assert.Equal(s_xml, result.Invoice.Xml.ToArray());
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

    private static string Packet(string description) => $"""
        <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"
                 xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#"
                 xmlns:zf="urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#">
          {description}
        </rdf:RDF>
        """;

    private static byte[] WithCandidates(string? packet, string? secondName = Zugferd, string treeName = FacturX,
        string firstName = FacturX, string? firstUnicodeName = null, bool secondIsExternal = false) =>
        CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var first = patch.Builder.AddObject(FileSpecification(patch, firstName, s_xml, firstUnicodeName));
            var tree = DictionaryToken.Empty.With(NameToken.Names, new ArrayToken([new StringToken(treeName), first]));
            var files = new List<IToken> { first };
            if (secondName is not null)
            {
                files.Add(patch.Builder.AddObject(FileSpecification(patch, secondName, secondIsExternal ? null : s_otherXml)));
            }

            var catalog = patch.Catalog.Without(NameToken.Metadata)
                .With(NameToken.Names, DictionaryToken.Empty.With(NameToken.EmbeddedFiles, tree))
                .With(NameToken.Af, new ArrayToken(files));
            if (packet is not null)
            {
                var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.Metadata).With(NameToken.Subtype, NameToken.Xml);
                var metadata = patch.Builder.AddObject(new StreamToken(header, Encoding.UTF8.GetBytes(packet)));
                catalog = catalog.With(NameToken.Metadata, metadata);
            }

            patch.ChangeCatalog(_ => catalog);
        });

    private static DictionaryToken FileSpecification(CarrierPatch patch, string name, byte[]? xml, string? unicodeName = null)
    {
        var specification = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Filespec,
            [NameToken.F] = new StringToken(name),
            [NameToken.Uf] = new StringToken(unicodeName ?? name),
            [NameToken.AfRelationship] = NameToken.Create("Data"),
        });
        if (xml is not null)
        {
            var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile).With(NameToken.Subtype, NameToken.Create("text/xml"));
            var stream = patch.Builder.AddObject(new StreamToken(header, xml));
            specification = specification.With(NameToken.Ef, DictionaryToken.Empty.With(NameToken.F, stream));
        }

        return specification;
    }
}
