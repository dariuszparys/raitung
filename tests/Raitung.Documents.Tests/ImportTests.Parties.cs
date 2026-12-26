using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly string[] s_allPartyParts =
    [
        "/ID[1]", "/GlobalID[1]", "/GlobalID[1]/@schemeID", "/Name[1]", "/RoleCode[1]", "/Description[1]",
        "/SpecifiedLegalOrganization[1]/ID[1]", "/SpecifiedLegalOrganization[1]/ID[1]/@schemeID", "/SpecifiedLegalOrganization[1]/TradingBusinessName[1]",
        "/DefinedTradeContact[1]/PersonName[1]", "/DefinedTradeContact[1]/EmailURIUniversalCommunication[1]/URIID[1]",
        "/PostalTradeAddress[1]/PostcodeCode[1]", "/PostalTradeAddress[1]/LineOne[1]", "/PostalTradeAddress[1]/LineTwo[1]",
        "/PostalTradeAddress[1]/LineThree[1]", "/PostalTradeAddress[1]/CityName[1]", "/PostalTradeAddress[1]/CountryID[1]",
        "/PostalTradeAddress[1]/CountrySubDivisionName[1]",
        "/URIUniversalCommunication[1]/URIID[1]", "/URIUniversalCommunication[1]/URIID[1]/@schemeID",
        "/SpecifiedTaxRegistration[1]/ID[1]", "/SpecifiedTaxRegistration[1]/ID[1]/@schemeID",
        "/SpecifiedTaxRegistration[2]/ID[1]", "/SpecifiedTaxRegistration[2]/ID[1]/@schemeID",
    ];

    [Theory]
    [InlineData(true, "380")]
    [InlineData(false, "380")]
    [InlineData(false, "381")]
    public void Payee_tax_representative_and_delivery_fields_that_are_kept_give_no_findings(bool cii, string type)
    {
        var report = ReadBoth(Bytes(WithParties(cii, type)));
        Assert.Equal("Common name", report.Invoice.Payee!.Name);
        Assert.Equal(new Identifier("PAYEE-LEGAL", "0002"), report.Invoice.Payee.LegalRegistrationIdentifier);
        Assert.Equal("DE987654321", report.Invoice.TaxRepresentative!.VatIdentifier);
        Assert.Empty(report.Findings);
    }

    [Theory]
    [InlineData("ApplicableHeaderTradeAgreement", "SalesAgentTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "BuyerTaxRepresentativeTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "ProductEndUserTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "BuyerAgentTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "BuyerRequisitionerTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "BuyerAssignedAccountantTradeParty")]
    [InlineData("ApplicableHeaderTradeAgreement", "SellerAssignedAccountantTradeParty")]
    [InlineData("ApplicableHeaderTradeSettlement", "UltimatePayeeTradeParty")]
    [InlineData("ApplicableHeaderTradeDelivery", "UltimateShipToTradeParty")]
    [InlineData("ApplicableHeaderTradeDelivery", "ShipFromTradeParty")]
    [InlineData("ApplicableHeaderTradeSettlement", "InvoicerTradeParty")]
    public void Every_part_of_a_party_without_a_model_property_is_omitted(string section, string name)
    {
        var xml = WithParties(cii: true, "380");
        var expected = ReadBoth(Bytes(xml)).Invoice;
        xml.Descendants(s_ram + section).Single().Add(FullParty(name));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(expected, report.Invoice);
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, null), (f.Effect, f.Field)));
        Assert.Equal(s_allPartyParts, report.Findings.Select(f => f.SourcePath.Split($"/{section}[1]/{name}[1]")[1]));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void D16b_party_details_are_omitted_one_by_one_and_its_notes_stay_unassessed()
    {
        var xml = WithParties(cii: true, "380");
        XElement Part(string name, params object[] content) => new(s_ram + name, content);
        xml.Descendants(s_ram + "ShipToTradeParty").Single().Add(
            Part("DefinedTradeContact", Part("JobTitle", "hidden"), Part("MobileTelephoneUniversalCommunication", Part("ChannelCode", "hidden")),
                Part("SpecifiedNote", Part("Content", "hidden"))),
            Part("EndPointURIUniversalCommunication", Part("URIID", "hidden")));
        xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Add(
            Part("InvoicerTradeParty", Part("PostalTradeAddress", Part("StreetName", "hidden"), Part("BuildingNumber", "hidden"))));

        Assert.Equal(
            [
                (ImportEffect.Omitted, "JobTitle[1]"), (ImportEffect.Omitted, "ChannelCode[1]"), (ImportEffect.Unassessed, "SpecifiedNote[1]"),
                (ImportEffect.Omitted, "URIID[1]"), (ImportEffect.Omitted, "StreetName[1]"), (ImportEffect.Omitted, "BuildingNumber[1]"),
            ],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
    }

    [Fact]
    public void The_finding_for_a_lost_value_covers_its_qualifiers_but_no_unknown_attribute()
    {
        var xml = WithParties(cii: true, "380");
        XNamespace foreign = "urn:example:notes";
        XAttribute[] Unknown() => [new(foreign + "note", "hidden"), new("custom", "hidden"), new("uri", "hidden")];
        xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Add(new XElement(s_ram + "InvoicerTradeParty",
            new XElement(s_ram + "GlobalID", new XAttribute("schemeID", "0088"), new XAttribute("schemeAgencyID", "9"), Unknown(), "hidden"),
            new XElement(s_ram + "Name", new XAttribute("languageID", "de"), Unknown(), "hidden"),
            new XElement(s_ram + "RoleCode", new XAttribute("listID", "3035"), "hidden")));

        Assert.Equal(
            [
                (ImportEffect.Omitted, "GlobalID[1]"), (ImportEffect.Omitted, "@schemeID"),
                (ImportEffect.Unassessed, "@note"), (ImportEffect.Unassessed, "@custom"), (ImportEffect.Unassessed, "@uri"),
                (ImportEffect.Omitted, "Name[1]"),
                (ImportEffect.Unassessed, "@note"), (ImportEffect.Unassessed, "@custom"), (ImportEffect.Unassessed, "@uri"),
                (ImportEffect.Omitted, "RoleCode[1]"),
            ],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
    }

    [Theory]
    [InlineData("BuyerReference", "languageID", "currencyID")]
    [InlineData("TaxBasisTotalAmount", "currencyID", "languageID")]
    [InlineData("BilledQuantity", "unitCode", "listID")]
    [InlineData("InvoiceCurrencyCode", "listID", "unitCode")]
    [InlineData("DateTimeString", "format", "languageID")]
    public void A_displaced_cii_value_covers_only_the_attributes_of_its_type(string name, string known, string other)
    {
        var xml = WithParties(cii: true, "380");
        if (name == "BuyerReference")
        {
            xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Elements(s_ram + name).Remove();
            xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().AddFirst(new XElement(s_ram + name, "kept"));
        }

        var kept = xml.Descendants().First(e => e.Name.LocalName == name);
        var displaced = new XElement(kept.Name, new XAttribute(known, known == "format" ? "102" : "x"), new XAttribute(other, "x"), kept.Value);
        kept.AddBeforeSelf(displaced);
        Assert.Equal([(ImportEffect.Collapsed, name + "[1]"), (ImportEffect.Unassessed, "@" + other)],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
    }

    [Fact]
    public void Qualifiers_of_displaced_ubl_dates_and_names_of_empty_codes_stay_visible()
    {
        var xml = WithParties(cii: false, "380");
        xml.Elements(s_cbc + "DueDate").Remove();
        xml.Element(s_cbc + "IssueDate")!.AddAfterSelf(new XElement(s_cbc + "DueDate", "2026-12-31"));
        xml.Elements(s_cac + "PaymentMeans").First().Add(new XElement(s_cbc + "PaymentDueDate", new XAttribute("languageID", "de"), "2026-12-31"));
        Assert.Contains(ReadBoth(Bytes(xml)).Findings, f => f.Effect == ImportEffect.Unassessed && f.SourcePath.EndsWith("/PaymentDueDate[1]/@languageID", StringComparison.Ordinal));

        var cii = WithParties(cii: true, "380");
        cii.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Add(new XElement(s_ram + "InvoicerTradeParty",
            new XElement(s_ram + "RoleCode", new XAttribute("name", "hidden"), new XAttribute("listID", "3035"))));
        var finding = Assert.Single(ReadBoth(Bytes(cii)).Findings);
        Assert.Equal((ImportEffect.Omitted, "@name"), (finding.Effect, finding.SourcePath.Split('/')[^1]));
    }

    [Fact]
    public void Empty_ids_of_a_party_are_not_lost_and_do_not_stand_for_a_displaced_one()
    {
        var xml = WithParties(cii: true, "380");
        xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Add(
            new XElement(s_ram + "InvoicerTradeParty", new XElement(s_ram + "GlobalID", new XAttribute("schemeID", ""))));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        var id = xml.Descendants(s_ram + "InvoicerTradeParty").Single().Element(s_ram + "GlobalID")!;
        id.Add(new XAttribute("schemeAgencyID", "9"), new XAttribute(XNamespace.Xml + "space", "preserve"));
        id.AddAfterSelf(new XElement(s_ram + "Description", new XAttribute("languageID", "de")));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        id.SetAttributeValue("schemeID", "0088");
        id.Add(new XAttribute(s_xsi + "nil", "true"));
        Assert.Equal([(ImportEffect.Omitted, "@schemeID"), (ImportEffect.Unassessed, "@nil")],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
        id.Remove();

        var registration = xml.Descendants(s_ram + "SellerTaxRepresentativeTradeParty").Single().Elements(s_ram + "SpecifiedTaxRegistration").Single();
        var empty = new XElement(registration);
        empty.Element(s_ram + "ID")!.Value = string.Empty;
        registration.AddAfterSelf(empty);
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Omitted, "BT-63"), (finding.Effect, finding.Field?.Term));
    }

    [Fact]
    public void A_kept_payee_name_and_id_do_not_hide_its_lost_details()
    {
        var xml = Downgraded(WithParties(cii: true, "380"));
        xml.Descendants(s_ram + "PayeeTradeParty").Single().ReplaceWith(FullParty("PayeeTradeParty"));
        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.Equal(new Payee { Name = "Common name", Identifier = new("hidden-id"), LegalRegistrationIdentifier = new("hidden-legal", "0002") }, report.Invoice.Payee);
        Assert.True(report.IsComplete);

        string[] kept = ["/ID[1]", "/Name[1]", "/SpecifiedLegalOrganization[1]/ID[1]", "/SpecifiedLegalOrganization[1]/ID[1]/@schemeID"];
        Assert.Equal(s_allPartyParts.Except(kept), report.Findings.Select(f => f.SourcePath.Split("/PayeeTradeParty[1]")[1]));
        var global = Assert.Single(report.Findings, f => f.Effect == ImportEffect.Collapsed);
        Assert.Equal(new InvoiceField("Payee.Identifier.Value", "BT-60"), global.Field);
        var scheme = Assert.Single(report.Findings, f => f.SourcePath.EndsWith("/GlobalID[1]/@schemeID", StringComparison.Ordinal));
        Assert.Equal((ImportEffect.Omitted, new InvoiceField("Payee.Identifier.SchemeId", "BT-60")), (scheme.Effect, scheme.Field));
        Assert.All(report.Findings.Where(f => f != global && f != scheme), f => Assert.Equal((ImportEffect.Omitted, new InvoiceField("Payee", "BG-10")), (f.Effect, f.Field)));

        // Both models agree, so only the import shows the loss.
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.True(conversion.HasChanges);
        Assert.Equal(report.Findings, conversion.Import!.Findings);
        Assert.Empty(conversion.Differences);
    }

    [Fact]
    public void Ship_to_and_tax_representative_report_only_what_the_model_drops()
    {
        var xml = Downgraded(WithParties(cii: true, "380"));
        xml.Descendants(s_ram + "ShipToTradeParty").Single().ReplaceWith(FullParty("ShipToTradeParty"));
        xml.Descendants(s_ram + "SellerTaxRepresentativeTradeParty").Single().ReplaceWith(FullParty("SellerTaxRepresentativeTradeParty"));
        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal("hidden-vat", report.Invoice.TaxRepresentative!.VatIdentifier);
        Assert.Equal("hidden-city", report.Invoice.Delivery!.Address!.City);

        var ship = report.Findings.Where(f => f.SourcePath.Contains("/ShipToTradeParty[1]/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(s_allPartyParts.Where(p => p is not ("/ID[1]" or "/Name[1]") && !p.StartsWith("/Postal", StringComparison.Ordinal)),
            ship.Select(f => f.SourcePath.Split("/ShipToTradeParty[1]")[1]));
        Assert.Equal("Delivery.LocationIdentifier.Value", Assert.Single(ship, f => f.Effect == ImportEffect.Collapsed).Field!.Path);
        Assert.Equal("Delivery.LocationIdentifier.SchemeId", ship[1].Field!.Path);
        Assert.All(ship.Skip(2), f => Assert.Equal((ImportEffect.Omitted, new InvoiceField("Delivery", "BG-13")), (f.Effect, f.Field)));

        var tax = report.Findings.Where(f => f.SourcePath.Contains("/SellerTaxRepresentativeTradeParty[1]/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(s_allPartyParts.Where(p => p != "/Name[1]" && !p.StartsWith("/Postal", StringComparison.Ordinal) && !p.StartsWith("/SpecifiedTaxRegistration[1]", StringComparison.Ordinal)),
            tax.Select(f => f.SourcePath.Split("/SellerTaxRepresentativeTradeParty[1]")[1]));
        Assert.All(tax, f => Assert.Equal((ImportEffect.Omitted, new InvoiceField("TaxRepresentative", "BG-11")), (f.Effect, f.Field)));
        Assert.Equal(report.Findings.Count, ship.Length + tax.Length);

        // EXTENDED keeps everything but the description.
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value = InvoiceProfiles.Extended.SpecificationIdentifier;
        xml.Descendants(s_ram + "SellerTaxRepresentativeTradeParty").Remove();
        xml.Descendants(s_ram + "PayeeTradeParty").Single().ReplaceWith(FullParty("PayeeTradeParty"));
        Assert.Equal(["ShipToTradeParty[1]/Description[1]", "PayeeTradeParty[1]/Description[1]"],
            ReadBoth(Bytes(xml)).Findings.Select(f => string.Join('/', f.SourcePath.Split('/')[^2..])));
    }

    [Fact]
    public void Issuer_reference_and_payer_are_separate_from_the_payment_details()
    {
        var xml = WithParties(cii: true, "380");
        var settlement = xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single();
        settlement.Element(s_ram + "InvoiceCurrencyCode")!.AddAfterSelf(new XElement(s_ram + "InvoiceIssuerReference", "hidden"));
        settlement.Element(s_ram + "PayeeTradeParty")!.AddAfterSelf(new XElement(s_ram + "PayerTradeParty", new XElement(s_ram + "Name", "Common name")));
        settlement.Element(s_ram + "SpecifiedTradeSettlementPaymentMeans")!.Add(
            new XElement(s_ram + "PayerPartyDebtorFinancialAccount", new XElement(s_ram + "IBANID", "DE02120300000000202051")));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("REMITTANCE", report.Invoice.PaymentInstructions!.RemittanceInformation);
        Assert.Equal("DE02120300000000202051", report.Invoice.PaymentInstructions.DirectDebit!.DebitedAccountIdentifier);
        Assert.Equal(("hidden", "Common name"), (report.Invoice.InvoiceIssuerReference, report.Invoice.Payer!.Name));
        Assert.DoesNotContain(report.Findings, f => !f.SourcePath.Contains("PaymentMeans", StringComparison.Ordinal));

        report = ReadBoth(Bytes(Downgraded(xml)));
        Assert.Null(report.Invoice.InvoiceIssuerReference);
        Assert.Null(report.Invoice.Payer);
        Assert.Equal(
            [(ImportEffect.Omitted, null, "InvoiceIssuerReference[1]"), (ImportEffect.Omitted, null, "Name[1]")],
            report.Findings.Where(f => !f.SourcePath.Contains("PaymentMeans", StringComparison.Ordinal)).Select(f => (f.Effect, f.Field, f.SourcePath.Split('/')[^1])));
        Assert.Contains("/PayerTradeParty[1]/", report.Findings[1].SourcePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Repeated_parties_and_unknown_siblings_stay_visible()
    {
        var xml = WithParties(cii: true, "380");
        var payee = xml.Descendants(s_ram + "PayeeTradeParty").Single();
        payee.AddBeforeSelf(new XElement(s_ram + "PayeeTradeParty", new XElement(s_ram + "Name", "Common name")));
        payee.AddAfterSelf(
            new XElement(s_ram + "InvoicerTradeParty", new XElement(s_ram + "ID", "A"), new XElement(s_ram + "Description", " "), new XElement(s_ram + "Unknown", "hidden")),
            new XElement(s_ram + "InvoicerTradeParty", new XElement(s_ram + "ID", "A"),
                new XElement(s_ram + "PostalTradeAddress", new XElement(s_ram + "CityName", "hidden"), new XElement(s_ram + "Unknown", "hidden"))));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(new Identifier("PAYEE", "0088"), report.Invoice.Payee!.Identifier);
        const string settlement = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/ApplicableHeaderTradeSettlement[1]";
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "Payee", settlement + "/PayeeTradeParty[1]"),
                (ImportEffect.Omitted, null, settlement + "/InvoicerTradeParty[1]/ID[1]"),
                (ImportEffect.Unassessed, null, settlement + "/InvoicerTradeParty[1]/Unknown[1]"),
                (ImportEffect.Omitted, null, settlement + "/InvoicerTradeParty[2]/ID[1]"),
                (ImportEffect.Omitted, null, settlement + "/InvoicerTradeParty[2]/PostalTradeAddress[1]/CityName[1]"),
                (ImportEffect.Unassessed, null, settlement + "/InvoicerTradeParty[2]/PostalTradeAddress[1]/Unknown[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, f.SourcePath)));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_contact_email_scheme_is_omitted_without_reporting_the_email()
    {
        var xml = WithParties(cii: true, "380");
        var emails = xml.Descendants(s_ram + "EmailURIUniversalCommunication").Elements(s_ram + "URIID").ToArray();
        Assert.Equal(2, emails.Length);
        foreach (var email in emails)
        {
            email.SetAttributeValue("schemeID", "EM");
        }

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
            [(ImportEffect.Omitted, new InvoiceField("Seller.Contact.Email", "BT-43")), (ImportEffect.Omitted, new InvoiceField("Buyer.Contact.Email", "BT-58"))],
            report.Findings.Select(f => (f.Effect, f.Field!)));
        Assert.All(report.Findings, f => Assert.EndsWith("/URIID[1]/@schemeID", f.SourcePath, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Ubl_parties_report_repeated_values_other_tax_schemes_and_unread_children(string type)
    {
        var xml = WithParties(cii: false, type);
        var payee = xml.Element(s_cac + "PayeeParty")!;
        payee.AddFirst(new XElement(s_cbc + "EndpointID", new XAttribute("schemeID", "0204"), "hidden"));
        payee.Element(s_cac + "PartyIdentification")!.AddAfterSelf(
            new XElement(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", "later")),
            new XElement(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "SEPA"), "DE98ZZZ09999999999")));
        var tax = xml.Element(s_cac + "TaxRepresentativeParty")!.Element(s_cac + "PartyTaxScheme")!;
        tax.AddAfterSelf(new XElement(tax.Name, new XElement(s_cbc + "CompanyID", "later"), new XElement(s_cac + "TaxScheme", new XElement(s_cbc + "ID", "FC"))));
        tax.Element(s_cac + "TaxScheme")!.Element(s_cbc + "ID")!.Value = "GST";

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(new Identifier("PAYEE", "0088"), report.Invoice.Payee!.Identifier);
        Assert.Equal("DE987654321", report.Invoice.TaxRepresentative!.VatIdentifier);
        Assert.Equal(
            [
                (ImportEffect.Unassessed, "Payee", "PayeeParty[1]/EndpointID[1]"),
                (ImportEffect.Collapsed, "Payee.Identifier.Value", "PayeeParty[1]/PartyIdentification[2]/ID[1]"),
                (ImportEffect.Changed, "TaxRepresentative.VatIdentifier", "TaxRepresentativeParty[1]/PartyTaxScheme[1]/TaxScheme[1]/ID[1]"),
                (ImportEffect.Collapsed, "TaxRepresentative.VatIdentifier", "TaxRepresentativeParty[1]/PartyTaxScheme[2]/CompanyID[1]"),
                (ImportEffect.Omitted, "TaxRepresentative.VatIdentifier", "TaxRepresentativeParty[1]/PartyTaxScheme[2]/TaxScheme[1]/ID[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, string.Join('/', f.SourcePath.Split('/').Skip(2)))));
    }

    [Fact]
    public void A_blank_id_does_not_stand_for_the_global_id_it_displaces()
    {
        var xml = Downgraded(WithParties(cii: true, "380"));
        var payee = xml.Descendants(s_ram + "PayeeTradeParty").Single();
        payee.Elements(s_ram + "GlobalID").Single().AddBeforeSelf(new XElement(s_ram + "ID", " "));
        var ship = xml.Descendants(s_ram + "ShipToTradeParty").Single().Elements(s_ram + "GlobalID").Single();
        ship.AddAfterSelf(new XElement(s_ram + "GlobalID", new XAttribute("schemeID", ""), ""));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(string.Empty, report.Invoice.Payee!.Identifier!.Value);
        Assert.Equal(
            [(ImportEffect.Omitted, "Payee.Identifier.Value"), (ImportEffect.Omitted, "Payee.Identifier.SchemeId")],
            report.Findings.Select(f => (f.Effect, f.Field!.Path)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_ubl_tax_representative_without_a_tax_scheme_is_changed(bool empty)
    {
        var xml = WithParties(cii: false, "380");
        var scheme = xml.Element(s_cac + "TaxRepresentativeParty")!.Element(s_cac + "PartyTaxScheme")!.Element(s_cac + "TaxScheme")!;
        if (empty)
        {
            scheme.RemoveNodes();
        }
        else
        {
            scheme.Remove();
        }

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("DE987654321", report.Invoice.TaxRepresentative!.VatIdentifier);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((ImportEffect.Changed, new InvoiceField("TaxRepresentative.VatIdentifier", "BT-63")), (finding.Effect, finding.Field));
        Assert.EndsWith(empty ? "/PartyTaxScheme[1]/TaxScheme[1]" : "/PartyTaxScheme[1]", finding.SourcePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Ubl_payee_ids_that_another_one_displaces_report_value_and_scheme()
    {
        var xml = WithParties(cii: false, "380");
        var payee = xml.Element(s_cac + "PayeeParty")!;
        payee.Element(s_cac + "PartyIdentification")!.AddAfterSelf(
            new XElement(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "0204"), "later")));
        var company = payee.Element(s_cac + "PartyLegalEntity")!.Element(s_cbc + "CompanyID")!;
        company.Attribute("schemeID")!.Remove();
        company.AddAfterSelf(new XElement(s_cbc + "CompanyID", new XAttribute("schemeID", "0002"), "later"));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, new InvoiceField("Payee.Identifier.Value", "BT-60")),
                (ImportEffect.Collapsed, new InvoiceField("Payee.Identifier.SchemeId", "BT-60")),
                (ImportEffect.Collapsed, new InvoiceField("Payee.LegalRegistrationIdentifier.Value", "BT-61")),
                (ImportEffect.Omitted, new InvoiceField("Payee.LegalRegistrationIdentifier.SchemeId", "BT-61")),
            ],
            report.Findings.Select(f => (f.Effect, f.Field!)));
    }

    // The same invoice in a profile that has no place for the EXTENDED details.
    private static XElement Downgraded(XElement cii)
    {
        cii.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value = InvoiceProfiles.En16931.SpecificationIdentifier;
        return cii;
    }

    private static XElement FullParty(string name) => new(s_ram + name,
        new XElement(s_ram + "ID", "hidden-id"),
        new XElement(s_ram + "GlobalID", new XAttribute("schemeID", "0088"), "hidden-global"),
        new XElement(s_ram + "Name", "Common name"),
        new XElement(s_ram + "RoleCode", "PE"),
        new XElement(s_ram + "Description", "hidden-text"),
        new XElement(s_ram + "SpecifiedLegalOrganization",
            new XElement(s_ram + "ID", new XAttribute("schemeID", "0002"), "hidden-legal"),
            new XElement(s_ram + "TradingBusinessName", "hidden-trading")),
        new XElement(s_ram + "DefinedTradeContact",
            new XElement(s_ram + "PersonName", "hidden-person"),
            new XElement(s_ram + "EmailURIUniversalCommunication", new XElement(s_ram + "URIID", "hidden@example.com"))),
        new XElement(s_ram + "PostalTradeAddress",
            new XElement(s_ram + "PostcodeCode", "hidden-postcode"),
            new XElement(s_ram + "LineOne", "hidden-1"),
            new XElement(s_ram + "LineTwo", "hidden-2"),
            new XElement(s_ram + "LineThree", "hidden-3"),
            new XElement(s_ram + "CityName", "hidden-city"),
            new XElement(s_ram + "CountryID", "FR"),
            new XElement(s_ram + "CountrySubDivisionName", "hidden-region")),
        new XElement(s_ram + "URIUniversalCommunication", new XElement(s_ram + "URIID", new XAttribute("schemeID", "0225"), "hidden-endpoint")),
        new XElement(s_ram + "SpecifiedTaxRegistration", new XElement(s_ram + "ID", new XAttribute("schemeID", "VA"), "hidden-vat")),
        new XElement(s_ram + "SpecifiedTaxRegistration", new XElement(s_ram + "ID", new XAttribute("schemeID", "FC"), "hidden-fc")));

    private static XElement WithParties(bool cii, string type)
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var address = new PostalAddress { Line1 = "Musterweg 1", Line2 = "Hof", Line3 = "Tor 2", City = "Beispielstadt", PostCode = "12345", CountrySubdivision = "BY", CountryCode = "DE" };
        var contact = new Contact { Name = "Erika Beispiel", Telephone = "+49 30 000", Email = "kontakt@example.com" };
        model = model with
        {
            SpecificationIdentifier = cii ? InvoiceProfiles.Extended.SpecificationIdentifier : InvoiceProfiles.En16931.SpecificationIdentifier,
            TypeCode = type,
            Seller = model.Seller with { Contact = contact },
            Buyer = model.Buyer with { Contact = contact },
            Payee = new Payee { Name = "Common name", Identifier = new("PAYEE", "0088"), LegalRegistrationIdentifier = new("PAYEE-LEGAL", "0002") },
            TaxRepresentative = new TaxRepresentative { Name = "Common name", VatIdentifier = "DE987654321", Address = address },
            Delivery = new Delivery { Name = "Common name", LocationIdentifier = new("SITE", "0088"), ActualDeliveryDate = model.IssueDate, Address = address },
            PaymentInstructions = new PaymentInstructions
            {
                TypeCode = "30",
                RemittanceInformation = "REMITTANCE",
            },
        };
        return Parse(cii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
    }
}
