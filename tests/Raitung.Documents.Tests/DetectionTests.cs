using System.Text;
using Raitung.Cii;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed class DetectionTests
{
    private static readonly InvoiceValidator Validator = new();

    [Theory]
    [InlineData(CiiNamespaces.RootElement, CiiNamespaces.Rsm, InvoiceXmlSyntax.Cii, InvoiceSyntax.Cii)]
    [InlineData("Invoice", UblNamespaces.Invoice, InvoiceXmlSyntax.UblInvoice, InvoiceSyntax.UblInvoice)]
    [InlineData("CreditNote", UblNamespaces.CreditNote, InvoiceXmlSyntax.UblCreditNote, InvoiceSyntax.UblCreditNote)]
    public void The_root_agrees_with_validation_even_when_required_fields_are_missing(
        string name, string ns, InvoiceXmlSyntax expected, InvoiceSyntax validationSyntax)
    {
        foreach (var xml in new[]
        {
            $"<{name} xmlns='{ns}'/>",
            $"<?xml version='1.0'?><!--prefix--><other:{name} xmlns:other='{ns}'/>",
        })
        {
            foreach (var encoding in new[] { new UTF8Encoding(false), Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                byte[] input = [.. encoding.GetPreamble(), .. encoding.GetBytes(xml)];
                var info = DetectBothWays(input);
                Assert.Equal(InvoiceContainer.Xml, info.Container);
                Assert.Equal(expected, info.Syntax);
                Assert.Null(info.SpecificationIdentifier);
                Assert.Equal(validationSyntax, Validator.Validate(input).Syntax);
            }
        }
    }

    [Fact]
    public void Only_the_first_guideline_ID_in_the_CII_context_supplies_BT_24()
    {
        var input = Encoding.UTF8.GetBytes($"""
            <CrossIndustryInvoice xmlns="{CiiNamespaces.Rsm}" xmlns:a="{CiiNamespaces.Ram}">
              <ExchangedDocumentContext>
                <a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>process</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter>
                <a:GuidelineSpecifiedDocumentContextParameter>
                  <ID>wrong namespace</ID>
                  <a:ID>urn:unknown:<![CDATA[test]]>&amp;more</a:ID>
                  <a:ID>second</a:ID>
                </a:GuidelineSpecifiedDocumentContextParameter>
              </ExchangedDocumentContext>
            </CrossIndustryInvoice>
            """);
        var info = DetectBothWays(input);
        Assert.Equal(InvoiceXmlSyntax.Cii, info.Syntax);
        Assert.Equal("urn:unknown:test&more", info.SpecificationIdentifier);
        Assert.Equal(Validator.Validate(input).SpecificationIdentifier, info.SpecificationIdentifier);
    }

    [Theory]
    [InlineData("CreditNote", UblNamespaces.CreditNote, InvoiceXmlSyntax.UblCreditNote)]
    [InlineData("Invoice", UblNamespaces.Invoice, InvoiceXmlSyntax.UblInvoice)]
    public void Only_a_direct_UBL_basic_component_supplies_BT_24(string name, string ns, InvoiceXmlSyntax expected)
    {
        var input = Encoding.UTF8.GetBytes($"""
            <x:{name} xmlns:x="{ns}" xmlns="{UblNamespaces.Cbc}">
              <x:CustomizationID>wrong namespace</x:CustomizationID>
              <other><CustomizationID>nested</CustomizationID></other>
              <CustomizationID> urn:example:new </CustomizationID>
              <CustomizationID>second</CustomizationID>
            </x:{name}>
            """);
        var info = DetectBothWays(input);
        Assert.Equal(expected, info.Syntax);
        Assert.Equal(" urn:example:new ", info.SpecificationIdentifier);
        Assert.Equal(Validator.Validate(input).SpecificationIdentifier, info.SpecificationIdentifier);
    }

    [Fact]
    public void A_PDF_signature_does_not_assert_an_invoice_or_a_readable_file()
    {
        byte[] input = "%PDF-1.7"u8.ToArray();
        using var stream = new ShortReadStream(input);
        var info = InvoiceReader.Detect(stream);
        Assert.Equal(InvoiceReader.Detect(input), info);
        Assert.Equal(InvoiceContainer.Pdf, info.Container);
        Assert.Null(info.Syntax);
        Assert.Null(info.SpecificationIdentifier);
        Assert.Equal(5, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    [Theory]
    [InlineData("")]
    [InlineData("some text")]
    [InlineData("\0\u0001\u0002")]
    [InlineData("a PDF inside text %PDF-1.5")]
    [InlineData("<Invoice xmlns='urn:other'/>")]
    [InlineData("<CrossIndustryInvoice/>")]
    [InlineData("<CreditNote xmlns='" + UblNamespaces.Invoice + "'/>")]
    [InlineData("<Invoice xmlns='" + UblNamespaces.CreditNote + "'/>")]
    public void Unrecognized_inputs_and_unsupported_roots_are_explicit(string text)
    {
        var input = Encoding.UTF8.GetBytes(text);
        AssertFailure(input, InvoiceDocumentError.UnsupportedInput);
        Assert.Null(Validator.Validate(input).Syntax);
    }

    [Theory]
    [InlineData("<broken")]
    [InlineData("          <Invoice>")]
    [InlineData("<Invoice xmlns='" + UblNamespaces.Invoice + "'><CustomizationID xmlns='" + UblNamespaces.Cbc + "'>id</CustomizationID>")]
    [InlineData("<Invoice xmlns='" + UblNamespaces.Invoice + "'/><trailing/>")]
    [InlineData("<!DOCTYPE Invoice SYSTEM 'https://invalid.example/test'><Invoice/>")]
    [InlineData("<?xml version='1.0' encoding='nonexistent'?><Invoice/>")]
    public void The_whole_XML_must_be_readable_and_DTDs_are_prohibited(string xml) =>
        AssertFailure(Encoding.UTF8.GetBytes(xml), InvoiceDocumentError.MalformedXml);

    [Fact]
    public void Detection_begins_at_the_current_position_and_leaves_the_stream_open()
    {
        byte[] xml = Encoding.UTF8.GetBytes($"<Invoice xmlns='{UblNamespaces.Invoice}'/>");
        using var stream = new MemoryStream([0, .. xml]) { Position = 1 };
        Assert.Equal(InvoiceReader.Detect(xml), InvoiceReader.Detect(stream));
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void An_IO_failure_is_not_an_invoice_diagnostic()
    {
        using var source = new ThrowingStream();
        Assert.Throws<IOException>(() => InvoiceReader.Detect(source));
    }

    private sealed class ThrowingStream() : MemoryStream("<Invoice"u8.ToArray())
    {
        public override int Read(Span<byte> buffer) =>
            Position == 0 ? base.Read(buffer) : throw new IOException("Upload interrupted.");
    }

    [Fact]
    public void Null_inputs_are_rejected()
    {
        Assert.Throws<ArgumentNullException>("input", () => InvoiceReader.Detect((Stream)null!));
        Assert.Throws<ArgumentNullException>("input", () => InvoiceReader.Detect((byte[])null!));
    }

    private static InvoiceDocumentInfo DetectBothWays(byte[] input)
    {
        using var stream = new ShortReadStream(input);
        var info = InvoiceReader.Detect(input);
        Assert.Equal(info, InvoiceReader.Detect(stream));
        Assert.Equal(input.Length, stream.BytesRead);
        Assert.True(stream.CanRead);
        return info;
    }

    private static void AssertFailure(byte[] input, InvoiceDocumentError error)
    {
        using var stream = new ShortReadStream(input);
        Assert.Equal(error, Assert.Throws<InvoiceDocumentException>(() => InvoiceReader.Detect(input)).Error);
        Assert.Equal(error, Assert.Throws<InvoiceDocumentException>(() => InvoiceReader.Detect(stream)).Error);
        Assert.True(stream.CanRead);
    }
}
