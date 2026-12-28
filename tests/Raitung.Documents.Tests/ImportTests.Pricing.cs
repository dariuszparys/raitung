using System.Globalization;
using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly XNamespace s_udt = CiiNamespaces.Udt;
    private static readonly string[] s_pricingGroups =
        ["GrossPriceProductTradePrice", "NetPriceProductTradePrice", "EffectiveNetProductTradePrice", "SpecifiedTradeAllowanceCharge", "SpecifiedLogisticsServiceCharge"];

    [Fact]
    public void Extended_prices_adjustments_and_logistics_charges_are_kept_without_findings()
    {
        var bytes = Bytes(WithPricing());
        var report = ReadBoth(bytes);
        Assert.Empty(report.Findings);
        var price = report.Invoice.Lines[0].Price;
        Assert.Equal(2, price.Adjustments.Count);
        Assert.Equal(2, price.GrossPriceVariations.Count);
        Assert.Single(price.NetPriceVariations);
        Assert.Equal(0m, price.NetPriceVat!.TaxAmount);
        Assert.Null(price.NetPriceVariations[0].Vat);
        Assert.Equal(2, report.Invoice.LogisticsServiceCharges[0].Taxes.Count);
        Assert.True(CiiSchemaValidator.Validate(bytes, FacturXRelease.V110).IsValid);

        // The standard list of a VAT marker or a non-VAT tax says nothing that the model lacks.
        var xml = WithPricing();
        var types = xml.Descendants(s_ram + "TypeCode").Where(e => e.Value == "VAT" && e.Ancestors().Any(a => s_pricingGroups.Contains(a.Name.LocalName)))
            .Concat(xml.Descendants(s_ram + "ReasonCode").Where(e => e.Attribute("listID")?.Value == "5153")).ToArray();
        Assert.True(types.Select(e => e.Parent!.Name).Distinct().Count() > 3);
        foreach (var type in types)
        {
            type.SetAttributeValue("listID", "5153");
            type.SetAttributeValue("listAgencyID", "6");
        }

        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
    }

    // Each value under a price or charge must reach the model or have a finding, otherwise the report hides a loss.
    [Fact]
    public void A_changed_pricing_value_changes_the_model_or_has_a_finding()
    {
        var expected = ReadBoth(Bytes(WithPricing())).Invoice;
        var count = Scalars(WithPricing()).Length;
        var changed = 0;
        for (var i = 0; i < count; i++)
        {
            var xml = WithPricing();
            var leaf = Scalars(xml)[i];
            leaf.Value = decimal.TryParse(leaf.Value, CultureInfo.InvariantCulture, out var number)
                ? (number + 1).ToString(CultureInfo.InvariantCulture)
                : leaf.Value is "true" ? "false" : leaf.Value is "false" ? "true" : leaf.Value + "X";
            InvoiceImportReport report;
            try
            {
                report = InvoiceReader.Open(Bytes(xml)).ReadWithReport();
            }
            catch (InvoiceReadException)
            {
                // A changed VAT marker, indicator or shared price base is refused.
                continue;
            }

            changed++;
            Assert.True(report.Invoice != expected || report.Findings.Count > 0, leaf.Name.LocalName);
        }

        Assert.True(changed > count / 2, FormattableString.Invariant($"{changed} of {count}"));
    }

    [Fact]
    public void Details_that_the_model_lacks_and_unknown_children_keep_their_own_finding()
    {
        var xml = WithPricing();
        var charge = xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Elements(s_ram + "SpecifiedTradeAllowanceCharge").First();
        charge.Element(s_ram + "CategoryTradeTax")!.AddFirst(new XElement(s_ram + "CalculatedAmount", "1.90"));
        var logistics = xml.Descendants(s_ram + "SpecifiedLogisticsServiceCharge").Single();
        logistics.Elements(s_ram + "AppliedTradeTax").Last().Add(new XElement(s_ram + "Unknown", "hidden"));
        var gross = xml.Descendants(s_ram + "GrossPriceProductTradePrice").First();
        gross.Elements(s_ram + "AppliedTradeAllowanceCharge").Last().Add(new XElement(s_ram + "Unknown", "hidden"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
            [
                (ImportEffect.Unassessed, "Lines[0].Price.Adjustments[1]", "Unknown[1]"),
                (ImportEffect.Omitted, "Allowances[0]", "CalculatedAmount[1]"),
                (ImportEffect.Unassessed, "LogisticsServiceCharges[0].Taxes[1]", "Unknown[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, f.SourcePath.Split('/')[^1])));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GrossPriceProductTradePrice")]
    [InlineData("NetPriceProductTradePrice")]
    [InlineData("SpecifiedLogisticsServiceCharge")]
    public void A_wrong_vat_marker_is_still_refused_by_the_reader(string group)
    {
        var xml = WithPricing();
        xml.Descendants(s_ram + group).First().Descendants(s_ram + "TypeCode").Last(e => e.Value == "VAT").Value = "GST";
        var document = InvoiceReader.Open(Bytes(xml));
        var plain = Assert.Throws<InvoiceReadException>(document.ReadInvoice);
        Assert.Equal(plain.Message, Assert.Throws<InvoiceReadException>(document.ReadWithReport).Message);
    }

    [Fact]
    public void Outside_extended_only_the_last_discount_and_the_applied_price_are_kept()
    {
        var model = TestInvoices.Simple();
        var line = model.Lines[0];
        var xml = Parse(CiiWriter.ToBytes(model with { Lines = [line with { Price = line.Price with { GrossPrice = line.Price.NetPrice + 1m, PriceDiscount = 1m } }] }));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        xml.Descendants(s_ram + "AppliedTradeAllowanceCharge").Single().Element(s_ram + "ActualAmount")!.SetAttributeValue("currencyID", model.CurrencyCode);
        var lost = new XElement(s_ram + "ReasonCode", new XAttribute("listID", "4465"), new XAttribute("listAgencyID", "6"), "95");
        var kept = xml.Descendants(s_ram + "AppliedTradeAllowanceCharge").Single();
        var charge = new XElement(kept);
        charge.Descendants(s_udt + "Indicator").Single().Value = "true";
        charge.Add(new XElement(s_ram + "Unknown", "hidden"));
        var foreign = new XElement(kept);
        foreign.Element(s_ram + "ActualAmount")!.SetAttributeValue("currencyID", "USD");
        foreign.Add(new XElement(s_ram + "CalculationPercent", new XAttribute("format", "0.00"), "10"), lost);
        kept.AddBeforeSelf(foreign, new XElement(kept), charge);
        kept.Add(lost, new XElement(s_ram + "Reason", "hidden"));
        xml.Descendants(s_ram + "NetPriceProductTradePrice").Single().AddFirst(new XElement(s_ram + "TypeCode", "AAK"));
        xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").First().AddBeforeSelf(new XElement(s_ram + "SpecifiedLogisticsServiceCharge", new XElement(s_ram + "Description", "hidden")));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(1m, report.Invoice.Lines[0].Price.PriceDiscount);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "BT-147", "AppliedTradeAllowanceCharge[1]"),
                (ImportEffect.Collapsed, "BT-147", "AppliedTradeAllowanceCharge[2]"),
                (ImportEffect.Omitted, "BT-147", "AppliedTradeAllowanceCharge[3]"),
                (ImportEffect.Unassessed, "BT-147", "Unknown[1]"),
                (ImportEffect.Omitted, "BT-147", "ReasonCode[1]"),
                (ImportEffect.Omitted, "BT-147", "Reason[1]"),
                (ImportEffect.Omitted, "BG-29", "TypeCode[1]"),
                (ImportEffect.Omitted, null, "Description[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Term, f.SourcePath.Split('/')[^1])));
    }

    [Fact]
    public void Outside_extended_the_vat_details_of_prices_and_allowances_are_omitted()
    {
        var model = TestInvoices.Simple();
        var xml = Parse(CiiWriter.ToBytes(model with
        {
            Allowances = [new() { Amount = 1m, Reason = "Document", VatCategoryCode = "S", VatRate = 19m }],
            Lines = [model.Lines[0] with { Allowances = [new() { Amount = 1m, Reason = "Line" }] }],
        }));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        var tax = xml.Descendants(s_ram + "CategoryTradeTax").Single();
        tax.Add(
            new XElement(s_ram + "ExemptionReason", "hidden"), new XElement(s_ram + "ExemptionReasonCode", "VATEX-EU-132"),
            new XElement(s_ram + "TaxPointDate", new XElement(s_udt + "DateString", new XAttribute("format", "102"), "20261225")),
            new XElement(s_ram + "GrandTotalAmount", "1"), new XElement(s_ram + "GrandTotalAmount", "2"));
        xml.Descendants(s_ram + "SpecifiedTradeAllowanceCharge").Single(e => e.Parent!.Name.LocalName == "SpecifiedLineTradeSettlement")
            .Add(new XElement(s_ram + "CategoryTradeTax", new XElement(s_ram + "TypeCode", new XAttribute("listID", "5153"), new XAttribute("listAgencyID", "6"), "VAT"),
                new XElement(s_ram + "GrandTotalAmount", new XAttribute("currencyID", "USD"), "1")));
        tax.AddBeforeSelf(new XElement(s_ram + "ReasonCode", new XAttribute("listID", "5153"), "AAE"));
        var net = xml.Descendants(s_ram + "NetPriceProductTradePrice").Single();
        net.Add(new XElement(s_ram + "IncludedTradeTax", new XElement(s_ram + "LineTotalBasisAmount", "1"), new XElement(s_ram + "AllowanceChargeBasisAmount", "1"), new XElement(s_ram + "GrandTotalAmount", "1")));
        net.AddAfterSelf(new XElement(s_ram + "EffectiveNetProductTradePrice", new XElement(s_ram + "ChargeAmount", "1")));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal("AAE", report.Invoice.Allowances[0].ReasonCode);
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Omitted, f.Effect));
        Assert.Equal(
            [
                ("Lines[0].Price", "BG-29", "LineTotalBasisAmount[1]"),
                ("Lines[0].Price", "BG-29", "AllowanceChargeBasisAmount[1]"),
                ("Lines[0].Price", "BG-29", "GrandTotalAmount[1]"),
                ("Lines[0].Price", "BG-29", "ChargeAmount[1]"),
                ("Lines[0].Allowances[0]", "BG-27", "GrandTotalAmount[1]"),
                ("Allowances[0].ReasonCode", "BT-98", "@listID"),
                ("Allowances[0]", "BG-20", "ExemptionReason[1]"),
                ("Allowances[0]", "BG-20", "ExemptionReasonCode[1]"),
                ("Allowances[0]", "BG-20", "DateString[1]"),
                ("Allowances[0]", "BG-20", "@format"),
                ("Allowances[0]", "BG-20", "GrandTotalAmount[1]"),
                ("Allowances[0]", "BG-20", "GrandTotalAmount[2]"),
            ],
            report.Findings.Select(f => (f.Field?.Path, f.Field?.Term, f.SourcePath.Split('/')[^1])));
    }

    [Theory]
    [InlineData(false, "5189", true)]
    [InlineData(false, "7161", false)]
    [InlineData(true, "7161", true)]
    [InlineData(true, "5189", false)]
    [InlineData(false, "4465_AllowanceChargeReasonCode", true)]
    [InlineData(true, "4465_AllowanceChargeReasonCode", true)]
    public void The_code_list_that_the_term_of_a_reason_code_implies_is_no_loss(bool charge, string list, bool implied)
    {
        DocumentAllowanceCharge[] items = [new() { Amount = 1m, Reason = "Document", VatCategoryCode = "S", VatRate = 19m }];
        var model = TestInvoices.Simple();
        var xml = Parse(CiiWriter.ToBytes(charge ? model with { Charges = [.. items] } : model with { Allowances = [.. items] }));
        xml.Descendants(s_ram + "SpecifiedTradeAllowanceCharge").Single().Element(s_ram + "Reason")!
            .AddBeforeSelf(new XElement(s_ram + "ReasonCode", new XAttribute("listID", list), implied ? new XAttribute("listAgencyID", "6") : null, "AA"));

        var findings = ReadBoth(Bytes(xml)).Findings;
        Assert.Equal(implied ? [] : [ImportEffect.Omitted], findings.Select(f => f.Effect));
        xml.Descendants(s_ram + "ReasonCode").Single().Value = "";
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
    }

    [Fact]
    public void The_vat_marker_of_a_lost_tax_group_hides_no_unknown_attribute()
    {
        var xml = Parse(CiiWriter.ToBytes(TestInvoices.Simple()));
        XNamespace foreign = "urn:example:notes";
        XAttribute[] Unknown() => [new(foreign + "note", "hidden"), new("custom", "hidden"), new("uri", "hidden")];
        xml.Descendants(s_ram + "NetPriceProductTradePrice").Single().Add(new XElement(s_ram + "IncludedTradeTax",
            new XElement(s_ram + "TypeCode", new XAttribute("listID", "5153"), Unknown(), "VAT")));
        xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Element(s_ram + "InvoiceCurrencyCode")!.AddAfterSelf(
            new XElement(s_ram + "PayeeTradeParty",
                new XElement(s_ram + "Name", "Payee"),
                new XElement(s_ram + "DefinedTradeContact", new XElement(s_ram + "PersonName", new XAttribute("languageID", "de"), Unknown(), "hidden"), new XElement(s_ram + "TypeCode", "VAT")),
                new XElement(s_ram + "SpecifiedTaxRegistration", new XElement(s_ram + "ID", new XAttribute("schemeID", "VA"),
                    new XAttribute("schemeAgencyID", "9"), Unknown(), "hidden"))));

        var agreement = xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single();
        agreement.Elements(s_ram + "BuyerReference").Remove();
        agreement.AddFirst(new XElement(s_ram + "BuyerReference", new XAttribute("custom", "hidden"), "hidden"), new XElement(s_ram + "BuyerReference", "kept"));
        agreement.Elements().Last().AddAfterSelf(
            new XElement(s_ram + "AdditionalReferencedDocument",
                new XElement(s_ram + "IssuerAssignedID", "Tender"),
                new XElement(s_ram + "TypeCode", "50"),
                new XElement(s_ram + "AttachmentBinaryObject", new XAttribute("mimeCode", "text/csv"), new XAttribute("filename", "hidden.csv"),
                    new XAttribute("custom", "hidden"), "aGlkZGVu")));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
            [
                (ImportEffect.Unassessed, "TypeCode[1]/@note"),
                (ImportEffect.Unassessed, "TypeCode[1]/@custom"),
                (ImportEffect.Unassessed, "TypeCode[1]/@uri"),
                (ImportEffect.Collapsed, "ApplicableHeaderTradeAgreement[1]/BuyerReference[1]"),
                (ImportEffect.Unassessed, "BuyerReference[1]/@custom"),
                (ImportEffect.Omitted, "AdditionalReferencedDocument[1]/AttachmentBinaryObject[1]"),
                (ImportEffect.Unassessed, "AttachmentBinaryObject[1]/@custom"),
                (ImportEffect.Omitted, "DefinedTradeContact[1]/PersonName[1]"),
                (ImportEffect.Unassessed, "PersonName[1]/@note"),
                (ImportEffect.Unassessed, "PersonName[1]/@custom"),
                (ImportEffect.Unassessed, "PersonName[1]/@uri"),
                (ImportEffect.Omitted, "DefinedTradeContact[1]/TypeCode[1]"),
                (ImportEffect.Omitted, "SpecifiedTaxRegistration[1]/ID[1]"),
                (ImportEffect.Omitted, "ID[1]/@schemeID"),
                (ImportEffect.Unassessed, "ID[1]/@note"),
                (ImportEffect.Unassessed, "ID[1]/@custom"),
                (ImportEffect.Unassessed, "ID[1]/@uri"),
            ],
            report.Findings.Select(f => (f.Effect, string.Join('/', f.SourcePath.Split('/')[^2..]))));
    }

    [Fact]
    public void A_price_that_ubl_refuses_is_an_export_finding_only()
    {
        var bytes = Bytes(WithPricing());
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal(ConversionStatus.Blocked, conversion.Status);
        Assert.Empty(conversion.Import!.Findings);
        Assert.Contains(conversion.Export!.Findings, f => f.Field.Path.StartsWith("Lines[0].Price.GrossPriceVariations", StringComparison.Ordinal));

        // The price types belong to 1.10. The report does not depend on the release that a validator applies.
        Assert.Equal(ValidationStatus.Invalid, new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 }).Validate(bytes).Status);
        Assert.True(CiiSchemaValidator.Validate(bytes, FacturXRelease.V110).IsValid);
    }

    private static XElement[] Scalars(XElement xml) =>
        [.. xml.Descendants().Where(e => !e.HasElements && e.Ancestors().Any(a => s_pricingGroups.Contains(a.Name.LocalName)))];

    private static XElement WithPricing()
    {
        var model = TestInvoices.Extended();
        var line = model.Lines[0];
        var unit = line.UnitCode;
        PriceAdjustment[] adjustments =
        [
            new() { IsCharge = false, Amount = 10m, Percentage = 10m, BaseAmount = 100m, ReasonCode = "95", Reason = "Discount", AmountIncludingVat = 11.9m },
            new() { IsCharge = true, Amount = 0m, NonVatTaxCode = "AAE", Reason = "Duty", AmountIncludingVat = 0m },
        ];
        model = model with
        {
            Lines =
            [
                line with
                {
                    Allowances = [new() { Amount = 1m, ReasonCode = "95", Reason = "Line", AmountIncludingVat = 1.19m }],
                    Charges = [new() { Amount = 1m, NonVatTaxCode = "AAE", Reason = "Duty", AmountIncludingVat = 1.19m }],
                    Price = new PriceDetails
                    {
                        NetPrice = line.Price.NetPrice, GrossPrice = line.Price.NetPrice + 10m, BaseQuantity = 1m, BaseQuantityUnitCode = unit,
                        Adjustments = [.. adjustments], GrossPriceIncludingVat = 120m,
                        NetPriceVat = new PriceVat { TaxAmount = 0m, CategoryCode = "E", Rate = 0m, ExemptionReason = "Exempt", ExemptionReasonCode = "VATEX-EU-132", PriceIncludingVat = 100m },
                        GrossPriceVariations =
                        [
                            new() { TypeCode = "AAK", Amount = 130m, BaseQuantity = 2m, BaseQuantityUnitCode = unit, Adjustments = [.. adjustments], PriceIncludingVat = 150m },
                            new() { TypeCode = "AAL", Amount = 140m },
                        ],
                        NetPriceVariations = [new() { TypeCode = "AAK", Amount = 120m, BaseQuantity = 2m, BaseQuantityUnitCode = unit }],
                        EffectiveNetPrice = new EffectiveNetPrice { Amount = 99m, BaseQuantity = 1m, BaseQuantityUnitCode = unit },
                    },
                },
            ],
            Allowances = [new() { Amount = 2m, Reason = "Document", ReasonCode = "95", VatCategoryCode = "E", VatRate = 0m, VatExemptionReason = "Exempt", VatExemptionReasonCode = "VATEX-EU-132", AmountIncludingVat = 2m }],
            Charges = [new() { Amount = 2m, Reason = "Duty", NonVatTaxCode = "AAE", VatCategoryCode = "S", VatRate = 19m, AmountIncludingVat = 2.38m }],
            LogisticsServiceCharges =
            [
                new()
                {
                    Description = "Freight", Amount = 5m,
                    Taxes =
                    [
                        new() { CategoryCode = "S", Rate = 19m, AmountIncludingVat = 5.95m },
                        new() { CategoryCode = "E", Rate = 0m, ExemptionReason = "Exempt", ExemptionReasonCode = "VATEX-EU-132" },
                    ],
                },
            ],
        };
        return Parse(CiiWriter.ToBytes(model, FacturXRelease.V110));
    }
}
