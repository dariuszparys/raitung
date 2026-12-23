using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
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

    public static TheoryData<bool, string, string> ValuesBeyondDecimal()
    {
        var data = new TheoryData<bool, string, string>();
        foreach (var credit in new[] { false, true })
        {
            data.Add(credit, "PriceAmount", "0.000000000000000000000000028879"); // 2.8879E-26 would become 2.89E-26.
            data.Add(credit, "PriceAmount", "0.00000000000000000000000000001"); // 1E-29 would become zero.
            data.Add(credit, "PriceAmount", "-0.00000000000000000000000000009");
            data.Add(credit, "BaseQuantity", "0.99999999999999999999999999999"); // Would carry over to one.
            data.Add(credit, "Quantity", "1.00000000000000000000000000001"); // 1 + 1E-29
            data.Add(credit, "Quantity", "10000000000000000000000000000.5"); // 1E28 leaves no room for a fraction.
            data.Add(credit, "Quantity", "79228162514264337593543950336"); // One more than decimal.MaxValue.
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ValuesBeyondDecimal))]
    public void A_number_with_more_digits_than_a_decimal_is_refused_instead_of_rounded(bool credit, string element, string value)
    {
        var xml = LineValue(credit, element, value, out var line);
        using var stream = new MemoryStream(xml);

        var fromBytes = Assert.Throws<InvoiceReadException>(() => UblReader.Read(xml));
        var fromStream = Assert.Throws<InvoiceReadException>(() => UblReader.Read(stream));

        var issue = Assert.Single(fromBytes.Issues);
        Assert.Equal(IssueKind.Format, issue.Kind);
        Assert.Contains($"'{value}'", issue.Message, StringComparison.Ordinal);
        Assert.Equal(line, issue.LineNumber);
        Assert.Equal(fromBytes.Issues, fromStream.Issues);
    }

    [Theory]
    [InlineData("10000000000000000000000000000", "10000000000000000000000000000")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("1.0000000000000000000000000001", "1.0000000000000000000000000001")]
    [InlineData("9.90", "9.90")]
    [InlineData(" -2.5 ", "-2.5")]
    [InlineData("9.9000000000000000000000000000000000000000", "9.9")]
    [InlineData("7922816251426433759354395033.50", "7922816251426433759354395033.5")]
    [InlineData("0.0000000000000000000000000000000000000000", "0")]
    public void A_number_that_fits_a_decimal_is_read_exactly_even_with_redundant_zeros(string value, string expected)
    {
        var number = decimal.Parse(expected, CultureInfo.InvariantCulture);
        foreach (var credit in new[] { false, true })
        {
            using var stream = new MemoryStream(LineValue(credit, "PriceAmount", value, out _));
            Assert.Equal(number, UblReader.Read(stream).Lines[0].Price.NetPrice);
            Assert.Equal(number, UblReader.Read(LineValue(credit, "Quantity", value, out _)).Lines[0].Quantity);
        }
    }

    [Fact]
    public void Amounts_and_percentages_are_not_rounded_either()
    {
        var xml = XElement.Parse(Encoding.UTF8.GetString(UblWriter.ToBytes(TestInvoices.Full())));
        var numbers = xml.Descendants().Where(e => e.Name.LocalName is "Percent" or "MultiplierFactorNumeric"
            || e.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal)).ToList();
        Assert.Contains(numbers, e => e.Name.LocalName == "MultiplierFactorNumeric");
        foreach (var number in numbers)
        {
            var original = number.Value;
            number.Value = "1.00000000000000000000000000001";
            Assert.Throws<InvoiceReadException>(() => Read(xml.ToString()));
            number.Value = original;
        }

        Assert.Equal(TestInvoices.Full().Totals, Read(xml.ToString()).Totals);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_handler_that_leaves_its_element_unread_is_an_error_and_not_an_endless_loop(bool loadedElement)
    {
        // Lines before BT-24 are read from a loaded element, everything else from the document itself.
        const string Xml = $"<a xmlns:b=\"{UblNamespaces.Cbc}\"><b:ID>1</b:ID><b:ID>2</b:ID></a>";
        using var xml = loadedElement
            ? XElement.Parse(Xml, LoadOptions.SetLineInfo).CreateReader()
            : XmlReader.Create(new StringReader(Xml));
        xml.MoveToContent();
        var handled = new List<string>();

        var exception = Assert.Throws<InvalidOperationException>(() => new UblReader.Reader(xml).Children(name =>
        {
            handled.Add(name);
            Assert.True(handled.Count < 5, "The reader handles the same element again and again.");
            if (handled.Count == 1)
            {
                xml.Skip();
            }
        }));

        Assert.Equal(["cbc:ID", "cbc:ID"], handled);
        Assert.Contains("cbc:ID", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Equal_neighbours_without_white_space_between_them_are_all_read()
    {
        var written = UblWriter.ToBytes(TestInvoices.Full());
        var expected = UblReader.Read(written);
        var text = XElement.Load(new MemoryStream(written)).ToString(SaveOptions.DisableFormatting);
        Assert.DoesNotContain("\n", text, StringComparison.Ordinal);
        Assert.Equal(expected, Read(text));

        var xml = XElement.Parse(text);
        var identifier = xml.Element(XName.Get("CustomizationID", UblNamespaces.Cbc))!;
        identifier.Remove();
        xml.Add(identifier);
        Assert.Equal(expected, Read(xml.ToString(SaveOptions.DisableFormatting)));
    }

    private static Invoice Read(string text) => UblReader.Read(Encoding.UTF8.GetBytes(text));

    private static byte[] LineValue(bool credit, string element, string value, out int line)
    {
        var sample = credit ? TestInvoices.CreditNote() : TestInvoices.Simple();
        var first = sample.Lines[0];
        var model = sample with
        {
            Lines = [first with { Price = first.Price with { BaseQuantity = 1m, BaseQuantityUnitCode = first.UnitCode } }, .. sample.Lines.Skip(1)],
        };
        var xml = XElement.Parse(Encoding.UTF8.GetString(UblWriter.ToBytes(model)));
        var name = element == "Quantity" ? credit ? "CreditedQuantity" : "InvoicedQuantity" : element;
        xml.Descendants(XName.Get(name, UblNamespaces.Cbc)).First().Value = value;
        var text = xml.ToString();
        IXmlLineInfo position = XElement.Parse(text, LoadOptions.SetLineInfo).Descendants(XName.Get(name, UblNamespaces.Cbc)).First();
        line = position.LineNumber;
        return Encoding.UTF8.GetBytes(text);
    }
}
