using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Tests;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string ExchangePath = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/ApplicableHeaderTradeSettlement[1]/TaxApplicableTradeCurrencyExchange";

    [Theory]
    [InlineData("1.0875")]
    [InlineData("1.2")]
    public void A_lost_exchange_record_is_reported_from_xml_and_hybrid(string rate)
    {
        var control = WithExchange();
        var expected = ReadBoth(Bytes(control));
        Assert.Empty(expected.Findings);
        Assert.False(InvoiceReader.Open(Bytes(control)).AssessConversion().HasChanges);

        var bytes = Bytes(WithExchange(Exchange(rate)));
        var report = ReadBoth(bytes);
        Assert.True(report.IsComplete);
        Assert.Equal(expected.Invoice, report.Invoice);
        Assert.Equal("USD", report.Invoice.VatAccountingCurrencyCode);
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, null), (f.Effect, f.Field)));
        Assert.Equal(
            [
                ExchangePath + "[1]/SourceCurrencyCode[1]", ExchangePath + "[1]/TargetCurrencyCode[1]", ExchangePath + "[1]/ConversionRate[1]",
                ExchangePath + "[1]/ConversionRateDateTime[1]/DateTimeString[1]", ExchangePath + "[1]/ConversionRateDateTime[1]/DateTimeString[1]/@format",
            ],
            report.Findings.Select(f => f.SourcePath));
        Assert.DoesNotContain(rate, report.Findings.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("20260115", report.Findings.ToString(), StringComparison.Ordinal);

        var hybrid = InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), bytes));
        Assert.Equal(report.Findings, hybrid.ReadWithReport().Findings);

        // The writers get the same model with and without the record, so only the import shows the loss.
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.True(conversion.HasChanges);
        Assert.Empty(conversion.Differences);
        Assert.Equal(InvoiceReader.Open(Bytes(control)).AssessConversion().PrecisionFindings, conversion.PrecisionFindings);
        Assert.Equal(CiiWriter.ToBytes(expected.Invoice), CiiWriter.ToBytes(report.Invoice));
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void The_exchange_rate_does_not_change_the_validation_verdict(FacturXRelease release)
    {
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
        foreach (var xml in new[] { WithExchange(), WithExchange(Exchange("1.0875")), WithExchange(Exchange("1.2")) })
        {
            var report = validator.Validate(Bytes(xml));
            Assert.Equal(ValidationStatus.Valid, report.Status);
            Assert.Empty(report.Findings);
        }
    }

    [Fact]
    public void Repeated_partial_and_extended_exchange_records_stay_visible()
    {
        var partial = new XElement(s_ram + "TaxApplicableTradeCurrencyExchange",
            new XElement(s_ram + "SourceUnitBasisNumeric", "100"), new XElement(s_ram + "ConversionRate", "hidden"),
            new XElement(s_ram + "ConversionRateDateTime", new XElement(s_ram + "DateTimeString", "hidden")),
            new XElement(s_ram + "AssociatedReferencedDocument", new XElement(s_ram + "IssuerAssignedID", "hidden")));
        var report = ReadBoth(Bytes(WithExchange(partial, new XElement(s_ram + "TaxApplicableTradeCurrencyExchange", new XElement(s_ram + "ConversionRate", "hidden")),
            new XElement(s_ram + "InvoiceApplicableTradeCurrencyExchange", new XElement(s_ram + "ConversionRate", "hidden")))));
        Assert.Equal(
            [
                (ImportEffect.Omitted, ExchangePath + "[1]/SourceUnitBasisNumeric[1]"),
                (ImportEffect.Omitted, ExchangePath + "[1]/ConversionRate[1]"),
                (ImportEffect.Unassessed, ExchangePath + "[1]/ConversionRateDateTime[1]/DateTimeString[1]"),
                (ImportEffect.Unassessed, ExchangePath + "[1]/AssociatedReferencedDocument[1]"),
                (ImportEffect.Omitted, ExchangePath + "[2]/ConversionRate[1]"),
                (ImportEffect.Omitted, ExchangePath.Replace("/Tax", "/Invoice", StringComparison.Ordinal) + "[1]/ConversionRate[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.SourcePath)));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Payment_exchange_records_and_plain_dates_are_covered_and_empty_dates_are_not_lost()
    {
        XNamespace udt = CiiNamespaces.Udt;
        XElement Payment(params object[] content) => new(s_ram + "PaymentApplicableTradeCurrencyExchange", content);
        XElement Date(params object[] content) => new(s_ram + "ConversionRateDateTime", content);
        Assert.Empty(ReadBoth(Bytes(WithExchange(Payment(Date(new XElement(udt + "DateTimeString", new XAttribute("format", "102"))))))).Findings);

        var report = ReadBoth(Bytes(WithExchange(Payment(new XElement(s_ram + "ConversionRate", new XAttribute("format", "0.0000"), "1.0875"),
            Date(new XElement(udt + "DateTime", "2026-01-15T00:00:00"))))));
        Assert.Equal([(ImportEffect.Omitted, "ConversionRate[1]"), (ImportEffect.Omitted, "DateTime[1]")],
            report.Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));

        // Only a date string has a format.
        report = ReadBoth(Bytes(WithExchange(Payment(Date(new XElement(udt + "DateTime", new XAttribute("format", "102"), "2026-01-15T00:00:00"))))));
        Assert.Equal(ImportEffect.Unassessed, Assert.Single(report.Findings, f => f.SourcePath.EndsWith("/@format", StringComparison.Ordinal)).Effect);
    }

    private static XElement Exchange(string rate) => new(s_ram + "TaxApplicableTradeCurrencyExchange",
        new XElement(s_ram + "SourceCurrencyCode", "EUR"),
        new XElement(s_ram + "TargetCurrencyCode", "USD"),
        new XElement(s_ram + "ConversionRate", rate),
        new XElement(s_ram + "ConversionRateDateTime", new XElement((XNamespace)CiiNamespaces.Udt + "DateTimeString", new XAttribute("format", "102"), "20260115")));

    private static XElement WithExchange(params XElement[] exchanges)
    {
        var model = TestInvoices.Extended();
        model = model with { VatAccountingCurrencyCode = "USD", Totals = model.Totals with { VatTotalInAccountingCurrency = 20.66m } };
        var xml = Parse(CiiWriter.ToBytes(model));
        xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").First().AddBeforeSelf(exchanges);
        return xml;
    }
}
