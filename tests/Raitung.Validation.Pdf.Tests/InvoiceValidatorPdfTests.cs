using System.Text;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Validation.Pdf.Tests;

/// <summary>Validation of the invoice embedded in a hybrid PDF, with the embedded rules only (no CEN rules needed).</summary>
public sealed class InvoiceValidatorPdfTests
{
    private static readonly InvoiceValidator Validator = new();

    public static TheoryData<string> CarrierNames => CarrierFactory.AcceptedNames;

    [Theory]
    [MemberData(nameof(CarrierNames))]
    public void Hybrid_invoices_are_valid(string carrier)
    {
        var invoices = TestInvoices.Generated.Values.ToList();
        var index = CarrierFactory.Accepted.ToList().FindIndex(c => c.Name == carrier);
        var pdf = HybridPdf.Create(CarrierFactory.Get(carrier).Create(), invoices[index % invoices.Count]());

        var report = Validator.ValidatePdf(pdf);

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal("factur-x.xml", report.AttachmentName);
        Assert.Same(ValidationScenarios.FacturXEn16931, report.Scenario);
    }

    [Fact]
    public void A_pdf_without_an_invoice_is_a_format_error()
    {
        var report = Validator.ValidatePdf(CarrierFactory.Simple());

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        var finding = Assert.Single(report.FormatFindings);
        Assert.Contains("no invoice attachment", finding.Message, StringComparison.Ordinal);
        Assert.Null(report.Scenario);
    }

    [Fact]
    public void Bytes_that_are_no_pdf_are_a_format_error()
    {
        var report = Validator.ValidatePdf(Encoding.ASCII.GetBytes("not a PDF"));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Single(report.FormatFindings);
    }

    [Fact]
    public void The_report_for_a_pdf_without_an_invoice_is_exactly_one_format_error()
    {
        Assert.Equal(
            FormatFailure("The PDF has no invoice attachment (factur-x.xml, zugferd-invoice.xml, ZUGFeRD-invoice.xml or xrechnung.xml)."),
            Validator.ValidatePdf(CarrierFactory.Simple()));
    }

    [Fact]
    public void The_report_for_an_unreadable_pdf_is_exactly_one_format_error_with_the_reason()
    {
        var bytes = Encoding.ASCII.GetBytes("not a PDF");
        var reason = Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(bytes)).Message;

        Assert.Equal(FormatFailure($"The PDF cannot be read: {reason}"), Validator.ValidatePdf(bytes));
    }

    [Fact]
    public void The_selected_Factur_X_release_applies_to_the_embedded_invoice()
    {
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Simple());
        var release1092 = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });

        Assert.Equal([new RuleSetResult("Factur-X EN16931", "1.10.0", RuleSetState.Completed)], Validator.ValidatePdf(pdf).RuleSets);
        var report = release1092.ValidatePdf(pdf);
        Assert.True(report.IsValid, Describe(report));
        Assert.Equal([new RuleSetResult("Factur-X EN16931", "1.09.2", RuleSetState.Completed)], report.RuleSets);
        Assert.Equal(report, release1092.ValidatePdfWithXmp(pdf).Report);
    }

    [Fact]
    public void Streams_give_the_same_report()
    {
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Simple());

        Assert.Equal(Validator.ValidatePdf(pdf), Validator.ValidatePdf(new MemoryStream(pdf)));
    }

    [Fact]
    public void A_null_validator_is_rejected()
    {
        InvoiceValidator validator = null!;

        Assert.Equal("validator", Assert.Throws<ArgumentNullException>(() => validator.ValidatePdf(CarrierFactory.Simple())).ParamName);
        Assert.Equal("validator", Assert.Throws<ArgumentNullException>(() => validator.ValidatePdf(new MemoryStream())).ParamName);
    }

    [Fact]
    public void A_null_pdf_is_rejected()
    {
        Assert.Equal("pdf", Assert.Throws<ArgumentNullException>(() => Validator.ValidatePdf((byte[])null!)).ParamName);
        Assert.Equal("pdf", Assert.Throws<ArgumentNullException>(() => Validator.ValidatePdf((Stream)null!)).ParamName);
    }

    internal static string Describe(InvoiceValidationReport report) =>
        $"{report}{Environment.NewLine}{string.Join(Environment.NewLine, report.Findings.Concat<object>(report.RuleSets).Concat(report.Notices))}";

    // What InvoiceValidator.ValidatePdf returned for these PDFs before it moved to this package.
    private static InvoiceValidationReport FormatFailure(string message) => new()
    {
        Status = ValidationStatus.Invalid,
        Findings =
        [
            new ValidationFinding
            {
                Kind = IssueKind.Format,
                Severity = IssueSeverity.Error,
                Outcome = FindingOutcome.Failed,
                Message = message,
            },
        ],
    };
}
