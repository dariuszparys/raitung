using System.Text;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed class OpeningTests
{
    private static readonly InvoiceValidator Validator = new();

    [Theory]
    [InlineData("cii/simple.xml", InvoiceXmlSyntax.Cii)]
    [InlineData("ubl/simple.xml", InvoiceXmlSyntax.UblInvoice)]
    [InlineData("ubl/credit-note.xml", InvoiceXmlSyntax.UblCreditNote)]
    public void The_original_XML_is_owned_and_read_by_the_corresponding_reader(string file, InvoiceXmlSyntax syntax)
    {
        byte[] xml = [.. Encoding.UTF8.GetPreamble(), .. Fixtures.Read(file), .. "\r\n<!-- original -->"u8];
        var expected = syntax == InvoiceXmlSyntax.Cii ? CiiReader.Read(xml) : UblReader.Read(xml);
        var original = Validator.Validate(xml);

        foreach (var document in OpenBothWays(xml))
        {
            Assert.Equal(InvoiceContainer.Xml, document.Container);
            Assert.Equal(syntax, document.Syntax);
            Assert.Equal(original.SpecificationIdentifier, document.SpecificationIdentifier);
            Assert.Null(document.AttachmentName);
            Assert.Equal(xml, document.Xml.ToArray());
            Assert.Equal(original, Validator.Validate(document.Xml.ToArray()));
            Assert.Equal(expected, document.ReadInvoice());
            Assert.Equal(expected, document.ReadInvoice());
        }
    }

    [Fact]
    public void A_hybrid_uses_the_XMP_selection_and_detects_the_syntax_inside_it()
    {
        var first = Fixtures.Read("cii/simple.xml");
        var selected = Fixtures.Read("ubl/credit-note.xml");
        var pdf = Fixtures.TwoInvoices(first, selected);
        Assert.Equal(selected, HybridPdf.Extract(pdf)!.Xml.ToArray());
        var extraction = HybridPdf.ExtractWithXmp(pdf).Invoice!;
        Assert.Equal(selected, extraction.Xml.ToArray());

        foreach (var document in OpenBothWays(pdf))
        {
            Assert.Equal(InvoiceContainer.Pdf, document.Container);
            Assert.Equal(InvoiceXmlSyntax.UblCreditNote, document.Syntax);
            Assert.Equal(extraction.FileName, document.AttachmentName);
            Assert.Equal("ZUGFeRD-invoice.xml", document.AttachmentName);
            Assert.Equal(selected, document.Xml.ToArray());
            Assert.Equal(Validator.Validate(selected).SpecificationIdentifier, document.SpecificationIdentifier);
            Assert.Equal(UblReader.Read(selected), document.ReadInvoice());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void XML_survives_a_missing_required_field_and_can_still_be_validated(bool hybrid)
    {
        var xml = Encoding.UTF8.GetBytes($"<CrossIndustryInvoice xmlns='{CiiNamespaces.Rsm}'><!--keep--></CrossIndustryInvoice>");
        var input = hybrid ? Fixtures.TwoInvoices(Fixtures.Read("cii/simple.xml"), xml) : xml;
        var direct = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(xml));

        foreach (var document in OpenBothWays(input))
        {
            Assert.Equal(InvoiceXmlSyntax.Cii, document.Syntax);
            Assert.Null(document.SpecificationIdentifier);
            Assert.Equal(direct.Issues, Assert.Throws<InvoiceReadException>(document.ReadInvoice).Issues);
            Assert.Equal(xml, document.Xml.ToArray());
            var report = Validator.Validate(document.Xml.ToArray());
            Assert.Equal(ValidationStatus.Invalid, report.Status);
            Assert.Equal(Validator.Validate(xml), report);
        }
    }

    [Theory]
    [InlineData("ZUGFeRD-invoice.xml")]
    [InlineData("factur-x.xml")]
    public void Ambiguity_preserves_each_competing_name(string second)
    {
        var pdf = InvoiceAttachments.WithCandidates(Fixtures.Read("carrier.pdf"), "a"u8.ToArray(), "b"u8.ToArray(),
            packet: null, secondName: second);
        AssertFailure(pdf, InvoiceDocumentError.AmbiguousInvoice, ["factur-x.xml", second]);
    }

    [Fact]
    public void Failures_distinguish_the_container_from_a_missing_or_unreadable_payload()
    {
        AssertFailure([], InvoiceDocumentError.UnsupportedInput);
        AssertFailure("<other/>"u8.ToArray(), InvoiceDocumentError.UnsupportedInput);
        AssertFailure("<broken"u8.ToArray(), InvoiceDocumentError.MalformedXml);
        AssertFailure("%PDF-1.7"u8.ToArray(), InvoiceDocumentError.UnreadablePdf);
        AssertFailure(Fixtures.Read("carrier.pdf"), InvoiceDocumentError.MissingInvoice);
        var valid = Fixtures.Read("cii/simple.xml");
        AssertFailure(Fixtures.TwoInvoices(valid, "<wrong/>"u8.ToArray()), InvoiceDocumentError.UnsupportedInput);
        AssertFailure(Fixtures.TwoInvoices(valid, "<bad"u8.ToArray()), InvoiceDocumentError.MalformedXml);
        AssertFailure(Fixtures.TwoInvoices(valid, Fixtures.Read("carrier.pdf")), InvoiceDocumentError.UnsupportedInput);
    }

    [Fact]
    public void The_documented_example_validates_the_original_before_reading_the_model()
    {
        var xml = Fixtures.Read("cii/simple.xml");
        using var input = new MemoryStream(HybridPdf.Create(Fixtures.Read("carrier.pdf"), xml));
        InvoiceDocument document = InvoiceReader.Open(input);
        var report = new InvoiceValidator().Validate(document.Xml.ToArray());
        Invoice invoice = document.ReadInvoice();

        Assert.Equal(Validator.Validate(xml), report);
        Assert.Equal(CiiReader.Read(xml), invoice);
        Assert.Equal("factur-x.xml", document.AttachmentName);
        Assert.True(input.CanRead);
        Assert.Equal(input.Length, input.Position);
    }

    [Fact]
    public void Null_input_is_rejected()
    {
        Assert.Throws<ArgumentNullException>("input", () => InvoiceReader.Open((byte[])null!));
        Assert.Throws<ArgumentNullException>("input", () => InvoiceReader.Open((Stream)null!));
    }

    private static InvoiceDocument[] OpenBothWays(byte[] input)
    {
        var copy = input.ToArray();
        var bytes = InvoiceReader.Open(copy);
        using var forward = new ShortReadStream(copy);
        var streamed = InvoiceReader.Open(forward);
        Assert.True(forward.CanRead);
        Assert.Equal(copy.Length, forward.BytesRead);
        using var seekable = new MemoryStream([1, 2, .. input]) { Position = 2 };
        var prefixed = InvoiceReader.Open(seekable);
        Assert.True(seekable.CanRead);
        Assert.Equal(seekable.Length, seekable.Position);
        Array.Clear(copy);
        return [bytes, streamed, prefixed];
    }

    private static void AssertFailure(byte[] input, InvoiceDocumentError error, string[]? names = null)
    {
        using var stream = new ShortReadStream(input);
        var bytes = Assert.Throws<InvoiceDocumentException>(() => InvoiceReader.Open(input));
        var streamed = Assert.Throws<InvoiceDocumentException>(() => InvoiceReader.Open(stream));
        Assert.Equal(error, bytes.Error);
        Assert.Equal(error, streamed.Error);
        if (error == InvoiceDocumentError.UnreadablePdf)
        {
            Assert.False(Assert.IsType<HybridPdfException>(bytes.InnerException).IsLimitExceeded);
        }

        Assert.Equal(names ?? [], bytes.CompetingFileNames);
        Assert.Equal(bytes.CompetingFileNames, streamed.CompetingFileNames);
        Assert.True(stream.CanRead);
    }
}
