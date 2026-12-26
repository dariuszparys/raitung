using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly InvoiceField s_sellerTax = new("Seller.TaxRegistrationSchemeId", "BT-32");
    private static readonly InvoiceField s_card = new("PaymentInstructions.Card.NetworkId", "BG-18");

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void A_seller_tax_scheme_and_card_network_survive_an_unrelated_edit(string type)
    {
        var control = WithQualifiers(type);
        var expected = ReadBoth(Bytes(control));
        Assert.Empty(expected.Findings);
        Assert.Equal("30/123/45678", expected.Invoice.Seller.TaxRegistrationIdentifier);
        Assert.Null(expected.Invoice.Seller.TaxRegistrationSchemeId);
        Assert.Null(expected.Invoice.PaymentInstructions!.Card!.NetworkId);
        Assert.False(InvoiceReader.Open(Bytes(control)).AssessConversion().HasChanges);

        var xml = WithQualifiers(type);
        TaxScheme(SellerRegistrations(xml).Last()).Value = "HIDDEN-1";
        xml.Descendants(s_cbc + "NetworkID").Single().Value = "HIDDEN-2";
        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
        var invoice = report.Invoice;
        Assert.Equal(("HIDDEN-1", "HIDDEN-2"), (invoice.Seller.TaxRegistrationSchemeId, invoice.PaymentInstructions!.Card!.NetworkId));
        Assert.Equal([s_sellerTax, s_card], InvoiceComparer.Compare(expected.Invoice, invoice).Select(d => d.After!));
        Assert.Empty(UblWriter.Preview(invoice).Findings);
        var conversion = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        Assert.Equal(ConversionStatus.ChangesDetected, conversion.Status);
        Assert.Empty(conversion.Import!.Findings);
        Assert.Equal([s_sellerTax, s_card], conversion.Differences.Select(d => d.Before!));

        // Only the two codes and the edited value differ from what the writer gives without them.
        var edited = Parse(UblWriter.ToBytes(invoice with { BuyerReference = "Edited" }));
        Assert.Equal(invoice with { BuyerReference = "Edited" }, ReadBoth(Bytes(edited)).Invoice);
        Assert.Equal(["VAT", "HIDDEN-1"], SellerRegistrations(edited).Select(r => TaxScheme(r).Value));
        TaxScheme(SellerRegistrations(edited).Last()).Value = "FC";
        edited.Descendants(s_cbc + "NetworkID").Single().Value = "NA";
        Assert.Equal(XmlCanonical.Lines(UblWriter.ToBytes(expected.Invoice with { BuyerReference = "Edited" })), XmlCanonical.Lines(Bytes(edited)));

        // CII has no place for them. The numbers arrive, and the preview says what doesn't.
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.Extended, InvoiceProfiles.XRechnung })
        {
            var target = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            var preview = CiiWriter.Preview(target);
            Assert.Equal([(ExportEffect.Omitted, s_sellerTax), (ExportEffect.Omitted, s_card)], preview.Findings.Where(f => f.Effect == ExportEffect.Omitted).Select(f => (f.Effect, f.Field)));
            Assert.DoesNotContain("HIDDEN", preview.ToString(), StringComparison.Ordinal);
            Assert.Equal([s_sellerTax, s_card], InvoiceComparer.Compare(target, CiiReader.Read(CiiWriter.ToBytes(target))).Where(d => d.After is null).Select(d => d.Before!));
        }
    }

    [Fact]
    public void Codes_that_the_writer_supplies_or_cannot_place_are_previewed()
    {
        var invoice = ReadBoth(Bytes(WithQualifiers("380"))).Invoice;
        Invoice With(string? scheme, string? network, string? number = "30/123/45678") => invoice with
        {
            Seller = invoice.Seller with { TaxRegistrationIdentifier = number, TaxRegistrationSchemeId = scheme },
            PaymentInstructions = invoice.PaymentInstructions! with { Card = invoice.PaymentInstructions.Card! with { NetworkId = network } },
        };

        var bytes = UblWriter.ToBytes(invoice);
        foreach (var (scheme, network) in new[] { ("FC", "NA"), (" ", ""), (" fc ", "na") })
        {
            var usual = With(scheme, network);
            Assert.Equal([(ExportEffect.Omitted, s_sellerTax), (ExportEffect.Omitted, s_card)], UblWriter.Preview(usual).Findings.Select(f => (f.Effect, f.Field)));
            Assert.Equal(invoice, UblReader.Read(UblWriter.ToBytes(usual)));
        }

        Assert.Equal(bytes, UblWriter.ToBytes(With("FC", "NA")));
        Assert.Equal((ExportEffect.Normalized, s_sellerTax), Assert.Single(UblWriter.Preview(With(" LOC", null)).Findings.Select(f => (f.Effect, f.Field))));
        Assert.Equal((ExportEffect.Omitted, s_sellerTax), Assert.Single(UblWriter.Preview(With("LOC", null, number: null)).Findings.Select(f => (f.Effect, f.Field))));

        Assert.Contains("no tax registration", Assert.Single(CiiWriter.Preview(With("LOC", null, number: null)).Findings, f => f.Field == s_sellerTax).Reason, StringComparison.Ordinal);
        Assert.Equal(ExportEffect.Omitted, Assert.Single(UblWriter.Preview(With("VAT", null, number: null)).Findings).Effect);
        Assert.DoesNotContain("BT-32", InvoiceComparer.Compare(With(null, null, number: null), UblReader.Read(UblWriter.ToBytes(With("VAT", null, number: null)))).ToString(), StringComparison.Ordinal);

        // The scheme VAT would turn a local number into the VAT identifier.
        Assert.Equal((ExportEffect.InvalidInput, s_sellerTax), Assert.Single(UblWriter.Preview(With("vat", null)).Findings.Select(f => (f.Effect, f.Field))));
        Assert.Contains("seller", Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(With("vat", null))).Message, StringComparison.Ordinal);
        var buyer = invoice with { Buyer = invoice.Buyer with { TaxRegistrationIdentifier = "123", TaxRegistrationSchemeId = "VAT" } };
        Assert.Contains("buyer", Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(buyer)).Message, StringComparison.Ordinal);

        Assert.Equal((ExportEffect.Normalized, s_card), Assert.Single(UblWriter.Preview(With(null, " A\rB")).Findings.Select(f => (f.Effect, f.Field))));
        Assert.Contains("implicit", Assert.Single(CiiWriter.Preview(With("FC", null)).Findings, f => f.Field == s_sellerTax).Reason, StringComparison.Ordinal);
        Assert.Contains("implicit", Assert.Single(CiiWriter.Preview(With(null, "na")).Findings, f => f.Field == s_card).Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FC", null)]
    [InlineData("GST", ImportEffect.Omitted)]
    public void Of_several_schemes_in_one_registration_the_last_is_kept(string first, ImportEffect? effect)
    {
        var xml = WithQualifiers("380");
        var scheme = TaxScheme(SellerRegistrations(xml).Last()).Parent!;
        scheme.AddBeforeSelf(new XElement(scheme));
        TaxScheme(SellerRegistrations(xml).Last()).Value = first;
        scheme.Element(s_cbc + "ID")!.Value = "LOC";
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("LOC", report.Invoice.Seller.TaxRegistrationSchemeId);
        Assert.Equal(effect is { } e ? [e] : [], report.Findings.Select(f => f.Effect));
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
        Assert.Equal(("30/123/45678", null), (report.Invoice.Seller.TaxRegistrationIdentifier, report.Invoice.Seller.TaxRegistrationSchemeId));
        Assert.Null(report.Invoice.PaymentInstructions!.Card!.NetworkId);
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
        Assert.Equal(("30/123/45678", null), (report.Invoice.Seller.TaxRegistrationIdentifier, report.Invoice.Seller.TaxRegistrationSchemeId));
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
    public void A_displaced_period_and_a_blank_id_report_what_is_lost()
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
        Assert.Equal("LOC", report.Invoice.Buyer.TaxRegistrationSchemeId);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "InvoicingPeriod", "InvoicePeriod[2]"),
                (ImportEffect.Changed, "VatPointDateCode", "DescriptionCode[1]"),
                (ImportEffect.Omitted, "Seller.VatIdentifier", "CompanyID[1]"),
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
