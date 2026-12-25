using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string LineTaxSource = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/IncludedSupplyChainTradeLineItem[2]/SpecifiedLineTradeSettlement[1]/ApplicableTradeTax[1]";

    [Theory]
    [InlineData("Line reason", null)]
    [InlineData(null, "VATEX-EU-132-1I")]
    [InlineData("Line reason", "VATEX-EU-132-1I")]
    [InlineData(null, null)]
    public void A_line_exemption_reason_outside_extended_is_omitted_even_beside_a_header_reason(string? text, string? code)
    {
        var control = ReadBoth(Bytes(ExemptInvoice(InvoiceProfiles.XRechnung)));
        Assert.Empty(control.Findings);
        Assert.True(control.IsComplete);

        // The line can even repeat the header reason (BT-120). It is still a different occurrence.
        foreach (var header in new[] { "Header reason", text })
        {
            var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
            xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Element(s_ram + "ApplicableTradeTax")!
                .Element(s_ram + "ExemptionReason")!.Value = header ?? "Header reason";
            AddLineReason(xml, text, code);
            var bytes = Bytes(xml);
            var report = ReadBoth(bytes);

            Assert.True(report.IsComplete);
            Assert.Null(report.Invoice.Lines[1].VatExemptionReason);
            var expected = new List<string>();
            if (text is not null)
            {
                expected.Add(LineTaxSource + "/ExemptionReason[1]");
            }

            if (code is not null)
            {
                expected.Add(LineTaxSource + "/ExemptionReasonCode[1]");
            }

            Assert.Equal(expected, report.Findings.Select(f => f.SourcePath));
            Assert.All(report.Findings, f =>
            {
                Assert.Equal(ImportEffect.Omitted, f.Effect);
                Assert.Equal(new InvoiceField("Lines[1]", "BG-30"), f.Field);
            });
            Assert.DoesNotContain("Line reason", report.Findings.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("VATEX", report.Findings.ToString(), StringComparison.Ordinal);

            var conversion = InvoiceReader.Open(bytes).AssessConversion();
            Assert.Equal(expected.Count > 0, conversion.HasChanges);
            Assert.Equal(expected.Count > 0 ? ConversionStatus.ChangesDetected : ConversionStatus.NoChangesWithinScope, conversion.Status);
            Assert.Empty(conversion.Differences);
        }
    }

    [Fact]
    public void An_unknown_child_beside_a_line_exemption_reason_keeps_the_report_incomplete()
    {
        var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
        AddLineReason(xml, "Line reason", null);
        LineTax(xml).Add(new XElement(s_ram + "CalculatedAmount", "0.00"));
        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.False(report.IsComplete);
        Assert.Equal([ImportEffect.Omitted, ImportEffect.Unassessed], report.Findings.Select(f => f.Effect));
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal(ConversionStatus.Incomplete, conversion.Status);
        Assert.True(conversion.HasChanges);
    }

    [Fact]
    public void An_extended_line_exemption_reason_is_kept_and_a_trimmed_code_is_reported()
    {
        var xml = ExemptInvoice(InvoiceProfiles.Extended);
        AddLineReason(xml, "Line reason", "VATEX-EU-132-1I");
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Line reason", report.Invoice.Lines[1].VatExemptionReason);
        Assert.Equal("VATEX-EU-132-1I", report.Invoice.Lines[1].VatExemptionReasonCode);
        Assert.Empty(report.Findings);

        LineTax(xml).Element(s_ram + "ExemptionReasonCode")!.Value = " VATEX-EU-132-1I ";
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal(ImportEffect.Changed, finding.Effect);
        Assert.Equal(new InvoiceField("Lines[1].VatExemptionReasonCode", "BT-X-97"), finding.Field);
    }

    [Fact]
    public void The_original_the_rewrite_and_the_ubl_target_validate_after_a_line_reason_is_lost()
    {
        Assert.SkipWhen(TestInputs.Cen is null, "Run just fetch-test-inputs for the CEN rules.");
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
        AddLineReason(xml, "Line reason", null);
        var invoice = CiiReader.Read(Bytes(xml));
        foreach (var bytes in new[] { Bytes(xml), CiiWriter.ToBytes(invoice), UblWriter.ToBytes(invoice) })
        {
            var verdict = validator.Validate(bytes);
            Assert.True(verdict.IsValid, verdict.ToString());
        }
    }

    private static XElement LineTax(XElement xml) =>
        xml.Descendants(s_ram + "SpecifiedLineTradeSettlement").Last().Element(s_ram + "ApplicableTradeTax")!;

    // In schema order: TypeCode, ExemptionReason, CategoryCode, ExemptionReasonCode, RateApplicablePercent.
    private static void AddLineReason(XElement xml, string? text, string? code)
    {
        var tax = LineTax(xml);
        tax.Element(s_ram + "TypeCode")!.AddAfterSelf(text is null ? null : new XElement(s_ram + "ExemptionReason", text));
        tax.Element(s_ram + "CategoryCode")!.AddAfterSelf(code is null ? null : new XElement(s_ram + "ExemptionReasonCode", code));
    }

    // Two exempt lines with the same category and rate, and one VAT breakdown with a reason.
    private static XElement ExemptInvoice(InvoiceProfile profile)
    {
        var model = Raitung.Tests.XRechnungInvoices.Simple();
        var line = model.Lines[0] with { VatCategoryCode = "E", VatRate = 0m };
        var exempt = Calculation.InvoiceCalculator.Calculate(model with
        {
            SpecificationIdentifier = profile.SpecificationIdentifier,
            Lines = [line, line with { Id = "2" }],
        });
        return Parse(CiiWriter.ToBytes(exempt with
        {
            VatBreakdown = [exempt.VatBreakdown[0] with { ExemptionReason = "Header reason" }],
        }));
    }
}
