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
        foreach (var empty in new[] { new ExtendedParty(), new() { Address = new() { CountryCode = "" }, Contacts = [new()] } })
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

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Payer_payee_and_delivery_details_survive_an_unrelated_edit_under_their_own_role(FacturXRelease release)
    {
        var invoice = WithSettlementParties();
        var bytes = CiiWriter.ToBytes(invoice, release);
        Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
        var report = ReadBoth(bytes);
        Assert.Empty(report.Findings);
        Assert.Empty(InvoiceComparer.Compare(invoice, report.Invoice));
        Assert.Equal((invoice.Payer, invoice.Payee, invoice.Delivery), (report.Invoice.Payer, report.Invoice.Payee, report.Invoice.Delivery));
        Assert.Equal(("ISSUER-REF", "REMITTANCE"), (report.Invoice.InvoiceIssuerReference, report.Invoice.PaymentInstructions!.RemittanceInformation));
        Assert.Null(report.Invoice.Invoicee);

        var xml = Parse(bytes);
        xml.Descendants(s_ram + "BuyerReference").Single().Value = "Edited";
        var edited = CiiWriter.ToBytes(report.Invoice with { BuyerReference = "Edited" }, release);
        Assert.Equal(Raitung.Tests.XmlCanonical.Lines(Bytes(xml)), Raitung.Tests.XmlCanonical.Lines(edited));

        var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
        Assert.True(verdict.IsValid, verdict.ToString());
    }

    [Fact]
    public void Details_are_kept_when_the_profile_comes_last_and_empty_elements_add_none()
    {
        var invoice = WithSettlementParties();
        var xml = Parse(CiiWriter.ToBytes(invoice));
        var context = xml.Elements().First();
        Assert.Equal("ExchangedDocumentContext", context.Name.LocalName);
        context.Remove();
        xml.Add(context);
        var late = ReadBoth(Bytes(xml));
        Assert.Empty(late.Findings);
        Assert.Equal((invoice.Payer, invoice.Payee, invoice.Delivery), (late.Invoice.Payer, late.Invoice.Payee, late.Invoice.Delivery));

        XElement[] Empty() => [new(s_ram + "ID"), new(s_ram + "GlobalID"), new(s_ram + "RoleCode"), new(s_ram + "DefinedTradeContact", new XElement(s_ram + "PersonName")),
            new(s_ram + "SpecifiedTaxRegistration", new XElement(s_ram + "ID"))];
        xml.Descendants(s_ram + "PayerTradeParty").Single().ReplaceNodes(Empty());
        xml.Descendants(s_ram + "PayeeTradeParty").Single().ReplaceNodes(new XElement(s_ram + "Name", "Payee"), Empty());
        xml.Descendants(s_ram + "ShipToTradeParty").Single().ReplaceNodes(new XElement(s_ram + "Name", "Site"), Empty());
        xml.Descendants(s_ram + "InvoiceIssuerReference").Single().Value = " ";
        var empty = ReadBoth(Bytes(xml));
        Assert.Empty(empty.Findings);
        Assert.Equal((null, null, null, null), (empty.Invoice.Payer, empty.Invoice.InvoiceIssuerReference, empty.Invoice.Payee!.Details, empty.Invoice.Delivery!.Details));

        xml.Descendants(s_ram + "PayeeTradeParty").Single().Element(s_ram + "ID")!.Value = "A";
        empty = ReadBoth(Bytes(xml));
        Assert.Empty(empty.Findings);
        Assert.Equal((new Identifier("A"), null), (empty.Invoice.Payee!.Identifier, empty.Invoice.Payee.Details));
    }

    [Fact]
    public void Party_details_block_a_target_that_has_no_place_for_them_until_they_are_removed()
    {
        var invoice = WithSettlementParties();
        string[] fields = ["Delivery.Details", "InvoiceIssuerReference", "Payee.Details", "Payer"];
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var other = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            var plain = other with { Payer = null, InvoiceIssuerReference = null, Payee = other.Payee! with { Details = null }, Delivery = other.Delivery! with { Details = null } };
            foreach (var preview in new Func<Invoice, InvoiceExportReport>[] { i => CiiWriter.Preview(i), UblWriter.Preview })
            {
                Assert.Equal(fields, preview(other).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field.Path).Order(StringComparer.Ordinal));
                Assert.DoesNotContain(preview(plain).Findings, f => f.Effect == ExportEffect.RejectedByWriter);
            }

            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(other));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(other));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(plain with { Payee = other.Payee }));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(plain with { Delivery = other.Delivery }));
            Assert.Equal(plain.Payee, UblReader.Read(UblWriter.ToBytes(plain)).Payee);
            Assert.Equal(plain.Payee, CiiReader.Read(CiiWriter.ToBytes(plain)).Payee);
        }

        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(CiiWriter.ToBytes(invoice)).AssessConversion().Status);
    }

    [Fact]
    public void The_preview_follows_an_identifier_that_moves_in_front()
    {
        var invoice = WithSettlementParties();
        invoice = invoice with
        {
            Payer = null,
            Delivery = new() { Name = "Site", Details = new() },
            Payee = new() { Name = "Payee", Identifier = new("4000001000005", "0088"), Details = new() { AdditionalIdentifiers = [new(" "), new("LOCAL"), new("4000001000012", "0088")] } },
        };
        Assert.Equal(
        [
            (ExportEffect.Normalized, "Payee.Identifier", "Payee.Details.AdditionalIdentifiers[0]"),
            (ExportEffect.Omitted, "Payee.Details.AdditionalIdentifiers[0]", null),
            (ExportEffect.Normalized, "Payee.Details.AdditionalIdentifiers[1]", "Payee.Identifier"),
            (ExportEffect.Normalized, "Payee.Details.AdditionalIdentifiers[2]", "Payee.Details.AdditionalIdentifiers[1]"),
            (ExportEffect.Omitted, "Delivery.Details", null),
        ], CiiWriter.Preview(invoice).Findings.Select(f => (f.Effect, f.Field.Path, f.TargetField?.Path)));
        var read = CiiReader.Read(CiiWriter.ToBytes(invoice));
        Assert.Equal(new Identifier("LOCAL"), read.Payee!.Identifier);
        Assert.Equal(["4000001000005", "4000001000012"], read.Payee.Details!.AdditionalIdentifiers.Select(i => i.Value));
        Assert.Null(read.Delivery!.Details);
    }

    [Fact]
    public void A_comparison_names_the_changed_detail_of_each_party()
    {
        var before = WithSettlementParties();
        var after = before with
        {
            Payer = before.Payer! with { Contacts = [before.Payer.Contacts[0] with { TypeCode = "X", Telephone = "1" }, before.Payer.Contacts[1]] },
            InvoiceIssuerReference = "Other",
            Payee = before.Payee! with { Details = before.Payee.Details! with { Address = before.Payee.Details.Address! with { City = "Other" }, AdditionalIdentifiers = [new("X", "0088")] } },
            Delivery = before.Delivery! with { Details = before.Delivery.Details! with { TaxRegistrations = [new("X", "VA")], LegalRegistrationIdentifier = new("Y", "0002") } },
        };
        Assert.Equal(["BT-X-486", "BT-X-487", "BT-X-204", "BT-60", "BT-X-253", "BT-X-153", "BT-X-161"], InvoiceComparer.Compare(before, after).Select(d => d.Before!.Term));
    }

    private static Invoice WithSettlementParties()
    {
        var invoice = Raitung.Tests.XRechnungInvoices.Simple();
        var name = invoice.Buyer.Name!;
        var party = ExtendedPartyWithEverything(name, "PAYEE");
        var ship = ExtendedPartyWithEverything(name, "SHIP");
        return invoice with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            PaymentInstructions = invoice.PaymentInstructions! with { RemittanceInformation = "REMITTANCE" },
            InvoiceIssuerReference = "ISSUER-REF",
            Payer = ExtendedPartyWithEverything(name, "PAYER"),
            Payee = new()
            {
                Name = name, Identifier = new("PAYEE-1"), LegalRegistrationIdentifier = new("PAYEE-LEGAL", "0002"),
                Details = new()
                {
                    AdditionalIdentifiers = [new("4000001000005", "0088")], TradingName = party.TradingName, RoleCode = party.RoleCode, LegalAddress = party.LegalAddress,
                    Address = party.Address, ElectronicAddress = party.ElectronicAddress, TaxRegistrations = party.TaxRegistrations, Contacts = party.Contacts,
                },
            },
            Delivery = new()
            {
                Name = name, LocationIdentifier = new("SHIP-1"), Address = ship.Address, ActualDeliveryDate = invoice.Delivery?.ActualDeliveryDate ?? invoice.IssueDate,
                Details = new()
                {
                    AdditionalIdentifiers = [new("4000001000012", "0088")], TradingName = ship.TradingName, RoleCode = ship.RoleCode, LegalAddress = ship.LegalAddress,
                    LegalRegistrationIdentifier = ship.LegalRegistrationIdentifier, ElectronicAddress = ship.ElectronicAddress, TaxRegistrations = ship.TaxRegistrations, Contacts = ship.Contacts,
                },
            },
        };
    }

    private static Invoice WithInvoicee()
    {
        var invoice = Raitung.Tests.XRechnungInvoices.Simple();
        return invoice with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Invoicee = ExtendedPartyWithEverything(invoice.Buyer.Name!, "INVOICEE"),
        };
    }

    private static ExtendedParty ExtendedPartyWithEverything(string name, string prefix) => new()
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
