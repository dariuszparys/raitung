using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string LineTaxSource = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/IncludedSupplyChainTradeLineItem[2]/SpecifiedLineTradeSettlement[1]/ApplicableTradeTax[1]";

    [Theory]
    [InlineData("Line reason", null)]
    [InlineData(null, "VATEX-EU-132-1I")]
    [InlineData("Line reason", "VATEX-EU-132-1I")]
    [InlineData(null, null)]
    public void An_xrechnung_line_exemption_reason_survives_an_unrelated_edit(string? text, string? code)
    {
        foreach (var identifier in new[]
        {
            InvoiceProfiles.XRechnung.SpecificationIdentifier, XRechnungInvoice.ExtensionSpecificationIdentifier, XRechnungInvoice.CvdSpecificationIdentifier,
        })
        {
            // The line can even repeat the header reason (BT-120). It is still a different occurrence.
            foreach (var header in new[] { "Header reason", text ?? "Header reason" })
            {
                var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
                xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value = identifier;
                xml.Descendants(s_ram + "ApplicableHeaderTradeSettlement").Single().Element(s_ram + "ApplicableTradeTax")!
                    .Element(s_ram + "ExemptionReason")!.Value = header;
                AddLineReason(xml, text, code);
                var bytes = Bytes(xml);
                var report = ReadBoth(bytes);
                Assert.True(report.IsComplete);
                Assert.Empty(report.Findings);
                var invoice = report.Invoice;
                Assert.Equal((null, null), (invoice.Lines[0].VatExemptionReason, invoice.Lines[0].VatExemptionReasonCode));
                Assert.Equal((text, code), (invoice.Lines[1].VatExemptionReason, invoice.Lines[1].VatExemptionReasonCode));

                var edited = invoice with { BuyerReference = "Edited" };
                Assert.False(CiiWriter.Preview(edited).HasWriteBlocker);
                xml.Descendants(s_ram + "BuyerReference").Single().Value = "Edited";
                Assert.Equal(Raitung.Tests.XmlCanonical.Lines(Bytes(xml)), Raitung.Tests.XmlCanonical.Lines(CiiWriter.ToBytes(edited)));

                // A recalculation keeps the one VAT breakdown and its own reason.
                Assert.Empty(InvoiceComparer.Compare(edited, InvoiceCalculator.Calculate(edited)));
            }
        }
    }

    [Fact]
    public void Adjacent_lines_of_a_credit_note_keep_distinct_exemption_reasons()
    {
        var invoice = CiiReader.Read(Bytes(ExemptInvoice(InvoiceProfiles.XRechnung)));
        var credit = invoice with
        {
            TypeCode = "381",
            Lines =
            [
                invoice.Lines[0] with { VatExemptionReason = "Medical care", VatExemptionReasonCode = "VATEX-EU-132-1C" },
                invoice.Lines[1] with { VatExemptionReason = "Education", VatExemptionReasonCode = "VATEX-EU-132-1I" },
                invoice.Lines[1] with { Id = "3" },
            ],
        };
        var calculated = InvoiceCalculator.Calculate(credit);
        Assert.Equal("Header reason", Assert.Single(calculated.VatBreakdown).ExemptionReason);
        var report = ReadBoth(CiiWriter.ToBytes(calculated));
        Assert.Empty(report.Findings);
        Assert.Empty(InvoiceComparer.Compare(calculated, report.Invoice));
        Assert.Equal(["Medical care", "Education", null], report.Invoice.Lines.Select(line => line.VatExemptionReason));

        // The comparison names a changed line reason by its line.
        var changed = calculated with { Lines = [calculated.Lines[0], calculated.Lines[1] with { VatExemptionReason = "Medical care" }, calculated.Lines[2]] };
        Assert.Equal(new InvoiceField("Lines[1].VatExemptionReason", "BT-X-96"), Assert.Single(InvoiceComparer.Compare(calculated, changed)).Before);
    }

    [Fact]
    public void A_line_exemption_reason_blocks_the_conversion_to_ubl_until_the_caller_removes_it()
    {
        var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
        AddLineReason(xml, "Line reason", "VATEX-EU-132-1I");
        var bytes = Bytes(xml);
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal((ConversionStatus.Blocked, ConversionFailure.Write), (conversion.Status, conversion.Failure));
        Assert.Empty(conversion.Import!.Findings);
        Assert.Equal(
            [new InvoiceField("Lines[1].VatExemptionReason", "BT-X-96"), new InvoiceField("Lines[1].VatExemptionReasonCode", "BT-X-97")],
            conversion.Export!.Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field));
        Assert.DoesNotContain("Line reason", conversion.Export.Findings.ToString(), StringComparison.Ordinal);

        var invoice = CiiReader.Read(bytes);
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice));
        var plain = invoice with { Lines = [invoice.Lines[0], invoice.Lines[1] with { VatExemptionReason = null, VatExemptionReasonCode = null }] };
        Assert.Empty(InvoiceComparer.Compare(plain, UblReader.Read(UblWriter.ToBytes(plain))));

        // Empty elements explain nothing, so they are neither a loss nor a reason to block the conversion.
        var empty = ExemptInvoice(InvoiceProfiles.XRechnung);
        AddLineReason(empty, " ", "");
        var blank = InvoiceReader.Open(Bytes(empty)).AssessConversion();
        Assert.Null(blank.Failure);
        Assert.Equal((null, null), (blank.Import!.Invoice.Lines[1].VatExemptionReason, blank.Import.Invoice.Lines[1].VatExemptionReasonCode));
        Assert.Empty(blank.Import.Findings);

        // The Factur-X profile EN 16931 marks both elements as not used.
        var other = invoice with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier };
        Assert.Equal(["BT-X-96", "BT-X-97"], CiiWriter.Preview(other).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field.Term));
        Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(other));
    }

    [Theory]
    [InlineData("Line reason", null)]
    [InlineData(null, "VATEX-EU-132-1I")]
    [InlineData("Line reason", "VATEX-EU-132-1I")]
    [InlineData(null, null)]
    public void A_line_exemption_reason_in_en16931_is_omitted_even_beside_a_header_reason(string? text, string? code)
    {
        var control = ReadBoth(Bytes(ExemptInvoice(InvoiceProfiles.En16931)));
        Assert.Empty(control.Findings);
        Assert.True(control.IsComplete);

        // The line can even repeat the header reason (BT-120). It is still a different occurrence.
        foreach (var header in new[] { "Header reason", text })
        {
            var xml = ExemptInvoice(InvoiceProfiles.En16931);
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
        var xml = ExemptInvoice(InvoiceProfiles.En16931);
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
    public void The_original_and_the_rewrite_with_line_reasons_validate()
    {
        Assert.SkipWhen(TestInputs.Cen is null, "Run just fetch-test-inputs for the CEN rules.");
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        foreach (var (text, code) in new[] { ("Line reason", null), (null, "VATEX-EU-132-1I"), ("Line reason", "VATEX-EU-132-1I") })
        {
            var xml = ExemptInvoice(InvoiceProfiles.XRechnung);
            AddLineReason(xml, text, code);
            foreach (var bytes in new[] { Bytes(xml), CiiWriter.ToBytes(CiiReader.Read(Bytes(xml))) })
            {
                var verdict = validator.Validate(bytes);
                Assert.True(verdict.IsValid, verdict.ToString());
            }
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
