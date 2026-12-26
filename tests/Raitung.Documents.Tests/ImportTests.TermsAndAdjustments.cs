using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Tests;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_value_of_a_payee_in_the_payment_terms_is_omitted(bool withInvoicePayee)
    {
        var xml = WithPricing();
        var settlement = xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single();
        if (withInvoicePayee)
        {
            settlement.Elements(s_ram + "InvoiceCurrencyCode").Single().AddAfterSelf(new XElement(s_ram + "PayeeTradeParty", new XElement(s_ram + "Name", "HIDDEN Factor")));
        }

        var expected = ReadBoth(Bytes(xml)).Invoice;
        var terms = settlement.Elements(s_ram + "SpecifiedTradePaymentTerms").Single();
        terms.Add(new XElement(s_ram + "PayeeTradeParty",
            new XElement(s_ram + "ID", new XAttribute("schemeID", "0088"), "HIDDEN"),
            new XElement(s_ram + "Name", "HIDDEN Factor"),
            new XElement(s_ram + "PostalTradeAddress", new XElement(s_ram + "CityName", "HIDDEN"), new XElement(s_ram + "CountryID", "DE"))));
        Assert.True(CiiSchemaValidator.Validate(Bytes(xml), FacturXRelease.V110).IsValid);
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(expected, report.Invoice);
        Assert.True(report.IsComplete);
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, null), (f.Effect, f.Field)));
        Assert.Equal(["ID[1]", "ID[1]/@schemeID", "Name[1]", "PostalTradeAddress[1]/CityName[1]", "PostalTradeAddress[1]/CountryID[1]"],
            report.Findings.Select(f => f.SourcePath.Split("/SpecifiedTradePaymentTerms[1]/PayeeTradeParty[1]/")[1]));
        Assert.DoesNotContain("HIDDEN", report.Findings.ToString(), StringComparison.Ordinal);
        Assert.True(InvoiceReader.Open(Bytes(xml)).AssessConversion().HasChanges);
    }

    [Fact]
    public void The_sequence_and_base_quantity_of_every_allowance_and_charge_are_omitted()
    {
        var xml = WithPricing();
        var expected = ReadBoth(Bytes(xml)).Invoice;
        var entries = xml.Descendants().Where(e => e.Name.LocalName is "SpecifiedTradeAllowanceCharge" or "AppliedTradeAllowanceCharge").ToArray();
        Assert.Equal(3, entries.Select(e => (e.Name, e.Parent!.Name)).Distinct().Count());
        foreach (var entry in entries)
        {
            AddSequenceAndQuantity(entry);
        }

        Assert.True(CiiSchemaValidator.Validate(Bytes(xml), FacturXRelease.V110).IsValid);
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(expected, report.Invoice);
        Assert.True(report.IsComplete);
        Assert.Equal(entries.Length * 3, report.Findings.Count);
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Omitted, f.Effect));
        Assert.All(report.Findings, f => Assert.NotNull(f.Field));
        Assert.Equal(entries.Length, report.Findings.Count(f => f.SourcePath.EndsWith("/SequenceNumeric[1]", StringComparison.Ordinal)));
        Assert.Equal(entries.Length, report.Findings.Count(f => f.SourcePath.EndsWith("/BasisQuantity[1]", StringComparison.Ordinal)));
        Assert.Equal(entries.Length, report.Findings.Count(f => f.SourcePath.EndsWith("/BasisQuantity[1]/@unitCode", StringComparison.Ordinal)));
        Assert.Contains(report.Findings, f => f.Field == new InvoiceField("Allowances[0]", "BG-20"));
        Assert.Contains(report.Findings, f => f.Field == new InvoiceField("Lines[0].Charges[0]", "BG-28"));
        Assert.Contains(report.Findings, f => f.Field?.Path == "Lines[0].Price.Adjustments[1]");
    }

    [Fact]
    public void The_sequence_and_base_quantity_of_a_plain_price_discount_are_omitted()
    {
        var model = TestInvoices.Simple();
        var line = model.Lines[0];
        var xml = Parse(CiiWriter.ToBytes(model with { Lines = [line with { Price = line.Price with { GrossPrice = line.Price.NetPrice + 1m, PriceDiscount = 1m } }] }));
        AddSequenceAndQuantity(xml.Descendants(s_ram + "AppliedTradeAllowanceCharge").Single());
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(1m, report.Invoice.Lines[0].Price.PriceDiscount);
        Assert.Equal(["/SequenceNumeric[1]", "/BasisQuantity[1]", "/BasisQuantity[1]/@unitCode"],
            report.Findings.Select(f => f.SourcePath.Split("/AppliedTradeAllowanceCharge[1]")[1]));
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, "BT-147"), (f.Effect, f.Field?.Term)));
    }

    [Theory]
    [InlineData("languageID", "de", false)]
    [InlineData("languageID", "", false)]
    [InlineData("unknown", "x", true)]
    public void An_empty_repeated_description_is_only_reported_for_a_qualifier_with_a_meaning(string attribute, string value, bool reported)
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var agreement = xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single();
        var name = new XElement(s_ram + "Name", "Timesheet");
        agreement.Add(new XElement(s_ram + "AdditionalReferencedDocument",
            new XElement(s_ram + "IssuerAssignedID", "DOC-1"), new XElement(s_ram + "TypeCode", "916"), name));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        name.AddBeforeSelf(new XElement(name.Name, new XAttribute(attribute, value)));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Timesheet", Assert.Single(report.Invoice.SupportingDocuments).Description);
        Assert.Equal(reported, report.Findings.Count > 0);
    }

    [Fact]
    public void An_empty_repeated_value_with_a_scheme_or_unknown_part_stays_visible()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var agreement = xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single();
        var id = new XElement(s_ram + "IssuerAssignedID", "DOC-1");
        agreement.Add(new XElement(s_ram + "AdditionalReferencedDocument", id, new XElement(s_ram + "TypeCode", "916")));
        id.AddBeforeSelf(new XElement(id.Name, new XAttribute("schemeID", "0088")));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Collapsed, "BT-122"), (finding.Effect, finding.Field?.Term));
    }

    [Fact]
    public void A_kept_reference_is_checked_in_the_last_of_repeated_line_settlements()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var settlement = xml.Descendants(s_ram + "SpecifiedLineTradeSettlement").First();
        settlement.AddBeforeSelf(new XElement(settlement));
        settlement.Add(new XElement(s_ram + "AdditionalReferencedDocument",
            new XElement(s_ram + "IssuerAssignedID", "OBJ-1"), new XElement(s_ram + "TypeCode", "130")));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("OBJ-1", report.Invoice.Lines[0].ObjectIdentifier!.Value);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(ImportEffect.Unassessed, finding.Effect);
        Assert.EndsWith("/SpecifiedLineTradeSettlement[1]", finding.SourcePath, StringComparison.Ordinal);
    }

    private static void AddSequenceAndQuantity(XElement entry)
    {
        entry.Element(s_ram + "ChargeIndicator")!.AddAfterSelf(new XElement(s_ram + "SequenceNumeric", "1"));
        entry.Element(s_ram + "ActualAmount")!.AddBeforeSelf(new XElement(s_ram + "BasisQuantity", new XAttribute("unitCode", "C62"), "100"));
    }
}
