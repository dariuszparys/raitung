using System.Text;
using Raitung.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

/// <summary>The reader's tolerance and its refusals, on documents derived from a written sample.</summary>
public sealed class UblReaderTests
{
    private static string Simple => Encoding.UTF8.GetString(UblWriter.ToBytes(TestInvoices.Simple()));

    [Fact]
    public void Extensions_signatures_and_unknown_elements_are_skipped()
    {
        var text = Simple
            .Replace(
                "<cbc:CustomizationID>",
                "<ext:UBLExtensions xmlns:ext=\"urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2\"><ext:UBLExtension><ext:ExtensionContent><x:Any xmlns:x=\"urn:example\"><cbc:ID>ignored</cbc:ID></x:Any></ext:ExtensionContent></ext:UBLExtension></ext:UBLExtensions>\n  <cbc:UBLVersionID>2.1</cbc:UBLVersionID>\n  <cbc:CustomizationID>",
                StringComparison.Ordinal)
            .Replace("<cbc:DocumentCurrencyCode>", "<cbc:CopyIndicator>false</cbc:CopyIndicator>\n  <cbc:DocumentCurrencyCode>", StringComparison.Ordinal)
            .Replace("</cac:InvoiceLine>", "<cac:SubInvoiceLine><cbc:ID>1.1</cbc:ID></cac:SubInvoiceLine></cac:InvoiceLine>", StringComparison.Ordinal);

        Assert.Equal(TestInvoices.Simple(), Read(text));
    }

    [Fact]
    public void A_sub_line_keeps_the_first_note_description_and_referenced_order_line()
    {
        var invoice = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        var xml = Encoding.UTF8.GetString(UblWriter.ToBytes(invoice)).Replace("</cac:InvoiceLine>", """
            <cac:SubInvoiceLine>
              <cbc:ID>1.1</cbc:ID>
              <cbc:Note>Survey</cbc:Note>
              <cbc:Note>Field work</cbc:Note>
              <cbc:LineExtensionAmount currencyID="EUR">1000.00</cbc:LineExtensionAmount>
              <cac:OrderLineReference><cbc:LineID>2</cbc:LineID></cac:OrderLineReference>
              <cac:OrderLineReference><cbc:LineID>3</cbc:LineID></cac:OrderLineReference>
              <cac:Item>
                <cbc:Description>Boundary survey</cbc:Description>
                <cbc:Description>Site measurement</cbc:Description>
                <cbc:Name>Site survey</cbc:Name>
                <cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID></cac:ClassifiedTaxCategory>
              </cac:Item>
            </cac:SubInvoiceLine>
            </cac:InvoiceLine>
            """, StringComparison.Ordinal);

        var child = Assert.Single(Assert.Single(Read(xml).Lines).SubLines);
        Assert.Equal("Survey", child.Note);
        Assert.Equal("Boundary survey", child.Item.Description);
        Assert.Equal("2", child.PurchaseOrderLineReference);
    }

    [Fact]
    public void Dates_with_a_time_zone_are_read_without_it()
    {
        var text = Simple.Replace("<cbc:IssueDate>2026-12-03</cbc:IssueDate>", "<cbc:IssueDate>2026-12-03+01:00</cbc:IssueDate>", StringComparison.Ordinal);

        Assert.Equal(new DateOnly(2026, 12, 3), Read(text).IssueDate);
    }

    [Fact]
    public void Note_subject_codes_are_read_from_the_prefix()
    {
        var text = Simple.Replace("<cbc:DocumentCurrencyCode>", "<cbc:Note>#ADU#Text with # inside</cbc:Note>\n  <cbc:Note>#no code</cbc:Note>\n  <cbc:DocumentCurrencyCode>", StringComparison.Ordinal);

        Assert.Equal(
            [new Note { Text = "Text with # inside", SubjectCode = "ADU" }, new Note { Text = "#no code" }],
            Read(text).Notes);
    }

