using System.Text;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed class ImportTests
{
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_cac = UblNamespaces.Cac;
    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;

    [Fact]
    public void Two_missing_delivery_locations_are_visible_even_when_both_documents_validate()
    {
        var simple = CiiReader.Read(Fixtures.Read("cii/simple.xml"));
        var model = InvoiceCalculator.Calculate(simple with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Lines = [simple.Lines[0], simple.Lines[0] with { Id = "2" }],
        });
        var xml = Parse(CiiWriter.ToBytes(model));
        var index = 0;
        foreach (var delivery in xml.Descendants(s_ram + "SpecifiedLineTradeDelivery"))
        {
            delivery.Add(new XElement(s_ram + "ShipToTradeParty", new XElement(s_ram + "ID", ++index)));
        }

        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.True(report.IsComplete);
        Assert.Equal(model, report.Invoice);
        Assert.Equal(2, report.Findings.Count);
        for (var i = 0; i < 2; i++)
        {
            var finding = report.Findings[i];
            Assert.Equal(ImportEffect.Omitted, finding.Effect);
            Assert.Equal(new InvoiceField($"Lines[{i}]", "BG-25"), finding.Field);
            Assert.Contains($"/IncludedSupplyChainTradeLineItem[{i + 1}]/SpecifiedLineTradeDelivery[1]/ShipToTradeParty[1]", finding.SourcePath, StringComparison.Ordinal);
            Assert.True(finding.LineNumber > 0 && finding.LinePosition > 0);
        }

        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
            Assert.Equal(ValidationStatus.Valid, validator.Validate(bytes).Status);
            Assert.Equal(ValidationStatus.Valid, validator.Validate(CiiWriter.ToBytes(report.Invoice, release)).Status);
        }
    }

    [Fact]
    public void Extended_contact_and_order_terms_show_the_discarded_occurrences()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value =
            InvoiceProfiles.Extended.SpecificationIdentifier;
        var contact = xml.Descendants(s_ram + "DefinedTradeContact").Single();
        contact.AddAfterSelf(new XElement(contact.Name, new XElement(s_ram + "PersonName", "Second")));
        xml.Descendants(s_ram + "SpecifiedLineTradeAgreement").Single().AddFirst(
            new XElement(s_ram + "BuyerOrderReferencedDocument", new XElement(s_ram + "IssuerAssignedID", "hidden"), new XElement(s_ram + "LineID", "42")));
        xml.Descendants(s_ram + "BilledQuantity").Single().AddAfterSelf(new XElement(s_ram + "PackageQuantity", "3"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Second", report.Invoice.Seller.Contact!.Name);
        Assert.Equal("42", report.Invoice.Lines[0].PurchaseOrderLineReference);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Path == "Seller.Contact" && f.SourcePath.EndsWith("DefinedTradeContact[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.SourcePath.EndsWith("IssuerAssignedID[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.SourcePath.EndsWith("PackageQuantity[1]", StringComparison.Ordinal));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Ubl_dates_repeated_notes_extensions_and_unassessed_attributes_are_distinct(string file)
    {
        var xml = Parse(Fixtures.Read(file));
        var line = xml.Descendants().First(e => e.Name == s_cac + "InvoiceLine" || e.Name == s_cac + "CreditNoteLine");
        line.AddFirst(new XElement(s_cbc + "Note", "First"), new XElement(s_cbc + "Note", "Other"));
        xml.Element(s_cbc + "IssueDate")!.Value += "+02:00";
        xml.Element(s_cbc + "ID")!.SetAttributeValue("custom", "unmapped");
        XNamespace ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
        xml.AddFirst(new XElement(ext + "UBLExtensions", new XElement(ext + "UBLExtension", "payload")));

        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal("First", report.Invoice.Lines[0].Note);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Changed && f.Field == new InvoiceField("IssueDate", "BT-2"));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field == new InvoiceField("Lines[0].Note", "BT-127") && f.SourcePath.EndsWith("/Note[2]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.UnsupportedExtension && f.SourcePath.EndsWith("/UBLExtensions[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Unassessed && f.SourcePath.EndsWith("/@custom", StringComparison.Ordinal));
        Assert.DoesNotContain("payload", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Repeated_ubl_elements_advance_the_reader_and_keep_the_first_value()
    {
        var xml = Parse(Fixtures.Read("ubl/credit-note.xml"));
        var terms = xml.Element(s_cac + "PaymentTerms")!;
        var first = terms.Element(s_cbc + "Note")!.Value;
        terms.Add(new XElement(s_cbc + "Note", "Later"));
        var party = xml.Descendants(s_cac + "Party").First();
        party.Add(new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "First")),
            new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "Later")));
        var bytes = Bytes(xml);
        var direct = UblReader.Read(bytes);
        Assert.Equal(first, direct.PaymentTerms);
        Assert.Equal("First", direct.Seller.TradingName);
        var report = ReadBoth(bytes);
        Assert.Equal(direct, report.Invoice);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Term == "BT-20");
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Term == "BT-28");
    }

    [Theory]
    [InlineData("cii/simple.xml")]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Prefixes_comments_and_spacing_between_elements_are_irrelevant(string file)
    {
        var xml = Parse(Fixtures.Read(file));
        var ns = file.StartsWith("cii", StringComparison.Ordinal) ? s_ram : s_cbc;
        xml.Attributes().Single(a => a.IsNamespaceDeclaration && a.Value == ns.NamespaceName).Remove();
        xml.SetAttributeValue(XNamespace.Xmlns + "other", ns.NamespaceName);
        xml.AddFirst(new XComment("ignored"));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Reader_failure_keeps_the_same_diagnostic_and_original_bytes()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.Element(s_cbc + "ID")!.Remove();
        var bytes = Bytes(xml);
        var document = InvoiceReader.Open(bytes);
        var expected = Assert.Throws<InvoiceReadException>(() => document.ReadInvoice());
        var actual = Assert.Throws<InvoiceReadException>(() => document.ReadWithReport());
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(bytes, document.Xml.ToArray());
    }

    [Fact]
    public void The_ubl_reader_can_change_a_decimal_beyond_model_precision()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        var price = xml.Descendants(s_cbc + "PriceAmount").Single();
        price.Value = "100.000000000000000000000000000001";
        var changed = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal(ImportEffect.Changed, changed.Effect);
        Assert.Equal(new InvoiceField("Lines[0].Price.NetPrice", "BT-146"), changed.Field);
        price.Value = "100.000000000000000000000000000000";
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
    }

    [Fact]
    public void A_covered_zero_discount_and_an_unknown_section_do_not_cancel_each_other()
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var line = model.Lines[0];
        var xml = Parse(UblWriter.ToBytes(model with
        {
            Lines = [line with { Price = line.Price with { GrossPrice = 100m, PriceDiscount = 0m } }],
        }));
        xml.Add(new XElement(s_cac + "DeliveryTerms", new XElement(s_cbc + "ID", "test")));
        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.Field == new InvoiceField("Lines[0].Price.PriceDiscount", "BT-147"));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Unassessed && f.SourcePath.EndsWith("/DeliveryTerms[1]", StringComparison.Ordinal));
    }

    [Fact]
    public void Price_variations_are_not_mistaken_for_discarded_applied_prices()
    {
        var report = ReadBoth(Fixtures.Read("factur-x-1.10/extended-price-variations.xml"));
        Assert.NotEmpty(report.Invoice.Lines[0].Price.NetPriceVariations);
        Assert.False(report.IsComplete);
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Unassessed, f.Effect));
    }

    [Fact]
    public void Excessive_findings_leave_an_explicit_unassessed_remainder()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.Add(Enumerable.Range(0, 4100).Select(_ => new XElement(s_cbc + "Unknown", "test")));
        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal(4097, report.Findings.Count);
        Assert.Equal("/", report.Findings[^1].SourcePath);
    }

    private static XElement Parse(byte[] bytes) => XElement.Load(new MemoryStream(bytes));

    private static byte[] Bytes(XElement xml) => Encoding.UTF8.GetBytes(xml.ToString());

    private static InvoiceImportReport ReadBoth(byte[] bytes)
    {
        var original = bytes.ToArray();
        using var stream = new ShortReadStream(bytes);
        var document = InvoiceReader.Open(stream);
        var a = document.ReadWithReport();
        var b = InvoiceReader.Open(bytes).ReadWithReport();
        Assert.Equal(document.ReadInvoice(), a.Invoice);
        Assert.Equal(b.Invoice, a.Invoice);
        Assert.Equal(b.Findings, a.Findings);
        Assert.Equal(original, bytes);
        Assert.Equal(original, document.Xml.ToArray());
        Assert.Equal(bytes.Length, stream.BytesRead);
        Assert.True(stream.CanRead);
        return a;
    }
}
