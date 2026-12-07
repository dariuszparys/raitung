using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using Raitung.Validation.Tests;
using static Raitung.Validation.Pdf.Tests.InvoiceValidatorPdfTests;

namespace Raitung.Validation.Pdf.Tests;

/// <summary>
/// A hybrid invoice under the CEN EN 16931 rules (EUPL-1.2, fetched by eng/fetch-cen-rules.sh). Skipped without the
/// rules.
/// </summary>
public sealed class CenRulesHybridTests
{
    private static InvoiceValidator WithCen(ValueList<ValidationScenario>? scenarios = null) =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = scenarios ?? ValidationScenarios.Default });

    [Fact]
    public void A_hybrid_invoice_is_valid_in_the_KoSIT_EN16931_scenario()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var report = WithCen(ValidationScenarios.KoSit).ValidatePdf(HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Full()));

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal("factur-x.xml", report.AttachmentName);
    }
}
