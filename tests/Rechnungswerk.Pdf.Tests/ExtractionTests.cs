using Rechnungswerk.Cii;
using Rechnungswerk.Pdf.Tests.Carriers;
using Rechnungswerk.Tests;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Rechnungswerk.Pdf.Tests;

/// <summary>Extraction from PDFs made by other writers: every historical file name, in any case, in either place.</summary>
public sealed class ExtractionTests
{
    private static readonly byte[] s_xml = CiiWriter.ToBytes(TestInvoices.Simple());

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
    public void Invoice_only_in_the_associated_files_is_found()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var stream = patch.Builder.AddObject(new StreamToken(
                new DictionaryToken(new Dictionary<NameToken, IToken>
                {
                    [NameToken.Type] = NameToken.EmbeddedFile,
                    [NameToken.Subtype] = NameToken.Create("text/xml"),
                }),
                s_xml));
            var specification = patch.Builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Filespec,
                [NameToken.F] = new StringToken("Factur-X.xml"),
                [NameToken.Uf] = new StringToken("Factur-X.xml"),
                [NameToken.AfRelationship] = NameToken.Create("Data"),
                [NameToken.Ef] = new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.F] = stream }),
            }));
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
}
