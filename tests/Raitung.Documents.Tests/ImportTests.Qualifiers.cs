using System.Xml.Linq;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly InvoiceField s_sellerTax = new("Seller.TaxRegistrationIdentifier", "BT-32");
    private static readonly InvoiceField s_card = new("PaymentInstructions.Card", "BG-18");

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void A_lost_seller_tax_scheme_and_card_network_are_omitted_while_their_values_are_kept(string type)
    {
        var control = WithQualifiers(type);
        var expected = ReadBoth(Bytes(control));
        Assert.Empty(expected.Findings);
        Assert.Equal("30/123/45678", expected.Invoice.Seller.TaxRegistrationIdentifier);
        Assert.False(InvoiceReader.Open(Bytes(control)).AssessConversion().HasChanges);

        var xml = WithQualifiers(type);
        TaxScheme(SellerRegistrations(xml).Last()).Value = "HIDDEN";
        xml.Descendants(s_cbc + "NetworkID").Single().Value = "HIDDEN";
        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(expected.Invoice, report.Invoice);
        Assert.Equal([(ImportEffect.Omitted, s_sellerTax), (ImportEffect.Omitted, s_card)], report.Findings.Select(f => (f.Effect, f.Field!)));
        Assert.EndsWith("/AccountingSupplierParty[1]/Party[1]/PartyTaxScheme[2]/TaxScheme[1]/ID[1]", report.Findings[0].SourcePath, StringComparison.Ordinal);
        Assert.EndsWith("/PaymentMeans[1]/CardAccount[1]/NetworkID[1]", report.Findings[1].SourcePath, StringComparison.Ordinal);
        Assert.DoesNotContain("HIDDEN", report.Findings.ToString(), StringComparison.Ordinal);

        var conversion = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        Assert.True(conversion.HasChanges);
        Assert.Empty(conversion.Differences);

        // The rewrite supplies both placeholders, so it cannot tell which code the seller used.
        var rewrite = Parse(UblWriter.ToBytes(report.Invoice));
        Assert.Equal("FC", TaxScheme(SellerRegistrations(rewrite).Last()).Value);
        Assert.Equal("NA", rewrite.Descendants(s_cbc + "NetworkID").Single().Value);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Missing_qualifiers_and_differently_padded_ones_are_not_a_loss(string type)
    {
        var xml = WithQualifiers(type);
        var registrations = SellerRegistrations(xml).ToArray();
        TaxScheme(registrations[0]).Value = " VAT ";
        registrations[1].Element(s_cac + "TaxScheme")!.Remove();
        xml.Descendants(s_cbc + "NetworkID").Single().Remove();
        xml.Descendants(s_cbc + "HolderName").Single().Remove();
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("30/123/45678", report.Invoice.Seller.TaxRegistrationIdentifier);
        Assert.Null(report.Invoice.PaymentInstructions!.Card!.HolderName);
        Assert.Empty(report.Findings);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Repeated_registrations_and_cards_report_the_value_and_the_qualifier_of_the_right_one(string type)
    {
        var xml = WithQualifiers(type);
        var registrations = SellerRegistrations(xml).ToArray();
        registrations[1].AddAfterSelf(Registration("OTHER", "LOC"), Registration("DE000000000", "VAT"), Registration(" ", "FC"));
        var means = xml.Element(s_cac + "PaymentMeans")!;
        var second = new XElement(means);
        second.Descendants(s_cbc + "NetworkID").Single().Value = "VISA";
        second.Elements(s_cbc + "PaymentDueDate").Remove();
        means.AddAfterSelf(second);
        var single = means.Element(s_cac + "CardAccount")!;
        single.AddBeforeSelf(new XElement(single));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("30/123/45678", report.Invoice.Seller.TaxRegistrationIdentifier);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "BT-32", "PartyTaxScheme[3]/CompanyID[1]"),
                (ImportEffect.Omitted, "BT-32", "TaxScheme[1]/ID[1]"),
                (ImportEffect.Collapsed, "BT-31", "PartyTaxScheme[4]/CompanyID[1]"),
                (ImportEffect.Collapsed, "BG-18", "PaymentMeans[1]/CardAccount[1]"),
                (ImportEffect.Collapsed, "BT-81", "PaymentMeans[2]/PaymentMeansCode[1]"),
                (ImportEffect.Collapsed, "BG-18", "PaymentMeans[2]/CardAccount[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Term, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));

        static XElement Registration(string id, string scheme) => new(s_cac + "PartyTaxScheme",
            new XElement(s_cbc + "CompanyID", id), new XElement(s_cac + "TaxScheme", new XElement(s_cbc + "ID", scheme)));
    }

    [Theory]
    [InlineData("380", "3", "5")]
    [InlineData("380", "35", "29")]
    [InlineData("381", "432", "72")]
    [InlineData("381", " 3 ", "5")]
    [InlineData("380", "99", "99")]
    public void The_vat_point_code_is_mapped_without_a_finding(string type, string code, string model)
    {
        var xml = WithQualifiers(type);
        var date = xml.Element(s_cbc + "DocumentCurrencyCode")!;
        date.AddAfterSelf(new XElement(s_cac + "InvoicePeriod", new XElement(s_cbc + "DescriptionCode", code)));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(model, report.Invoice.VatPointDateCode);
        Assert.Empty(report.Findings);

        date.AddAfterSelf(new XElement(s_cac + "InvoicePeriod", new XElement(s_cbc + "DescriptionCode", " ")));
        xml.Elements(s_cac + "InvoicePeriod").Last().Add(new XElement(s_cbc + "DescriptionCode", "35"));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Collapsed, new InvoiceField("VatPointDateCode", "BT-8")), (finding.Effect, finding.Field));
        Assert.EndsWith("/InvoicePeriod[2]/DescriptionCode[2]", finding.SourcePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("29")]
    [InlineData("72")]
    public void A_model_code_in_place_of_a_ubl_vat_point_code_is_changed(string code)
    {
        var xml = WithQualifiers("380");
        xml.Element(s_cbc + "DocumentCurrencyCode")!.AddAfterSelf(new XElement(s_cac + "InvoicePeriod", new XElement(s_cbc + "DescriptionCode", code)));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Changed, new InvoiceField("VatPointDateCode", "BT-8")), (finding.Effect, finding.Field));
    }

    [Fact]
    public void The_last_id_of_one_registration_is_kept_and_the_case_of_the_scheme_does_not_matter()
    {
        var xml = WithQualifiers("380");
        var registrations = SellerRegistrations(xml).ToArray();
        registrations[1].AddFirst(new XElement(s_cbc + "CompanyID", "FIRST"));
        TaxScheme(registrations[1]).Value = "fc";
        registrations[1].AddAfterSelf(new XElement(registrations[0].Name,
            new XElement(s_cbc + "CompanyID", "LATER"), new XElement(s_cac + "TaxScheme", new XElement(s_cbc + "ID", "vat"))));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("30/123/45678", report.Invoice.Seller.TaxRegistrationIdentifier);
        Assert.Equal(
            [(ImportEffect.Collapsed, "BT-32", "PartyTaxScheme[2]/CompanyID[1]"), (ImportEffect.Collapsed, "BT-31", "PartyTaxScheme[3]/CompanyID[1]")],
            report.Findings.Select(f => (f.Effect, f.Field?.Term, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void The_rules_accept_the_original_and_the_rewrite_with_either_qualifier(string type)
    {
        Assert.SkipWhen(TestInputs.Cen is null, "Run just fetch-test-inputs for the CEN rules.");
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        var xml = WithQualifiers(type);
        TaxScheme(SellerRegistrations(xml).Last()).Value = "LOC";
        xml.Descendants(s_cbc + "NetworkID").Single().Value = "VISA";
        foreach (var bytes in new[] { Bytes(WithQualifiers(type)), Bytes(xml), UblWriter.ToBytes(UblReader.Read(Bytes(xml))) })
        {
            var verdict = validator.Validate(bytes);
            Assert.True(verdict.IsValid, verdict.ToString());
        }
    }

    [Fact]
    public void A_displaced_period_a_blank_id_and_a_buyer_scheme_report_what_is_lost()
    {
        var xml = WithQualifiers("380");
        XElement Period(params object[] content) => new(s_cac + "InvoicePeriod", content);
        xml.Element(s_cbc + "DocumentCurrencyCode")!.AddAfterSelf(
            Period(new XElement(s_cbc + "StartDate", "2026-01-01"), new XElement(s_cbc + "EndDate", "2026-01-31")),
            Period(new XElement(s_cbc + "StartDate", "2026-02-01"), new XElement(s_cbc + "DescriptionCode", "5"), new XElement(s_cbc + "DurationMeasure", new XAttribute("unitCode", "DAY"), "28")));
        SellerRegistrations(xml).First().Element(s_cbc + "CompanyID")!.AddAfterSelf(new XElement(s_cbc + "CompanyID"));
        var buyer = new XElement(SellerRegistrations(xml).Last());
        TaxScheme(buyer).Value = "LOC";
        xml.Element(s_cac + "AccountingCustomerParty")!.Element(s_cac + "Party")!.Element(s_cac + "PostalAddress")!.AddAfterSelf(buyer);

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("5", report.Invoice.VatPointDateCode);
        Assert.Null(report.Invoice.Seller.VatIdentifier);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "InvoicingPeriod", "InvoicePeriod[2]"),
                (ImportEffect.Changed, "VatPointDateCode", "DescriptionCode[1]"),
                (ImportEffect.Omitted, "Seller.VatIdentifier", "CompanyID[1]"),
                (ImportEffect.Omitted, "Buyer.TaxRegistrationIdentifier", "ID[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, f.SourcePath.Split('/')[^1])));

        // Another registration fills the slot, so the first ID is displaced and not lost without a trace.
        var other = new XElement(SellerRegistrations(xml).First());
        other.Elements(s_cbc + "CompanyID").Last().Remove();
        other.Element(s_cbc + "CompanyID")!.Value = "DE987654321";
        SellerRegistrations(xml).First().AddAfterSelf(other);
        var second = ReadBoth(Bytes(xml));
        Assert.Equal("DE987654321", second.Invoice.Seller.VatIdentifier);
        Assert.Contains(second.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Path == "Seller.VatIdentifier" && f.SourcePath.EndsWith("/CompanyID[1]", StringComparison.Ordinal));
    }

    private static XElement TaxScheme(XElement registration) => registration.Element(s_cac + "TaxScheme")!.Element(s_cbc + "ID")!;

    private static IEnumerable<XElement> SellerRegistrations(XElement xml) =>
        xml.Element(s_cac + "AccountingSupplierParty")!.Element(s_cac + "Party")!.Elements(s_cac + "PartyTaxScheme");

    private static XElement WithQualifiers(string type)
    {
        var model = XRechnungInvoices.Simple();
        return Parse(UblWriter.ToBytes(model with
        {
            TypeCode = type,
            Seller = model.Seller with { VatIdentifier = "DE123456789", TaxRegistrationIdentifier = "30/123/45678" },
            PaymentInstructions = new PaymentInstructions
            {
                TypeCode = "48",
                Card = new PaymentCard { PrimaryAccountNumber = "1234", HolderName = "Erika Beispiel" },
            },
        }));
    }
}
