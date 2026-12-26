using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string ExchangePath = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/ApplicableHeaderTradeSettlement[1]/TaxApplicableTradeCurrencyExchange";

    [Theory]
    [InlineData("1.0875", "20260115", FacturXRelease.V1092)]
    [InlineData("1.08750", null, FacturXRelease.V110)]
    [InlineData("0.9195402298850574712643678161", "20260115", FacturXRelease.V110)]
    public void An_extended_exchange_record_survives_an_unrelated_edit(string rate, string? date, FacturXRelease release)
    {
        var record = Exchange(rate);
        if (date is null)
        {
            record.Element(s_ram + "ConversionRateDateTime")!.Remove();
        }

        var xml = WithExchange(record);
        var control = ReadBoth(Bytes(WithExchange())).Invoice;
        foreach (var bytes in new[] { Bytes(xml), InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), Bytes(xml))).Xml.ToArray() })
        {
            var report = ReadBoth(bytes);
            Assert.Empty(report.Findings);
            var exchange = report.Invoice.CurrencyExchange!;
            Assert.Equal(("EUR", "USD", date is null ? null : new DateOnly(2026, 1, 15)), (exchange.SourceCurrencyCode, exchange.TargetCurrencyCode, exchange.Date));
            Assert.Equal(rate, exchange.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture));

            // Nothing else in the invoice depends on the record.
            Assert.Equal(control, report.Invoice with { CurrencyExchange = null });
            Assert.Equal(control.Totals, Raitung.Calculation.InvoiceCalculator.Calculate(report.Invoice).Totals);

            var expected = Parse(CiiWriter.ToBytes(control with { BuyerReference = "Edited" }, release));
            expected.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").First().AddBeforeSelf(record);
            var edited = CiiWriter.ToBytes(report.Invoice with { BuyerReference = "Edited" }, release);
            Assert.Equal(XmlCanonical.Lines(Bytes(expected)), XmlCanonical.Lines(edited));
            Assert.Empty(CiiWriter.Preview(report.Invoice, release).Findings);
            var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
            Assert.True(verdict.IsValid, verdict.ToString());
        }
    }

    [Fact]
    public void A_repeated_or_unreadable_exchange_record_is_reported()
    {
        XNamespace udt = CiiNamespaces.Udt;
        var odd = Exchange("1.0875");
        odd.Element(s_ram + "SourceCurrencyCode")!.AddAfterSelf(new XElement(s_ram + "SourceUnitBasisNumeric", "1"));
        odd.Descendants(udt + "DateTimeString").Single().SetAttributeValue("format", "205");
        var report = ReadBoth(Bytes(WithExchange(Exchange("1.5"), odd)));
        Assert.Equal(new CurrencyExchange { SourceCurrencyCode = "EUR", TargetCurrencyCode = "USD", Rate = 1.0875m }, report.Invoice.CurrencyExchange);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "CurrencyExchange", ExchangePath + "[1]"),
                (ImportEffect.Omitted, "CurrencyExchange", ExchangePath + "[2]/SourceUnitBasisNumeric[1]"),
                (ImportEffect.Omitted, "CurrencyExchange.Date", ExchangePath + "[2]/ConversionRateDateTime[1]/DateTimeString[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, f.SourcePath)));

        // Too many digits, a missing currency or a rate for 100 units: no partial record that would be wrong when written.
        var hundred = Exchange("0.62");
        hundred.AddFirst(new XElement(s_ram + "SourceUnitBasisNumeric", "100"));
        var incomplete = Exchange("1.5");
        incomplete.Element(s_ram + "TargetCurrencyCode")!.Remove();
        foreach (var record in new[] { Exchange("0.91954022988505747126436781609195402"), hundred, incomplete })
        {
            report = ReadBoth(Bytes(WithExchange(record)));
            Assert.Null(report.Invoice.CurrencyExchange);
            Assert.Contains(ExchangePath + "[1]/ConversionRate[1]", report.Findings.Select(f => f.SourcePath));
            Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, null), (f.Effect, f.Field)));
        }
    }

    [Fact]
    public void An_exchange_record_is_compared_and_blocks_other_targets()
    {
        var invoice = XRechnungInvoices.Simple() with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            CurrencyExchange = new() { SourceCurrencyCode = "EUR", TargetCurrencyCode = "USD", Rate = 1.0875m, Date = new(2026, 1, 15) },
        };
        var other = invoice with { CurrencyExchange = invoice.CurrencyExchange with { Rate = 1.2m, Date = null, SourceCurrencyCode = "USD", TargetCurrencyCode = "EUR" } };
        Assert.Equal(["BT-X-258", "BT-X-259", "BT-X-260", "BT-X-261"], InvoiceComparer.Compare(invoice, other).Select(d => d.Before!.Term));
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var target = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            Assert.Equal("BG-X-41", Assert.Single(CiiWriter.Preview(target).Findings, f => f.Effect == ExportEffect.RejectedByWriter).Field.Term);
            Assert.Equal("BG-X-41", Assert.Single(UblWriter.Preview(target).Findings, f => f.Effect == ExportEffect.RejectedByWriter).Field.Term);
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(target));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(target));
        }

        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(CiiWriter.ToBytes(invoice)).AssessConversion().Status);
        var odd = invoice with { CurrencyExchange = invoice.CurrencyExchange with { SourceCurrencyCode = "", TargetCurrencyCode = "USD " } };
        Assert.Equal([(ExportEffect.InvalidInput, "BT-X-258"), (ExportEffect.Normalized, "BT-X-259")], CiiWriter.Preview(odd).Findings.Select(f => (f.Effect, f.Field.Term)));
    }

    [Theory]
    [InlineData("1.0875")]
    [InlineData("1.2")]
    public void A_lost_exchange_record_is_reported_from_xml_and_hybrid(string rate)
    {
        var control = Downgraded(WithExchange());
        var expected = ReadBoth(Bytes(control));
        Assert.Empty(expected.Findings);
        Assert.False(InvoiceReader.Open(Bytes(control)).AssessConversion().HasChanges);

        var bytes = Bytes(Downgraded(WithExchange(Exchange(rate))));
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
        var report = ReadBoth(Bytes(Downgraded(WithExchange(partial, new XElement(s_ram + "TaxApplicableTradeCurrencyExchange", new XElement(s_ram + "ConversionRate", "hidden")),
            new XElement(s_ram + "InvoiceApplicableTradeCurrencyExchange", new XElement(s_ram + "ConversionRate", "hidden"))))));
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
