using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void An_extended_invoicee_survives_an_unrelated_edit(FacturXRelease release)
    {
        var invoice = WithInvoicee();
        var bytes = CiiWriter.ToBytes(invoice, release);
        Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
        var report = ReadBoth(bytes);
        Assert.Empty(report.Findings);
        Assert.Empty(InvoiceComparer.Compare(invoice, report.Invoice));
        Assert.Equal(invoice.Invoicee, report.Invoice.Invoicee);

        // The buyer has the same name. Neither party takes anything from the other.
        Assert.Equal(invoice.Buyer, report.Invoice.Buyer);
        Assert.NotEqual(report.Invoice.Buyer.Identifiers, report.Invoice.Invoicee!.Identifiers);

        var xml = Parse(bytes);
        xml.Descendants(s_ram + "BuyerReference").Single().Value = "Edited";
        var edited = CiiWriter.ToBytes(report.Invoice with { BuyerReference = "Edited" }, release);
        Assert.Equal(Raitung.Tests.XmlCanonical.Lines(Bytes(xml)), Raitung.Tests.XmlCanonical.Lines(edited));

        var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
        Assert.True(verdict.IsValid, verdict.ToString());
    }

    [Fact]
    public void A_missing_invoicee_is_never_filled_from_the_buyer_and_a_payer_stays_a_separate_party()
    {
        var xml = Parse(CiiWriter.ToBytes(WithInvoicee() with { Invoicee = null }));
        Assert.Empty(xml.Descendants(s_ram + "InvoiceeTradeParty"));
        xml.Descendants(s_ram + "InvoiceCurrencyCode").Single().AddAfterSelf(new XElement(s_ram + "InvoiceeTradeParty"));
        Assert.Null(ReadBoth(Bytes(xml)).Invoice.Invoicee);
        xml.Descendants(s_ram + "InvoiceeTradeParty").Single().AddBeforeSelf(new XElement(s_ram + "InvoiceeTradeParty", new XElement(s_ram + "Name", "First")));
        var repeated = ReadBoth(Bytes(xml));
        Assert.Null(repeated.Invoice.Invoicee);
        Assert.Equal(ImportEffect.Omitted, Assert.Single(repeated.Findings).Effect);
        xml.Descendants(s_ram + "InvoiceeTradeParty").Remove();
        xml.Descendants(s_ram + "InvoiceCurrencyCode").Single().AddAfterSelf(new XElement(s_ram + "PayerTradeParty", new XElement(s_ram + "Name", "Payer")));
        Assert.Null(ReadBoth(Bytes(xml)).Invoice.Invoicee);
    }

    [Fact]
    public void Another_profile_reports_every_part_of_an_invoicee()
    {
        var xml = Parse(CiiWriter.ToBytes(WithInvoicee() with { Invoicee = null, SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier }));
        xml.Descendants(s_ram + "InvoiceCurrencyCode").Single().AddAfterSelf(FullParty("InvoiceeTradeParty"));
        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.Invoicee);
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, null), (f.Effect, f.Field)));
        Assert.Equal(s_allPartyParts, report.Findings.Select(f => f.SourcePath.Split("/InvoiceeTradeParty[1]")[1]));
    }

    [Fact]
    public void An_invoicee_blocks_a_target_that_has_no_place_for_it()
    {
        var invoice = WithInvoicee();
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var other = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            foreach (var preview in new[] { CiiWriter.Preview(other), UblWriter.Preview(other) })
            {
                Assert.Equal(new InvoiceField("Invoicee", "BG-X-36"), Assert.Single(preview.Findings, f => f.Effect == ExportEffect.RejectedByWriter).Field);
                Assert.DoesNotContain(invoice.Invoicee!.Name!, preview.ToString(), StringComparison.Ordinal);
            }

            var cii = Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(other));
            var ubl = Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(other));
            Assert.All([cii, ubl], e => Assert.Contains("BG-X-36", e.Message, StringComparison.Ordinal));
        }

        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(CiiWriter.ToBytes(invoice)).AssessConversion().Status);
    }

    [Fact]
    public void Unsupported_parts_of_an_invoicee_are_reported_and_never_stop_the_read()
    {
        var xml = Parse(CiiWriter.ToBytes(WithInvoicee()));
        var party = xml.Descendants(s_ram + "InvoiceeTradeParty").Single();
        party.ReplaceWith(FullParty("InvoiceeTradeParty"));
        party = xml.Descendants(s_ram + "InvoiceeTradeParty").Single();
        party.Element(s_ram + "PostalTradeAddress")!.Element(s_ram + "CountryID")!.Remove();
        party.Element(s_ram + "ID")!.SetAttributeValue("schemeID", "CUSTOMER");
        party.Descendants(s_ram + "EmailURIUniversalCommunication").Elements(s_ram + "URIID").Single().SetAttributeValue("schemeID", "SMTP");
        party.Element(s_ram + "RoleCode")!.Add(new XElement(s_ram + "Name", "hidden"));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(["hidden-id"], report.Invoice.Invoicee!.Identifiers.Where(i => i.SchemeId is null).Select(i => i.Value));
        Assert.Equal(string.Empty, report.Invoice.Invoicee.Address!.CountryCode);
        Assert.Equal(
            ["/DefinedTradeContact[1]/EmailURIUniversalCommunication[1]/URIID[1]/@schemeID", "/Description[1]", "/ID[1]/@schemeID", "/RoleCode[1]"],
            report.Findings.Select(f => f.SourcePath.Split("/InvoiceeTradeParty[1]")[1]).Order(StringComparer.Ordinal));
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Omitted, f.Effect));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_preview_names_empty_parts_of_an_invoicee()
    {
        var invoice = WithInvoicee() with
        {
            Invoicee = new()
            {
                Name = "Kept", TradingName = " ", RoleCode = "", Identifiers = [new("A"), new("", "0088")], TaxRegistrations = [new("", "VA")],
                Contacts = [new(), new() { Name = "Person", Fax = "" }], Address = new() { CountryCode = "DE", Line3 = " " },
            },
        };
        var findings = CiiWriter.Preview(invoice).Findings;
        Assert.All(findings, f => Assert.Equal(ExportEffect.Omitted, f.Effect));
        Assert.Equal(["BG-X-36", "BT-X-225", "BT-X-228", "BT-X-232", "BT-X-237", "BT-X-242", "BT-X-554"], findings.Select(f => f.Field.Term).Order(StringComparer.Ordinal));
        foreach (var empty in new[] { new TradeParty(), new() { Address = new() { CountryCode = "" }, Contacts = [new()] } })
        {
            Assert.Equal("Invoicee", Assert.Single(CiiWriter.Preview(invoice with { Invoicee = empty }).Findings).Field.Path);
            Assert.Null(CiiReader.Read(CiiWriter.ToBytes(invoice with { Invoicee = empty })).Invoicee);
        }

        var padded = CiiWriter.Preview(invoice with { Invoicee = new() { Name = "Kept", RoleCode = " IV ", TaxRegistrations = [new("DE111111125", " ")], LegalAddress = new() { CountryCode = "" } } });
        Assert.Equal([(ExportEffect.Normalized, "Invoicee.RoleCode"), (ExportEffect.Omitted, "Invoicee.LegalAddress"), (ExportEffect.Omitted, "Invoicee.TaxRegistrations[0].SchemeId")],
            padded.Findings.Select(f => (f.Effect, f.Field.Path)));

        var moved = CiiWriter.Preview(invoice with { Invoicee = new() { Contacts = [new(), new() { TypeCode = " AP" }], TaxRegistrations = [new("", "VA"), new("123 ", "FC")] } });
        Assert.Equal(["Invoicee.TaxRegistrations[0].Value", "Invoicee.Contacts[0].TypeCode"], moved.Findings.Where(f => f.Effect == ExportEffect.Normalized).Select(f => f.TargetField!.Path));
    }

    [Fact]
    public void A_comparison_names_the_changed_part_of_an_invoicee()
    {
        var before = WithInvoicee();
        var after = before with
        {
            Invoicee = before.Invoicee! with
            {
                Identifiers = [before.Invoicee.Identifiers[0], new("4000001000098", "0088"), before.Invoicee.Identifiers[2]],
                LegalAddress = before.Invoicee.LegalAddress! with { City = "Other" },
                Contacts = [before.Invoicee.Contacts[0] with { Email = null }, before.Invoicee.Contacts[1]],
            },
        };
        Assert.Equal(["BT-X-225", "BT-X-465", "BT-X-233"], InvoiceComparer.Compare(before, after).Select(d => d.Before!.Term));
    }

    private static Invoice WithInvoicee()
    {
        var invoice = Raitung.Tests.XRechnungInvoices.Simple();
        return invoice with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Invoicee = TradePartyWithEverything(invoice.Buyer.Name!, "INVOICEE"),
        };
    }

    private static TradeParty TradePartyWithEverything(string name, string prefix) => new()
    {
        Name = name,
        TradingName = prefix + " trading",
        Identifiers = [new(prefix + "-1"), new("4000001000005", "0088"), new(prefix + "-DUNS", "0060")],
        RoleCode = "IV",
        LegalRegistrationIdentifier = new(prefix + "-LEGAL", "0002"),
        LegalAddress = new() { Line1 = "Legal street 1", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
        TaxRegistrations = [new("DE111111125", "VA")],
        ElectronicAddress = new(prefix + "@example.com", "EM"),
        Address = new() { Line1 = "Line 1", Line2 = "Line 2", Line3 = "Line 3", PostCode = "20095", City = "Hamburg", CountrySubdivision = "HH", CountryCode = "DE" },
        Contacts =
        [
            new() { Name = "First Person", DepartmentName = "Accounts", TypeCode = "AP", Telephone = "+49 40 1", Fax = "+49 40 2", Email = "accounts@example.com" },
            new() { DepartmentName = "Second department" },
        ],
    };
}