    [Theory]
    [InlineData("DE02120300000000202051", "DE02120300000000202051", null)]
    [InlineData("DE02 1203 0000 0000 2020 51", "DE02 1203 0000 0000 2020 51", null)]
    [InlineData("123456789", null, "123456789")]
    public void Account_identifiers_of_iban_form_are_read_as_iban(string account, string? iban, string? proprietary)
    {
        var text = Simple.Replace("DE02120300000000202051", account, StringComparison.Ordinal);

        var transfer = Assert.Single(Read(text).PaymentInstructions!.CreditTransfers);
        Assert.Equal(iban, transfer.Iban);
        Assert.Equal(proprietary, transfer.ProprietaryId);
    }

    [Fact]
    public void A_placeholder_order_number_reads_as_no_purchase_order()
    {
        var text = Simple.Replace("<cac:AccountingSupplierParty>", "<cac:OrderReference>\n    <cbc:ID>NA</cbc:ID>\n    <cbc:SalesOrderID>SO-1</cbc:SalesOrderID>\n  </cac:OrderReference>\n  <cac:AccountingSupplierParty>", StringComparison.Ordinal);

        var invoice = Read(text);

        Assert.Null(invoice.PurchaseOrderReference);
        Assert.Equal("SO-1", invoice.SalesOrderReference);
    }

    [Fact]
    public void Empty_elements_read_as_absent()
    {
        var text = Simple.Replace("<cbc:DocumentCurrencyCode>", "<cbc:AccountingCost> </cbc:AccountingCost>\n  <cbc:BuyerReference/>\n  <cbc:Note></cbc:Note>\n  <cbc:DocumentCurrencyCode>", StringComparison.Ordinal);

        Assert.Equal(TestInvoices.Simple(), Read(text));
    }

    [Fact]
    public void The_root_must_be_a_ubl_invoice_or_credit_note()
    {
        var exception = Assert.Throws<InvoiceReadException>(() => Read("<?xml version=\"1.0\"?><Invoice xmlns=\"urn:example\"/>"));

        Assert.Contains("not a UBL invoice", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>", "BT-24")]
    [InlineData("<cbc:ID>RE-2026-0001</cbc:ID>", "BT-1")]
    [InlineData("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "BT-3")]
    [InlineData("<cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>", "BT-5")]
    public void Terms_the_model_requires_must_be_present(string element, string term)
    {
        var exception = Assert.Throws<InvoiceReadException>(() => Read(Simple.Replace(element, string.Empty, StringComparison.Ordinal)));

        Assert.Contains(term, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_values_are_refused_with_their_position()
    {
        var exception = Assert.Throws<InvoiceReadException>(() => Read(Simple.Replace("<cbc:IssueDate>2026-12-03</cbc:IssueDate>", "<cbc:IssueDate>03.12.2026</cbc:IssueDate>", StringComparison.Ordinal)));

        Assert.Contains("03.12.2026", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(Assert.Single(exception.Issues).LineNumber);
    }

    [Fact]
    public void A_document_type_declaration_is_refused()
    {
        var text = Simple.Replace("<?xml version=\"1.0\" encoding=\"utf-8\"?>", "<?xml version=\"1.0\" encoding=\"utf-8\"?><!DOCTYPE Invoice [<!ENTITY x \"y\">]>", StringComparison.Ordinal);

        var exception = Assert.Throws<InvoiceReadException>(() => Read(text));

        Assert.Equal(IssueKind.Format, Assert.Single(exception.Issues).Kind);
    }

    [Fact]
    public void Not_well_formed_xml_is_a_format_error()
    {
        var exception = Assert.Throws<InvoiceReadException>(() => Read(Simple[..200]));

        Assert.Equal(IssueKind.Format, Assert.Single(exception.Issues).Kind);
    }

    [Fact]
    public void A_stream_reads_like_a_byte_array()
    {
        using var stream = new MemoryStream(UblWriter.ToBytes(TestInvoices.Full()));

        Assert.Equal(UblReader.Read(UblWriter.ToBytes(TestInvoices.Full())), UblReader.Read(stream));
    }

    private static Invoice Read(string text) => UblReader.Read(Encoding.UTF8.GetBytes(text));
}
