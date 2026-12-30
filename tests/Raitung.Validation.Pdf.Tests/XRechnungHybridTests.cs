using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using Raitung.Validation.Tests;

namespace Raitung.Validation.Pdf.Tests;

/// <summary>
/// An XRechnung in CII embedded in a PDF/A-3 (attachment <c>xrechnung.xml</c>) validates like the XML itself. The
/// conformance gate checks the same PDFs with veraPDF and Mustang (ConformanceExportTests).
/// </summary>
public sealed class XRechnungHybridTests
{
    [Theory]
    [MemberData(nameof(XRechnungInvoices.GeneratedNames), MemberType = typeof(XRechnungInvoices))]
    public void An_xrechnung_hybrid_validates_with_the_cen_rules(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), XRechnungInvoices.Generated[name]());

        var report = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen }).ValidatePdf(pdf);

        Assert.True(report.IsValid, report.ToString());
        Assert.Equal("xrechnung.xml", report.AttachmentName);
        Assert.Same(ValidationScenarios.XRechnungCii, report.Scenario);
        Assert.DoesNotContain(report.Findings, finding => finding.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Contradictory_labels_leave_the_verdict_on_the_xml_unchanged()
    {
        var invoice = TestInvoices.Simple();
        var mislabelled = InvoiceProfiles.En16931 with { FacturXConformanceLevel = "MINIMUM" };
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), invoice, new HybridPdfOptions { Profile = mislabelled });
        var validator = new InvoiceValidator();

        Assert.Equal(PdfMetadataStatus.Contradictory, HybridPdf.CheckMetadata(pdf).Status);
        Assert.Equal(ValidationStatus.Valid, validator.ValidatePdf(pdf).Status);
        Assert.Equal(validator.ValidatePdf(HybridPdf.Create(CarrierFactory.Simple(), invoice)), validator.ValidatePdf(pdf));
    }

    [Fact]
    public void Without_the_cen_rules_an_xrechnung_hybrid_is_not_checkable()
    {
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), XRechnungInvoices.Simple());

        var report = new InvoiceValidator().ValidatePdf(pdf);

        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
        Assert.Equal("xrechnung.xml", report.AttachmentName);
        Assert.Empty(report.FormatFindings);
        Assert.Empty(report.Errors);
    }
}
