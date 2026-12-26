using System.Globalization;
using System.Xml.Linq;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

public sealed class XRechnungExtensionTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    [Theory]
    [InlineData("04.01a-INVOICE_ubl.xml", 13, 0)]
    [InlineData("04.02a-INVOICE_ubl.xml", 2, 0)]
    [InlineData("04.03a-INVOICE_ubl.xml", 56, 0)]
    [InlineData("04.04a-INVOICE_ubl.xml", 9, 0)]
    [InlineData("05.01a-INVOICE_ubl.xml", 0, 2)]
    public void Official_extension_terms_survive_an_invoice_edit(string file, int subLines, int payments)
    {
        var directory = TestInputs.CorpusDirectory("ubl-xr-testsuite");
        Assert.SkipWhen(directory is null, "Run just fetch-test-inputs to get the XRechnung test suite.");
        var source = XElement.Load(Path.Combine(directory!, file));
        Assert.Equal(subLines, source.Descendants(Cac + "SubInvoiceLine").Count());
        Assert.Equal(payments, source.Elements(Cac + "PrepaidPayment").Count());

        AssertExtensionTermsSurviveEdit(source);
    }

    [Fact]
    public void Nested_lines_payments_and_an_xml_attachment_survive_an_invoice_edit()
    {
        var rewritten = AssertExtensionTermsSurviveEdit(Example());
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        var report = validator.Validate(rewritten);
        Assert.Equal(ValidationScenarios.XRechnungExtensionUblInvoice, report.Scenario);
        Assert.Empty(report.FormatFindings);
        Assert.Empty(report.Errors);
        if (TestInputs.Cen is not null)
        {
            Assert.True(report.IsValid, report.ToString());
        }
    }

    [Fact]
    public void Edits_to_a_nested_item_and_third_party_payment_are_written_in_place()
    {
        var source = Example();
        var invoice = Read(source);
        var line = Assert.Single(invoice.Lines);
        var group = Assert.Single(line.SubLines);
        var leaf = Assert.Single(group.SubLines);
        var payment = Assert.Single(invoice.ThirdPartyPayments);
        Assert.Null(group.Quantity);
        Assert.Null(group.Price);
        var revisedLeaf = leaf with { Item = leaf.Item with { Name = "Survey revision" } };
        var revisedGroup = group with { SubLines = [revisedLeaf] };
        var revised = invoice with
        {
            Lines = [line with { SubLines = [revisedGroup] }],
            ThirdPartyPayments = [payment with { Description = "Revised survey fee" }],
        };

        var bytes = UblWriter.ToBytes(revised);
        var expectedLeaf = source.Element(Cac + "InvoiceLine")!.Element(Cac + "SubInvoiceLine")!.Element(Cac + "SubInvoiceLine")!;
        expectedLeaf.Element(Cac + "Item")!.SetElementValue(Cbc + "Name", "Survey revision");
        source.Element(Cac + "PrepaidPayment")!.SetElementValue(Cbc + "InstructionID", "Revised survey fee");
        Assert.Equal(ExtensionFields(source), ExtensionFields(Load(bytes)));
        Assert.Equal(revised, UblReader.Read(bytes));
        Assert.Equal(bytes, UblWriter.ToBytes(UblReader.Read(bytes)));
    }

    [Fact]
    public void Extension_lines_and_payments_before_the_profile_identifier_are_preserved()
    {
        var source = Example();
        var firstLine = source.Element(Cac + "InvoiceLine")!;
        var secondLine = new XElement(firstLine);
        secondLine.SetElementValue(Cbc + "ID", "2");
        source.Add(secondLine);
        var identifier = source.Element(Cbc + "CustomizationID")!;
        identifier.Remove();
        firstLine.AddAfterSelf(identifier);

        AssertExtensionTermsSurviveEdit(source);
    }

    [Fact]
    public void Other_profiles_skip_malformed_extension_terms_before_the_profile_identifier()
    {
        var simple = XRechnungInvoices.Simple();
        var source = Load(UblWriter.ToBytes(simple));
        source.Element(Cac + "InvoiceLine")!.Add(new XElement(Cac + "SubInvoiceLine",
            new XElement(Cbc + "InvoicedQuantity", "invalid quantity")));
        source.Add(new XElement(Cac + "PrepaidPayment", new XElement(Cbc + "PaidAmount", "invalid amount")));
        var identifier = source.Element(Cbc + "CustomizationID")!;
        identifier.Remove();
        source.Add(identifier);

        Assert.Equal(simple, Read(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Type_81_uses_invoice_for_the_extension_even_when_only_an_attachment_is_present(bool withGroups)
    {
        var source = Example();
        source.SetElementValue(Cbc + "InvoiceTypeCode", "81");
        if (!withGroups)
        {
            source.Element(Cac + "InvoiceLine")!.Elements(Cac + "SubInvoiceLine").Remove();
            source.Elements(Cac + "PrepaidPayment").Remove();
            source.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value = "1190.00";
        }

        var rewritten = Load(AssertExtensionTermsSurviveEdit(source));
        Assert.Equal(source.Name, rewritten.Name);
        Assert.Equal("81", (string?)rewritten.Element(Cbc + "InvoiceTypeCode"));
    }

    [Fact]
    public void Type_81_on_an_ordinary_invoice_still_uses_credit_note()
    {
        var ordinary = XRechnungInvoices.Simple() with { TypeCode = "81" };
        var creditNote = Load(UblWriter.ToBytes(ordinary));
        Assert.Equal(XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"), creditNote.Name);
        Assert.Equal("81", (string?)creditNote.Element(Cbc + "CreditNoteTypeCode"));
    }

    [Fact]
    public void Sub_line_qualifiers_can_be_set_changed_and_cleared()
    {
        var invoice = Read(Example());
        Invoice With(Func<SubInvoiceLine, SubInvoiceLine> edit) =>
            invoice with { Lines = [invoice.Lines[0] with { SubLines = [edit(invoice.Lines[0].SubLines[0])] }] };
        var group = With(line => line with { NetAmountCurrencyCode = "CHF", TaxSchemeId = "GST" });
        var element = Load(UblWriter.ToBytes(group)).Element(Cac + "InvoiceLine")!.Element(Cac + "SubInvoiceLine")!;
        Assert.Equal("CHF", (string?)element.Element(Cbc + "LineExtensionAmount")!.Attribute("currencyID"));
        Assert.Equal("GST", (string?)element.Element(Cac + "Item")!.Element(Cac + "ClassifiedTaxCategory")!.Element(Cac + "TaxScheme"));
        Assert.Equal("EUR", (string?)element.Element(Cac + "SubInvoiceLine")!.Element(Cbc + "LineExtensionAmount")!.Attribute("currencyID"));
        Assert.Equal(group, UblReader.Read(UblWriter.ToBytes(group)));
        Assert.Empty(UblWriter.Preview(group).Findings);

        // Codes that only repeat the default leave the document unchanged.
        foreach (var (net, scheme) in new[] { ("EUR", "VAT"), (" ", "") })
        {
            var implied = With(line => line with { NetAmountCurrencyCode = net, TaxSchemeId = scheme });
            Assert.Equal(UblWriter.ToBytes(invoice), UblWriter.ToBytes(implied));
            Assert.Equal([ExportEffect.Omitted, ExportEffect.Omitted], UblWriter.Preview(implied).Findings.Select(f => f.Effect));
        }

        var untrimmed = With(line => line with { NetAmountCurrencyCode = "CHF " });
        Assert.Equal(ExportEffect.Normalized, Assert.Single(UblWriter.Preview(untrimmed).Findings).Effect);

        var blank = With(line => line with { PriceCurrencyCode = "" });
        Assert.Equal(UblWriter.ToBytes(invoice), UblWriter.ToBytes(blank));
        Assert.Equal(ExportEffect.Omitted, Assert.Single(UblWriter.Preview(blank).Findings).Effect);

        // The group has no price that the currency could belong to.
        var orphan = With(line => line with { PriceCurrencyCode = "CHF" });
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(orphan));
        var finding = Assert.Single(UblWriter.Preview(orphan).Findings);
        Assert.Equal((ExportEffect.InvalidInput, "Lines[0].SubLines[0].PriceCurrencyCode"), (finding.Effect, finding.Field.Path));
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")] // a placeholder that the reader drops
    public void The_price_currency_covers_the_gross_price_and_the_discount(string zeroCurrency)
    {
        var source = Example();
        var price = source.Descendants(Cac + "SubInvoiceLine").Last().Element(Cac + "Price")!;
        price.Element(Cbc + "PriceAmount")!.SetAttributeValue("currencyID", "USD");
        price.Add(new XElement(Cac + "AllowanceCharge",
            new XElement(Cbc + "ChargeIndicator", "false"),
            new XElement(Cbc + "Amount", new XAttribute("currencyID", zeroCurrency), "0.00"),
            new XElement(Cbc + "BaseAmount", new XAttribute("currencyID", "USD"), "1000.00")));

        var invoice = Read(source);
        Assert.Equal("USD", invoice.Lines[0].SubLines[0].SubLines[0].PriceCurrencyCode);
        var written = Load(UblWriter.ToBytes(invoice)).Descendants(Cac + "SubInvoiceLine").Last().Element(Cac + "Price")!;
        Assert.Equal(["USD", "USD", "USD"], written.Descendants().Attributes("currencyID").Select(a => a.Value));
        Assert.Equal(invoice, UblReader.Read(UblWriter.ToBytes(invoice)));
    }

    [Fact]
    public void Lines_before_the_invoice_currency_keep_their_qualifiers_and_order()
    {
        var source = Example();
        var line = source.Element(Cac + "InvoiceLine")!;
        var leaf = source.Descendants(Cac + "SubInvoiceLine").Last();
        leaf.Element(Cbc + "LineExtensionAmount")!.SetAttributeValue("currencyID", "USD");
        var expected = Read(source);
        var second = new XElement(line);
        second.SetElementValue(Cbc + "ID", "2");
        source.Add(second);
        var currency = source.Element(Cbc + "DocumentCurrencyCode")!;
        currency.Remove();
        line.AddAfterSelf(currency);

        var invoice = Read(source);
        Assert.Equal(["1", "2"], invoice.Lines.Select(l => l.Id));
        Assert.Equal(expected.Lines[0], invoice.Lines[0]);
        Assert.Equal("USD", invoice.Lines[1].SubLines[0].SubLines[0].NetAmountCurrencyCode);
        Assert.Null(invoice.Lines[1].SubLines[0].NetAmountCurrencyCode);
    }

    private static XElement Example()
    {
        var source = Load(UblWriter.ToBytes(XRechnungInvoices.Simple() with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
        }));
        var line = source.Element(Cac + "InvoiceLine")!;
        var leaf = new XElement(line) { Name = Cac + "SubInvoiceLine" };
        leaf.SetElementValue(Cbc + "ID", "1.1.1");
        leaf.Element(Cac + "Item")!.SetElementValue(Cbc + "Name", "Survey work");
        var group = new XElement(Cac + "SubInvoiceLine",
            new XElement(Cbc + "ID", "1.1"),
            new XElement(line.Element(Cbc + "LineExtensionAmount")!),
            new XElement(line.Element(Cac + "Item")!),
            leaf);
        line.Add(group);
        source.Element(Cac + "TaxTotal")!.AddBeforeSelf(new XElement(Cac + "PrepaidPayment",
            new XElement(Cbc + "ID", "Subcontractor"),
            new XElement(Cbc + "PaidAmount", new XAttribute("currencyID", "EUR"), "10.80"),
            new XElement(Cbc + "InstructionID", "Survey fee")));
        source.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value = "1200.80";
        source.Element(Cac + "AccountingSupplierParty")!.AddBeforeSelf(new XElement(Cac + "AdditionalDocumentReference",
            new XElement(Cbc + "ID", "schedule"),
            new XElement(Cac + "Attachment", new XElement(Cbc + "EmbeddedDocumentBinaryObject",
                new XAttribute("mimeCode", "application/xml"), new XAttribute("filename", "schedule.xml"),
                Convert.ToBase64String("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<schedule><work quantity=\"2\"/></schedule>\n"u8,
                    Base64FormattingOptions.InsertLineBreaks)))));

        return source;
    }

    private static byte[] AssertExtensionTermsSurviveEdit(XElement source)
    {
        var invoice = Read(source) with { Number = "EDIT-42" };
        var rewritten = UblWriter.ToBytes(invoice);
        var actual = Load(rewritten);

        Assert.Equal("EDIT-42", (string?)actual.Element(Cbc + "ID"));
        Assert.Equal(XRechnungInvoice.ExtensionSpecificationIdentifier, (string?)actual.Element(Cbc + "CustomizationID"));
        Assert.Equal(ExtensionFields(source), ExtensionFields(actual));
        return rewritten;
    }

    // Compare source XML to output XML. Model equality alone would pass if both reads discarded the same fields.
    private static List<string> ExtensionFields(XElement root)
    {
        var fields = new List<string>();
        foreach (var line in root.Elements(Cac + "InvoiceLine"))
        {
            var parentId = (string?)line.Element(Cbc + "ID");
            foreach (var child in line.Elements(Cac + "SubInvoiceLine"))
            {
                AddFields(child, parentId, fields);
            }
        }

        foreach (var group in root.Elements(Cac + "PrepaidPayment").Concat(root.Elements(Cac + "AdditionalDocumentReference")))
        {
            AddFields(group, string.Empty, fields);
        }

        return fields;
    }

    private static void AddFields(XElement element, string? parent, List<string> fields)
    {
        var path = parent + "/" + element.Name.LocalName;
        if (element.HasElements)
        {
            fields.Add(path);
            foreach (var child in element.Elements())
            {
                AddFields(child, path, fields);
            }

            return;
        }

        var value = element.Value;
        if (element.Name == Cbc + "EmbeddedDocumentBinaryObject")
        {
            value = Convert.ToBase64String(Convert.FromBase64String(value));
        }
        else if (element.Attribute("currencyID") is not null || element.Attribute("unitCode") is not null || element.Name == Cbc + "Percent")
        {
            value = ((decimal)element).ToString("G29", CultureInfo.InvariantCulture);
        }

        fields.Add(path + "=" + value);
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))
        {
            fields.Add(path + "/@" + attribute.Name.LocalName + "=" + attribute.Value);
        }
    }

    private static XElement Load(byte[] xml)
    {
        using var stream = new MemoryStream(xml);
        return XElement.Load(stream);
    }

    private static Invoice Read(XElement source)
    {
        using var stream = new MemoryStream();
        source.Save(stream);
        stream.Position = 0;
        return UblReader.Read(stream);
    }
}
