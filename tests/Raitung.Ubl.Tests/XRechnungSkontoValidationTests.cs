using Raitung.Cii;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

/// <summary>Payment terms (BT-20) from <see cref="XRechnungSkonto.Format"/>, written as CII and as UBL.</summary>
public sealed class XRechnungSkontoValidationTests
{
    private static readonly ValueList<XRechnungCashDiscount> Discounts =
    [
        new() { Days = 0, Percentage = 3m },
        new() { Days = 14, Percentage = 2.25m, BaseAmount = 357.93m },
        new() { Days = 28, Percentage = 1m, BaseAmount = -10m },
    ];

    [Theory]
    [InlineData(null, "")]
    [InlineData("Zahlbar innerhalb von 30 Tagen.\nDanach Verzugszinsen.", "Zahlbar innerhalb von 30 Tagen.\nDanach Verzugszinsen.\n")]
    public void Discounts_pass_the_published_rules_and_read_back(string? text, string expectedText)
    {
        var invoice = XRechnungInvoices.Simple() with { PaymentTerms = XRechnungSkonto.Format(Discounts, text) };
        Assert.Empty(XRechnungInvoice.Check(invoice));

        foreach (var (xml, read) in Written(invoice))
        {
            var result = XRechnungSkonto.Parse(read.PaymentTerms);
            Assert.Equal(invoice.PaymentTerms, read.PaymentTerms);
            Assert.Equal(Discounts, result.Discounts);
            Assert.Equal(expectedText, result.Text);
            Assert.Empty(result.Problems);
        }

        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        foreach (var (xml, _) in Written(invoice))
        {
            var report = Validator().Validate(xml);
            Assert.True(report.IsValid, report.ToString());
            Assert.Empty(report.Findings);
        }
    }

    [Theory]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#", XRechnungSkontoProblemKind.MissingLineBreak)]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2#\n", XRechnungSkontoProblemKind.Malformed)]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#\nAuftrag #12# nennen", XRechnungSkontoProblemKind.NumberSignInText)]
    public void The_published_rules_reject_what_the_parser_reports(string terms, XRechnungSkontoProblemKind expected)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        foreach (var (xml, read) in Written(XRechnungInvoices.Simple() with { PaymentTerms = terms }))
        {
            Assert.Equal(expected, Assert.Single(XRechnungSkonto.Parse(read.PaymentTerms).Problems).Kind);
            Assert.Contains(Validator().Validate(xml).Errors, finding => finding.RuleId == "BR-DE-18");
        }
    }

    private static InvoiceValidator Validator() =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    private static IEnumerable<(byte[] Xml, Invoice Read)> Written(Invoice invoice)
    {
        var cii = CiiWriter.ToBytes(invoice);
        yield return (cii, CiiReader.Read(cii));
        var ubl = UblWriter.ToBytes(invoice);
        yield return (ubl, UblReader.Read(ubl));
    }
}
