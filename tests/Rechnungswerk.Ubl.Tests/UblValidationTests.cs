using Rechnungswerk.Cii;
using Rechnungswerk.Tests;
using Rechnungswerk.Validation;
using Rechnungswerk.Validation.Tests;
using Rechnungswerk.XRechnung;

namespace Rechnungswerk.Ubl.Tests;

/// <summary>
/// Every written UBL document against the bundled UBL 2.1 XSD, and, with the CEN rules, every written UBL document
/// and every written XRechnung CII document against the rules of its KoSIT scenario.
/// </summary>
public sealed class UblValidationTests
{
    private static readonly InvoiceValidator s_formatOnly = new(new InvoiceValidatorOptions { Scenarios = ValidationScenarios.KoSit });

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_is_valid_against_the_ubl_xsd(string name)
    {
        var invoice = UblSamples.All[name]();

        var report = s_formatOnly.Validate(UblWriter.ToBytes(invoice));

        Assert.Empty(report.FormatFindings);
        Assert.Equal(UblDocumentTypes.IsCreditNote(invoice.TypeCode) ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice, report.Syntax);
        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_is_valid_with_the_cen_rules(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var report = Validator().Validate(UblWriter.ToBytes(invoice));

        Assert.True(report.IsValid, report.ToString());
        Assert.Empty(report.Errors);
        Assert.Equal(ExpectedScenario(invoice, ubl: true), report.Scenario);
    }

    [Theory]
    [MemberData(nameof(UblSamples.XRechnungNames), MemberType = typeof(UblSamples))]
    public void Written_xrechnung_cii_is_valid_with_the_cen_rules(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var report = Validator().Validate(CiiWriter.ToBytes(invoice));

        Assert.True(report.IsValid, report.ToString());
        Assert.Empty(report.Errors);
        Assert.Equal(ValidationScenarios.XRechnungCii, report.Scenario);
    }

    [Theory]
    [MemberData(nameof(UblSamples.XRechnungNames), MemberType = typeof(UblSamples))]
    public void Xrechnung_samples_have_no_xrechnung_issues_and_no_warnings(string name)
    {
        var invoice = UblSamples.All[name]();
        Assert.Empty(XRechnungInvoice.Check(invoice));
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        foreach (var xml in new[] { UblWriter.ToBytes(invoice), CiiWriter.ToBytes(invoice) })
        {
            var report = Validator().Validate(xml);
            Assert.True(report.IsValid, report.ToString());
            Assert.DoesNotContain(report.Findings, finding => finding.Severity == IssueSeverity.Warning);
        }
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Cii_and_ubl_of_the_same_model_get_the_same_verdict(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var cii = Validator().Validate(CiiWriter.ToBytes(invoice));
        var ubl = Validator().Validate(UblWriter.ToBytes(invoice));

        Assert.Equal(cii.Status, ubl.Status);
        Assert.Equal(ExpectedScenario(invoice, ubl: false), cii.Scenario);
    }

    private static InvoiceValidator Validator() =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    private static ValidationScenario ExpectedScenario(Invoice invoice, bool ubl)
    {
        var xrechnung = XRechnungInvoice.IsXRechnung(invoice.SpecificationIdentifier);
        var creditNote = UblDocumentTypes.IsCreditNote(invoice.TypeCode);
        return (ubl, xrechnung, creditNote) switch
        {
            (false, true, _) => ValidationScenarios.XRechnungCii,
            (false, false, _) => ValidationScenarios.En16931Cii,
            (true, true, true) => ValidationScenarios.XRechnungUblCreditNote,
            (true, true, false) => ValidationScenarios.XRechnungUblInvoice,
            (true, false, true) => ValidationScenarios.En16931UblCreditNote,
            (true, false, false) => ValidationScenarios.En16931UblInvoice,
        };
    }
}
