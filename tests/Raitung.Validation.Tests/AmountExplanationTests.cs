using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raitung.Cii;

namespace Raitung.Validation.Tests;

public sealed class AmountExplanationTests
{
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, FacturXRelease.V1092)]
    [InlineData(true, FacturXRelease.V110)]
    public void Header_explanations_use_the_stored_operands_for_the_failed_rule(bool cii, FacturXRelease? release)
    {
        var validator = Validator(release);
        Check("BR-CO-10", "BT-106", "LineTotalAmount", "LineExtensionAmount", 214.16m);
        Check("BR-CO-11", "BT-107", "AllowanceTotalAmount", "AllowanceTotalAmount", 2.50m);
        Check("BR-CO-12", "BT-108", "ChargeTotalAmount", "ChargeTotalAmount", 4.90m);
        Check("BR-CO-13", "BT-109", "TaxBasisTotalAmount", "TaxExclusiveAmount", 216.56m);
        Check("BR-CO-14", "BT-110", "TaxTotalAmount", "TaxAmount", 19.06m);
        Check("BR-CO-15", "BT-112", "GrandTotalAmount", "TaxInclusiveAmount", 235.62m);
        Check("BR-CO-16", "BT-115", "DuePayableAmount", "PayableAmount", 185.61m);

        void Check(string id, string term, string ciiName, string ublName, decimal expected)
        {
            var xml = Example(cii);
            var element = !cii && id == "BR-CO-14" ? Elements(xml, ublName).First()
                : Elements(Summary(xml, cii), cii ? ciiName : ublName).Single();
            element.Value = "0.00";
            var report = Explain(validator, xml);
            var evidence = For(report, id);

            Assert.Equal(term, evidence.Field.Term);
            Assert.StartsWith("Totals.", evidence.Field.Path, StringComparison.Ordinal);
            Assert.False(evidence.IsMissing);
            Assert.Equal(0m, evidence.Actual);
            Assert.Equal(expected, evidence.Expected);
            Assert.Equal(cii && id == "BR-CO-15" ? 216.56m : null, evidence.Alternative);
            Assert.Null(evidence.PermittedRange);
            Assert.Contains(expected.ToString("0.00", CultureInfo.InvariantCulture), evidence.English, StringComparison.Ordinal);
            Assert.Contains(expected.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ','), evidence.German, StringComparison.Ordinal);
            Assert.DoesNotContain("0.00", evidence.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_absent_total_is_distinct_from_a_stored_zero(bool cii)
    {
        var xml = Example(cii);
        Elements(Summary(xml, cii), "AllowanceTotalAmount").Single().Remove();
        var report = Explain(Validator(), xml);
        var allowance = For(report, "BR-CO-11");

        Assert.True(allowance.IsMissing);
        Assert.Null(allowance.Actual);
        Assert.Equal(2.50m, allowance.Expected);
        Assert.Contains("fehlt", allowance.German, StringComparison.Ordinal);
        Assert.Contains("missing", allowance.English, StringComparison.Ordinal);
        Assert.Equal(219.06m, For(report, "BR-CO-13").Expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Group_occurrences_and_tolerance_bounds_follow_the_binding(bool cii)
    {
        var xml = Example(cii);
        var amounts = GroupAmounts(xml, cii);
        amounts[0].Value = "16.04";
        amounts[1].Value = "-5.03";
        amounts[2].Value = "0.50";

        var report = Explain(Validator(), xml);
        var entries = report.Findings.Where(f => f.Finding.RuleId == "BR-CO-17").Select(f => f.Explanation!).ToArray();

        Assert.Equal(cii ? 2 : 3, entries.Length);
        Assert.Equal(new InvoiceField("VatBreakdown[1].TaxAmount", "BT-117"), entries[^2].Field);
        Assert.Equal(-5.03m, entries[^2].Actual);
        Assert.Null(entries[^2].Expected);
        Assert.Equal(new AmountRange(3.02m, 5.02m, cii, cii, true), entries[^2].PermittedRange);
        Assert.Contains("Absolutwert", entries[^2].German, StringComparison.Ordinal);
        Assert.Contains("absolute value", entries[^2].English, StringComparison.Ordinal);
        Assert.Equal(new AmountRange(-0.5m, 0.5m, true, false, false), entries[^1].PermittedRange);
        Assert.Equal("VatBreakdown[2].TaxAmount", entries[^1].Field.Path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_credit_keeps_its_sign_and_the_VAT_comparison_uses_magnitudes(bool cii)
    {
        var xml = Example(cii, "credit-note");
        GroupAmounts(xml, cii)[0].Value = "-40.00";
        Elements(Summary(xml, cii), cii ? "DuePayableAmount" : "PayableAmount").Single().Value = "-249.00";
        var report = Explain(Validator(), xml);

        Assert.Equal(-248.15m, For(report, "BR-CO-16").Expected);
        Assert.Equal(-40m, For(report, "BR-CO-17").Actual);
        Assert.Equal(new AmountRange(37.02m, 39.02m, cii, cii, true), For(report, "BR-CO-17").PermittedRange);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_rule_rounds_the_rate_before_selecting_the_zero_branch(bool cii)
    {
        var xml = Example(cii);
        var group = GroupAmounts(xml, cii)[1].Parent!;
        Elements(group, cii ? "RateApplicablePercent" : "Percent").Single().Value = "0.49";
        var report = Explain(Validator(), xml);

        Assert.Equal(new AmountRange(-0.5m, 0.5m, true, false, false), For(report, "BR-CO-17").PermittedRange);
    }

    [Fact]
    public void A_calendar_date_can_prevent_model_reading_without_losing_the_stored_line_total()
    {
        var xml = Example(true);
        Elements(xml, "DateTimeString").First().Value = "20260230";
        Elements(Summary(xml, true), "LineTotalAmount").Single().Value = "214.17";
        Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Encoding.UTF8.GetBytes(xml.ToString())));

        var report = Explain(Validator(FacturXRelease.V110), xml);
        var amount = For(report, "BR-CO-10");

        Assert.Equal(214.17m, amount.Actual);
        Assert.Equal(214.16m, amount.Expected);
        Assert.All(report.Findings.Where(f => f.Finding.RuleId?.StartsWith("BR-CO-", StringComparison.Ordinal) != true),
            item => Assert.Null(item.Explanation));
    }

    [Fact]
    public void An_unavailable_currency_total_does_not_make_zero_the_expected_tax()
    {
        var xml = Example(false);
        Elements(xml, "TaxAmount").First().SetAttributeValue("currencyID", "USD");
        var report = Explain(Validator(), xml);

        var gross = For(report, "BR-CO-15");
        Assert.Equal(235.62m, gross.Actual);
        Assert.Null(gross.Expected);
        Assert.Null(gross.Alternative);
        Assert.Contains("uncertain", gross.English, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void XPath_rounds_a_negative_half_cent_towards_positive_infinity(bool cii)
    {
        var xml = Example(cii, "credit-note");
        var first = Elements(xml, cii ? "LineTotalAmount" : "LineExtensionAmount")
            .First(e => e.Parent!.Name.LocalName != "LegalMonetaryTotal");
        var before = decimal.Parse(first.Value, CultureInfo.InvariantCulture);
        first.Value = (before - 0.015m).ToString(CultureInfo.InvariantCulture);

        var report = Explain(cii ? Validator(FacturXRelease.V110) : Validator(), xml);
        Assert.Equal(-210.14m, For(report, "BR-CO-10").Expected);
    }

    [Theory]
    [InlineData("-0.00", "0.00")]
    [InlineData("-0.001", "0.00")]
    [InlineData("-0.005", "0.00")]
    [InlineData("0.00", "-0.00")]
    public void Saxon_signed_zero_comparisons_keep_the_sign_on_each_side(string tax, string total)
    {
        var xml = Example(true, "reverse-charge");
        Elements(xml, "CalculatedAmount").Single().Value = tax;
        Elements(xml, "TaxTotalAmount").Single().Value = total;
        var report = Explain(Validator(FacturXRelease.V1092), xml);

        var amount = For(report, "BR-CO-14");
        Assert.True(amount.SignOfZeroDiffers);
        Assert.Equal(total.StartsWith('-'), decimal.IsNegative(amount.Actual!.Value));
        Assert.Equal(tax.StartsWith('-'), decimal.IsNegative(amount.Expected!.Value));
        Assert.Contains("-0.00", amount.English, StringComparison.Ordinal);
        Assert.Contains("-0,00", amount.German, StringComparison.Ordinal);
        Assert.Contains("negative zero", amount.English, StringComparison.Ordinal);
        Assert.Contains("negativer Null", amount.German, StringComparison.Ordinal);

        var specification = new InvoiceValidator(new InvoiceValidatorOptions { SaxonCompatible = false });
        Assert.DoesNotContain(Explain(specification, xml).Findings, f => f.Finding.RuleId == "BR-CO-14");
    }

    [Fact]
    public void UBL_compares_gross_directly_without_payments_but_rounds_the_difference_with_BT_114()
    {
        var credit = Example(false, "credit-note");
        Elements(credit, "TaxInclusiveAmount").Single().Value = "-248.155";
        var exact = For(Explain(Validator(), credit), "BR-CO-16");
        Assert.Equal(-248.155m, exact.Expected);

        var xml = Example(false);
        Elements(xml, "PayableRoundingAmount").Single().Value = "0.005";
        var payable = For(Explain(Validator(), xml), "BR-CO-16");
        Assert.Null(payable.Expected);
        Assert.Equal(new AmountRange(185.62m, 185.63m, true, false, false), payable.PermittedRange);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_amount_outside_exact_decimal_precision_is_present_but_unknown(bool cii)
    {
        var xml = Example(cii);
        Elements(Summary(xml, cii), cii ? "GrandTotalAmount" : "TaxInclusiveAmount").Single().Value =
            "7922816251426433759354395033.55";
        var report = Explain(Validator(), xml);
        var gross = For(report, "BR-CO-15");

        Assert.False(gross.IsMissing);
        Assert.Null(gross.Actual);
        Assert.Contains("unklar", gross.German, StringComparison.Ordinal);
        Assert.Equal(235.62m, gross.Expected);
        Assert.Null(For(report, "BR-CO-16").Expected);
    }

    [Fact]
    public void An_unknown_rule_release_cannot_borrow_the_tested_semantics()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var path = Path.Combine(TestInputs.CenDirectory, "ubl", "schematron", "preprocessed", "EN16931-UBL-validation-preprocessed.sch");
        using var modified = new MemoryStream([.. File.ReadAllBytes(path), (byte)' ']);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = CenRules.FromSchematron(null, modified) });
        var xml = Example(false);
        Elements(xml, "PayableAmount").Single().Value = "0";
        var report = Explain(validator, xml);

        Assert.Contains(report.Findings, f => f.Finding.RuleId == "BR-CO-16");
        Assert.All(report.Findings, f => Assert.Null(f.Explanation));
    }

    [Fact]
    public void Format_failures_return_every_original_finding()
    {
        var validator = new InvoiceValidator();
        foreach (var bytes in new[] { "<broken"u8.ToArray(), "<Order />"u8.ToArray(), "<!DOCTYPE a><a />"u8.ToArray() })
        {
            var result = validator.ValidateWithExplanations(bytes);
            Assert.Equal(validator.Validate(bytes), result.Report);
            var item = Assert.Single(result.Findings);
            Assert.Same(result.Report.Findings[0], item.Finding);
            Assert.Null(item.Explanation);
        }
    }

    private static InvoiceValidator Validator(FacturXRelease? release = null)
    {
        if (release.HasValue)
        {
            return new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release.Value });
        }

        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        return new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
    }

    private static ExplainedValidationReport Explain(InvoiceValidator validator, XElement xml)
    {
        var bytes = Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
        var result = validator.ValidateWithExplanations(bytes);
        Assert.Equal(validator.Validate(bytes), result.Report);
        Assert.Equal(result.Report.Findings.Count, result.Findings.Count);
        for (var index = 0; index < result.Findings.Count; index++)
        {
            Assert.Same(result.Report.Findings[index], result.Findings[index].Finding);
        }

        return result;
    }

    private static AmountExplanation For(ExplainedValidationReport report, string id)
    {
        var item = Assert.Single(report.Findings, f => f.Finding.RuleId == id);
        return Assert.IsType<AmountExplanation>(item.Explanation);
    }

    private static XElement Example(bool cii, string name = "multi-rate") =>
        XElement.Load(Path.Combine(TestInputs.CorpusDirectory(cii ? "cii-generated" : "ubl-generated")!, name + ".xml"));

    private static XElement Summary(XElement xml, bool cii) =>
        Elements(xml, cii ? "SpecifiedTradeSettlementHeaderMonetarySummation" : "LegalMonetaryTotal").Single();

    private static XElement[] GroupAmounts(XElement xml, bool cii) =>
        cii ? Elements(xml, "CalculatedAmount").ToArray() : Elements(xml, "TaxSubtotal").Select(g => Elements(g, "TaxAmount").Single()).ToArray();

    private static IEnumerable<XElement> Elements(XElement xml, string name) =>
        xml.Descendants().Where(element => element.Name.LocalName == name);
}
