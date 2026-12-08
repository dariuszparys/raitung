#if RAITUNG_BLATTKERN
using Raitung.Pdf.Internal;
using Raitung.Pdf.Tests.Carriers;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

public sealed class BlattkernExtractionTests
{
    private static readonly byte[] s_first = "<first/>"u8.ToArray();
    private static readonly byte[] s_second = "<second/>"u8.ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Verified_invoice_yields_the_original_filename_and_bytes(bool preferBlattkern)
    {
        var pdf = PilotFile("reports", "invoice.pdf");
        var xml = PilotFile("fixtures", "factur-x.xml");

        AssertInvoice(HybridPdf.Extract(pdf), "factur-x.xml", xml, associated: true);
        var invoice = HybridPdf.Extract(pdf, preferBlattkern, out var usedBlattkern);
        Assert.Equal(preferBlattkern, usedBlattkern);
        AssertInvoice(invoice, "factur-x.xml", xml, associated: true);
    }

    [Fact]
    public void Verified_empty_carrier_yields_null_from_Blattkern()
    {
        var carrier = PilotFile("fixtures", "carrier.pdf");

        Assert.Null(HybridPdf.Extract(carrier));
        Assert.Null(HybridPdf.Extract(carrier, preferBlattkern: true, out var usedBlattkern));
        Assert.True(usedBlattkern);
    }

    [Fact]
    public void Stream_at_current_position_uses_the_verified_invoice()
    {
        var pdf = PilotFile("reports", "invoice.pdf");
        using var stream = new MemoryStream([0, .. pdf]) { Position = 1 };

        var invoice = HybridPdf.Extract(stream, preferBlattkern: true, out var usedBlattkern);

        Assert.True(usedBlattkern);
        AssertInvoice(invoice, "factur-x.xml", PilotFile("fixtures", "factur-x.xml"), associated: true);
    }

    [Fact]
    public void Appending_one_byte_to_the_verified_invoice_selects_the_existing_extractor()
    {
        byte[] pdf = [.. PilotFile("reports", "invoice.pdf"), (byte)'\n'];
        var xml = PilotFile("fixtures", "factur-x.xml");

        AssertInvoice(HybridPdf.Extract(pdf), "factur-x.xml", xml, associated: true);
        var invoice = HybridPdf.Extract(pdf, preferBlattkern: true, out var usedBlattkern);
        Assert.False(usedBlattkern);
        AssertInvoice(invoice, "factur-x.xml", xml, associated: true);
    }

    [Theory]
    [InlineData("z", "other.txt", " FaCtUr-X.XML ", "ZUGFeRD-invoice.xml", " FaCtUr-X.XML ")]
    [InlineData("z", " ZuGFeRD-invoice.XML ", "other.txt", "xrechnung.xml", " ZuGFeRD-invoice.XML ")]
    [InlineData("xRechnung.XML ", "other.txt", "other.txt", "attachment.txt", "xRechnung.XML ")]
    public void Historical_names_rank_before_association_and_keep_the_original_spelling(
        string treeName, string unicodeName, string fileName, string associatedName, string expectedName)
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var first = FileSpec(patch, associatedName, associatedName, s_first);
            var second = FileSpec(patch, fileName, unicodeName, s_second);
            SetAttachments(patch, [new StringToken("!"), first, new StringToken(treeName), second], [first]);
        });

        AssertSelection(pdf, expectedName, s_second, associated: false);
    }

    [Fact]
    public void Equally_ranked_catalog_AF_entry_wins_over_the_name_tree()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var tree = FileSpec(patch, "factur-x.xml", "other.txt", s_first);
            var catalog = FileSpec(patch, "other.txt", " FACTUR-X.xml ", s_second);
            SetAttachments(patch, [new StringToken("a"), tree], [catalog]);
        });

        AssertSelection(pdf, " FACTUR-X.xml ", s_second, associated: true);
    }

    [Fact]
    public void Tied_names_use_the_first_matching_tree_entry_across_filespec_aliases()
    {
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var first = FileSpec(patch, "one.bin", "one.bin", s_first);
            var second = FileSpec(patch, "two.bin", "FACTUR-X.XML", s_second);
            // The first Filespec only matches under its later alias, after the second Filespec matches at "b".
            SetAttachments(patch, [new StringToken("a"), first, new StringToken("b"), second, new StringToken("factur-x.xml"), first], []);
        });

        AssertSelection(pdf, "FACTUR-X.XML", s_second, associated: false);
    }

    private static byte[] PilotFile(string directory, string name)
    {
        var pilot = Environment.GetEnvironmentVariable("RAITUNG_BLATTKERN_PILOT")
            ?? throw new InvalidOperationException("Set RAITUNG_BLATTKERN_PILOT to the Blattkern checkout's pilot directory.");
        return File.ReadAllBytes(Path.Combine(pilot, directory, name));
    }

    private static void AssertSelection(byte[] pdf, string name, byte[] xml, bool associated)
    {
        AssertInvoice(HybridPdf.Extract(pdf), name, xml, associated);
        // Exercise the same selector as the two admitted PDFs without adding synthetic hashes to production.
        AssertInvoice(BlattkernInvoiceExtractor.Extract(pdf), name, xml, associated);
    }

    private static void AssertInvoice(EmbeddedInvoice? invoice, string name, byte[] xml, bool associated)
    {
        Assert.NotNull(invoice);
        Assert.Equal(name, invoice.FileName);
        Assert.Equal(xml, invoice.Xml.ToArray());
        Assert.Equal(associated, invoice.IsAssociatedFile);
        Assert.Equal(AttachmentRelationship.Alternative, invoice.Relationship);
    }

    private static IndirectReferenceToken FileSpec(CarrierPatch patch, string fileName, string unicodeName, byte[] xml)
    {
        var stream = patch.Builder.AddObject(new StreamToken(DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile), xml));
        return patch.Builder.AddObject(DictionaryToken.Empty
            .With(NameToken.Type, NameToken.Filespec)
            .With(NameToken.F, new StringToken(fileName))
            .With(NameToken.Uf, new StringToken(unicodeName))
            .With(NameToken.AfRelationship, NameToken.Create("Alternative"))
            .With(NameToken.Ef, DictionaryToken.Empty.With(NameToken.F, stream)));
    }

    private static void SetAttachments(CarrierPatch patch, IToken[] pairs, IToken[] associated)
    {
        var tree = DictionaryToken.Empty.With(NameToken.Names, new ArrayToken(pairs));
        patch.ChangeCatalog(catalog => catalog
            .With(NameToken.Names, DictionaryToken.Empty.With(NameToken.EmbeddedFiles, tree))
            .With(NameToken.Af, new ArrayToken(associated)));
    }
}
#endif
