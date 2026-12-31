using System.Text;
using System.Xml;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;

namespace Raitung.Tests;

public sealed class CiiReaderTests
{
    /// <summary>
    /// Elements of the Factur-X EN 16931 XSD that the fixture leaves out on purpose, because no EN 16931 business term
    /// lives there. The reader skips them, so a document carrying them loses them.
    /// </summary>
    public static readonly string[] UnmappedElements =
    [
        "IncludedNote/SubjectCode on a line (no business term on line level)",
        "ApplicableTradeTax children on a line other than TypeCode, CategoryCode and RateApplicablePercent",
        "ReferencedDocument children that have no business term at their position (for example TypeCode in InvoiceReferencedDocument)",
        "TaxPointDate together with DueDateTypeCode (BR-CO-03 makes them exclusive; each is covered by its own test)",
    ];

    private static byte[] Fixture => File.ReadAllBytes(TestInvoices.FixturePath("full-en16931.xml"));

    [Fact]
    public void The_full_fixture_reads_into_the_expected_model()
    {
        var invoice = CiiReader.Read(Fixture);

        Assert.Equal(TestInvoices.Full(), invoice);
    }

    [Fact]
    public void The_full_fixture_is_valid_against_the_xsd()
    {
        var report = CiiSchemaValidator.Validate(Fixture);

        Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Issues));
    }

    [Fact]
    public void Xml_to_model_to_xml_reproduces_every_element_of_the_full_fixture()
    {
        var expected = XmlCanonical.Lines(Fixture);

        var actual = XmlCanonical.Lines(CiiWriter.ToBytes(CiiReader.Read(Fixture)));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void The_pdf_spike_sample_can_be_read()
    {
        var invoice = CiiReader.Read(File.ReadAllBytes(TestInvoices.FixturePath("spike-factur-x.xml")));

        Assert.Equal("RE-2026-0001", invoice.Number);
        Assert.Equal(new DateOnly(2026, 12, 3), invoice.IssueDate);
        Assert.Equal("Muster Software GmbH", invoice.Seller.Name);
        Assert.Equal("München", invoice.Buyer.Address!.City);
        Assert.Equal("DE02120300000000202051", invoice.PaymentInstructions!.CreditTransfers[0].Iban);
        Assert.Equal(1190.00m, invoice.Totals.AmountDue);
        Assert.Equal(190.00m, invoice.Totals.VatTotal);
        Assert.Equal(TestInvoices.Simple() with { Lines = invoice.Lines, PaymentInstructions = invoice.PaymentInstructions, Seller = invoice.Seller, Buyer = invoice.Buyer }, invoice);
    }

    [Fact]
    public void Element_order_does_not_matter()
    {
        var document = XDocument.Load(new MemoryStream(Fixture));
        foreach (var element in document.Descendants().Where(e => e.HasElements).ToList())
        {
            // Reverse the order of differently named children; repeated elements keep their relative order.
            var children = element.Elements().ToList();
            var reordered = children
                .Select((child, index) => (child, index))
                .OrderByDescending(pair => pair.child.Name.LocalName, StringComparer.Ordinal)
                .ThenBy(pair => pair.index)
                .Select(pair => pair.child)
                .ToList();
            element.ReplaceNodes(reordered);
        }

        var invoice = CiiReader.Read(ToBytes(document));

        Assert.Equal(TestInvoices.Full(), invoice);
    }

    [Fact]
    public void Unknown_elements_are_skipped()
    {
        var document = XDocument.Load(new MemoryStream(Fixture));
        XNamespace ram = CiiNamespaces.Ram;
        XNamespace other = "urn:example:extension";
        foreach (var element in document.Descendants().Where(e => e.HasElements).ToList())
        {
            element.AddFirst(new XElement(ram + "UnknownElement", new XElement(ram + "ID", "x")));
            element.Add(new XElement(other + "Extension", "y"));
        }

        var invoice = CiiReader.Read(ToBytes(document));

        Assert.Equal(TestInvoices.Full(), invoice);
    }

    [Fact]
    public void The_single_D16B_price_remains_applied_even_with_a_type_code()
    {
        var source = CiiWriter.ToBytes(XRechnungInvoices.Full());
        var document = XDocument.Load(new MemoryStream(source));
        XNamespace ram = CiiNamespaces.Ram;
        var agreement = document.Descendants(ram + "SpecifiedLineTradeAgreement").First();
        agreement.Element(ram + "GrossPriceProductTradePrice")!.AddFirst(new XElement(ram + "TypeCode", "AAL"));
        agreement.Element(ram + "NetPriceProductTradePrice")!.AddFirst(new XElement(ram + "TypeCode", "AAA"));

        // D16B permits this field. CII-SR-114 and CII-SR-136 flag it as a warning.
        Assert.True(CiiSchemaValidator.Validate(ToBytes(document)).IsValid);
        Assert.Equal(CiiReader.Read(source), CiiReader.Read(ToBytes(document)));

        var root = document.Root!;
        root.ReplaceNodes(root.Elements().Reverse().ToArray());
        Assert.Equal(CiiReader.Read(source), CiiReader.Read(ToBytes(document)));
    }

    [Fact]
    public void D16B_fields_outside_EN_16931_do_not_become_EXTENDED_prices_fees_or_subtotals()
    {
        var source = CiiWriter.ToBytes(XRechnungInvoices.Full());
        var original = CiiReader.Read(source);
        var document = XDocument.Load(new MemoryStream(source));
        XNamespace ram = CiiNamespaces.Ram;
        var line = document.Descendants(ram + "IncludedSupplyChainTradeLineItem").First();
        line.Descendants(ram + "LineID").First().AddAfterSelf(new XElement(ram + "ParentLineID", "0"),
            new XElement(ram + "LineStatusReasonCode", "INFORMATION"));
        var discount = line.Descendants(ram + "AppliedTradeAllowanceCharge").Single();
        discount.Add(new XElement(ram + "Reason", "Volume"));
        line.Descendants(ram + "NetPriceProductTradePrice").Single().Add(new XElement(discount),
            new XElement(ram + "IncludedTradeTax", new XElement(ram + "CalculatedAmount", "19.00"), new XElement(ram + "TypeCode", "VAT")));
        line.Descendants(ram + "LineTotalAmount").Single().AddAfterSelf(new XElement(ram + "GrandTotalAmount", "1047.20"));
        line.Descendants(ram + "ApplicableTradeTax").Single().AddFirst(new XElement(ram + "CalculatedAmount", "1.00"),
            new XElement(ram + "CalculatedAmount", "2.00"));
        var fee = new XElement(ram + "SpecifiedLogisticsServiceCharge", new XElement(ram + "Description", "Dispatch"),
            new XElement(ram + "AppliedAmount", "2.00"));
        document.Descendants(ram + "SpecifiedTradePaymentTerms").First().AddBeforeSelf(fee);
        fee.AddAfterSelf(new XElement(fee.Name, fee.Elements(), new XElement(ram + "AppliedTradeTax",
            new XElement(ram + "TypeCode", "VAT"), new XElement(ram + "CategoryCode", "S"), new XElement(ram + "RateApplicablePercent", "19"))));

        Assert.Empty(CiiSchemaValidator.Validate(ToBytes(document)).Issues);
        Check();
        document.Root!.ReplaceNodes(document.Root.Elements().Reverse().ToArray());
        Check();

        void Check()
        {
            var read = CiiReader.Read(ToBytes(document));
            Assert.Equal(original, read);
            Assert.Equal(original.Totals, InvoiceCalculator.Calculate(read).Totals);
            Assert.Equal(source, CiiWriter.ToBytes(read, FacturXRelease.V110));
        }
    }

    [Fact]
    public void A_typed_price_variation_is_not_read_as_the_applied_price()
    {
        // Factur-X 1.10 EXTENDED: a gross or net price group with a type code (BT-X-617, BT-X-618) is a variation.
        var document = XDocument.Load(new MemoryStream(Fixture));
        XNamespace ram = CiiNamespaces.Ram;
        foreach (var applied in document.Descendants()
            .Where(e => e.Name == ram + "GrossPriceProductTradePrice" || e.Name == ram + "NetPriceProductTradePrice").ToList())
        {
            XElement Variation(string code) => new(applied.Name, new XElement(ram + "TypeCode", code), new XElement(ram + "ChargeAmount", "1.23"));
            applied.AddBeforeSelf(Variation("AAL"));
            applied.AddAfterSelf(Variation("AAK"));
        }

        var invoice = CiiReader.Read(ToBytes(document));
        var original = TestInvoices.Full();
        var expected = original.Lines.Select(line => line with
        {
            Price = line.Price with
            {
                GrossPriceVariations = line.Price.GrossPrice is null ? [] :
                [
                    new GrossPriceVariation { TypeCode = "AAL", Amount = 1.23m },
                    new GrossPriceVariation { TypeCode = "AAK", Amount = 1.23m },
                ],
                NetPriceVariations =
                [
                    new NetPriceVariation { TypeCode = "AAL", Amount = 1.23m },
                    new NetPriceVariation { TypeCode = "AAK", Amount = 1.23m },
                ],
            },
        }).ToValueList();

        Assert.Equal(original with { Lines = expected }, invoice);
    }

    [Fact]
    public void Absent_optional_elements_give_empty_terms()
    {
        const string xml = """
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
                xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
              <rsm:ExchangedDocumentContext>
                <ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter>
              </rsm:ExchangedDocumentContext>
              <rsm:ExchangedDocument>
                <ram:ID>1</ram:ID><ram:TypeCode>380</ram:TypeCode>
                <ram:IssueDateTime><udt:DateTimeString format="102">20261203</udt:DateTimeString></ram:IssueDateTime>
              </rsm:ExchangedDocument>
              <rsm:SupplyChainTradeTransaction>
                <ram:ApplicableHeaderTradeAgreement><ram:SellerTradeParty/><ram:BuyerTradeParty/></ram:ApplicableHeaderTradeAgreement>
                <ram:ApplicableHeaderTradeDelivery/>
                <ram:ApplicableHeaderTradeSettlement>
                  <ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>
                  <ram:SpecifiedTradeSettlementHeaderMonetarySummation>
                    <ram:LineTotalAmount>0</ram:LineTotalAmount><ram:TaxBasisTotalAmount>0</ram:TaxBasisTotalAmount>
                    <ram:GrandTotalAmount>0</ram:GrandTotalAmount><ram:DuePayableAmount>0</ram:DuePayableAmount>
                  </ram:SpecifiedTradeSettlementHeaderMonetarySummation>
                </ram:ApplicableHeaderTradeSettlement>
              </rsm:SupplyChainTradeTransaction>
            </rsm:CrossIndustryInvoice>
            """;

        var invoice = CiiReader.Read(Encoding.UTF8.GetBytes(xml));

        Assert.Equal(new Party(), invoice.Seller);
        Assert.Null(invoice.Buyer.Name);
        Assert.Empty(invoice.Lines);
        Assert.Null(invoice.PaymentInstructions);
        Assert.Null(invoice.Delivery);
        Assert.Null(invoice.Totals.VatTotal);
    }

    [Fact]
    public void Malformed_xml_is_a_format_error_with_line_and_position()
    {
        var xml = Encoding.UTF8.GetBytes("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\">\n  <oops>\n</rsm:CrossIndustryInvoice>");

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(xml));

        var issue = Assert.Single(exception.Issues);
        Assert.Equal(IssueKind.Format, issue.Kind);
        Assert.Equal(3, issue.LineNumber);
        Assert.NotNull(issue.LinePosition);
    }

    [Theory]
    [InlineData("<foo/>")]
    [InlineData("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>")]
    public void A_root_that_is_not_a_cii_invoice_is_a_format_error(string xml)
    {
        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal(IssueKind.Format, Assert.Single(exception.Issues).Kind);
        Assert.Contains("not a CII invoice", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_required_element_is_a_format_error()
    {
        var xml = Encoding.UTF8.GetString(Fixture).Replace("<ram:ID>RE-2026-0042</ram:ID>", string.Empty, StringComparison.Ordinal);

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml)));

        Assert.Contains("BT-1", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unparseable_amount_is_a_format_error_with_its_line()
    {
        var xml = Encoding.UTF8.GetString(Fixture).Replace("<ram:LineTotalAmount>905.00<", "<ram:LineTotalAmount>9,05<", StringComparison.Ordinal);

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml)));

        var issue = Assert.Single(exception.Issues);
        Assert.Contains("'9,05'", issue.Message, StringComparison.Ordinal);
        Assert.Equal(LineOf(xml, "9,05"), issue.LineNumber);
    }

    [Fact]
    public void A_date_in_another_format_than_102_is_a_format_error()
    {
        var xml = Encoding.UTF8.GetString(Fixture).Replace(
            "<udt:DateTimeString format=\"102\">20261203</udt:DateTimeString>",
            "<udt:DateTimeString format=\"610\">202612</udt:DateTimeString>",
            StringComparison.Ordinal);

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml)));

        Assert.Contains("format '610'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("203, 204, 205 and 208", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("203", "202612032345")]
    [InlineData("204", "20261203234559")]
    [InlineData("205", "202612032345-0500")]
    [InlineData("205", "202612030015+1400")]
    [InlineData("205", "202612032345")]
    [InlineData("208", "20261203001500+0100")]
    [InlineData(" 205 ", " 202612030015+0100 ")]
    public void An_issue_date_with_a_time_reads_as_the_date_written(string format, string text)
    {
        var expected = CiiReader.Read(Fixture);

        Assert.Equal(expected, CiiReader.Read(WithDate("IssueDateTime", format, text)));
    }

    [Theory]
    [InlineData("203", "202613031015")]
    [InlineData("203", "202612032400")]
    [InlineData("203", "202612031060")]
    [InlineData("203", "20261203")]
    [InlineData("203", "20261203101500")]
    [InlineData("204", "20261203101560")]
    [InlineData("204", "20261203240000")]
    [InlineData("204", "202612031015")]
    [InlineData("205", "202602301015+0100")]
    [InlineData("205", "2026120310150100")]
    [InlineData("205", "202612031015+1401")]
    [InlineData("205", "202612031015+2400")]
    [InlineData("205", "202612032400+0100")]
    [InlineData("205", "202612031015+0160")]
    [InlineData("205", "202612031015+01:00")]
    [InlineData("205", "202612031015 +0100")]
    [InlineData("205", "202612031015Z")]
    [InlineData("205", "20261203101500+0100")]
    [InlineData("205", "+0100")]
    [InlineData("205", "")]
    [InlineData("208", "202612031015+0100")]
    [InlineData("208", "20261203101500")]
    [InlineData("208", "20261203240000+0100")]
    public void An_invalid_time_in_the_issue_date_is_a_format_error_with_its_line(string format, string text)
    {
        var xml = WithDate("IssueDateTime", format, text);

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(xml));

        var issue = Assert.Single(exception.Issues);
        Assert.Equal($"'{text}' is not a date and time in format {format}.", issue.Message);
        Assert.Equal(LineOf(Encoding.UTF8.GetString(xml), $"format=\"{format}\""), issue.LineNumber);
    }

    [Theory]
    [InlineData("OccurrenceDateTime")]
    [InlineData("DueDateDateTime")]
    [InlineData("StartDateTime")]
    [InlineData("EndDateTime")]
    public void Other_dates_accept_no_time(string element)
    {
        foreach (var (format, text) in new[] { ("203", "202612031015"), ("204", "20261203101500"), ("205", "202612031015+0100"), ("208", "20261203101500+0100") })
        {
            var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(WithDate(element, format, text)));

            Assert.Contains($"Date format '{format}' is not supported", exception.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>The fixture with another value in the first date element of this name.</summary>
    private static byte[] WithDate(string element, string format, string text)
    {
        var document = XElement.Load(new MemoryStream(Fixture), LoadOptions.PreserveWhitespace);
        var value = document.Descendants((XNamespace)CiiNamespaces.Ram + element).First().Elements().Single();
        value.SetAttributeValue("format", format);
        value.Value = text;
        return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>D16B, the schema of XRechnung in CII, doesn't require these values, and no rule reports them missing.</summary>
    [Fact]
    public void Values_that_only_the_model_requires_read_as_empty_text_when_they_are_missing()
    {
        XNamespace ram = CiiNamespaces.Ram;
        var expected = CiiReader.Read(Fixture);
        var document = XElement.Load(new MemoryStream(Fixture));
        document.Descendants(ram + "ApplicableTradeSettlementFinancialCard").Single().Element(ram + "ID")!.Remove();
        document.Descendants(ram + "IncludedNote").First().Element(ram + "Content")!.Remove();
        var file = document.Descendants(ram + "AttachmentBinaryObject").First();
        file.Attribute("filename")!.Remove();
        file.Attribute("mimeCode")!.Remove();

        var invoice = CiiReader.Read(Encoding.UTF8.GetBytes(document.ToString()));

        var payment = expected.PaymentInstructions!;
        var attached = expected.SupportingDocuments.First(supporting => supporting.Attachment is not null);
        Assert.Equal(
            expected with
            {
                Notes = [expected.Notes[0] with { Text = "" }, .. expected.Notes.Skip(1)],
                PaymentInstructions = payment with { Card = payment.Card! with { PrimaryAccountNumber = "" } },
                SupportingDocuments = [.. expected.SupportingDocuments.Select(supporting => ReferenceEquals(supporting, attached)
                    ? supporting with { Attachment = supporting.Attachment! with { FileName = "", MimeCode = "" } }
                    : supporting)],
            },
            invoice);
    }

    [Fact]
    public void A_handler_that_leaves_its_element_unread_is_an_error_and_not_an_endless_loop()
    {
        using var xml = XmlReader.Create(new StringReader($"<a xmlns:b=\"{CiiNamespaces.Ram}\"><b:ID>1</b:ID><b:ID>2</b:ID></a>"));
        xml.MoveToContent();
        var handled = new List<string>();

        var exception = Assert.Throws<InvalidOperationException>(() => new CiiReader.Reader(xml).Children(CiiNamespaces.Ram, name =>
        {
            handled.Add(name);
            Assert.True(handled.Count < 5, "The reader handles the same element again and again.");
            if (handled.Count == 1)
            {
                xml.Skip();
            }
        }));

        Assert.Equal(["ID", "ID"], handled);
        Assert.Contains("ID", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Equal_neighbours_without_white_space_between_them_are_all_read()
    {
        var text = XElement.Load(new MemoryStream(Fixture)).ToString(SaveOptions.DisableFormatting);
        Assert.Equal(CiiReader.Read(Fixture), CiiReader.Read(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void Document_type_definitions_are_refused()
    {
        const string xml = """
            <?xml version="1.0"?>
            <!DOCTYPE foo [ <!ENTITY xxe SYSTEM "file:///etc/passwd"> ]>
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100">&xxe;</rsm:CrossIndustryInvoice>
            """;

        var exception = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal(IssueKind.Format, Assert.Single(exception.Issues).Kind);
    }

    private static byte[] ToBytes(XDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    private static int LineOf(string text, string value)
    {
        var index = text.IndexOf(value, StringComparison.Ordinal);
        return text[..index].Count(c => c == '\n') + 1;
    }
}
