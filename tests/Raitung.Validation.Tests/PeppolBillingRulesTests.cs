using Raitung.Cii;
using Raitung.Tests;
using static Raitung.Validation.Tests.InvoiceValidatorTests;

namespace Raitung.Validation.Tests;

public sealed class PeppolBillingRulesTests
{
    private static readonly string RulesDirectory = Path.Combine(TestInputs.RepositoryRoot, ".tools", "rules", "peppol-3.0.22");
    private const string CenFile = "CEN-EN16931-UBL.sch";
    private const string PeppolFile = "PEPPOL-EN16931-UBL.sch";

    [Theory]
    [InlineData(true, CenFile)]
    [InlineData(false, PeppolFile)]
    public void A_rule_file_with_a_different_fingerprint_is_rejected_before_compilation(bool cen, string file)
    {
        using var changed = new MemoryStream("<wrong-release/>"u8.ToArray());
        var error = Assert.Throws<InvalidDataException>(() =>
            PeppolBillingRules.FromSchematron(cen ? changed : null, cen ? null : changed));
        Assert.Contains(file, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_rule_inputs_are_refused()
    {
        Assert.Throws<ArgumentException>(() => PeppolBillingRules.FromSchematron(null, null));
        var empty = Directory.CreateTempSubdirectory("raitung-peppol-");
        try
        {
            Assert.Throws<FileNotFoundException>(() => PeppolBillingRules.FromDirectory(empty.FullName));
        }
        finally
        {
            empty.Delete();
        }
    }

    [Fact]
    public void A_missing_bundle_reports_both_sources_and_the_way_to_supply_them()
    {
        var report = Validator(null).Validate(UblTestData("01-valid.xml"));
        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
        Assert.Equal(
            [new RuleSetResult("CEN EN 16931 UBL", null, RuleSetState.NotSupplied), new RuleSetResult("Peppol BIS Billing UBL", null, RuleSetState.NotSupplied)],
            report.RuleSets);
        Assert.All(report.RuleSets, layer => Assert.Contains(report.Notices, n =>
            n.Contains(layer.Name, StringComparison.Ordinal) && n.Contains(nameof(InvoiceValidatorOptions.PeppolBillingRules), StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_supplied_layer_runs_even_when_the_other_is_missing(bool supplyCen)
    {
        var path = Path.Combine(RulesDirectory, supplyCen ? CenFile : PeppolFile);
        Assert.SkipUnless(File.Exists(path), "Run just fetch-peppol-rules.");
        using var stream = File.OpenRead(path);
        var rules = PeppolBillingRules.FromSchematron(supplyCen ? stream : null, supplyCen ? null : stream);
        // This XRechnung passes CEN but fails the Peppol specification identifier rule.
        var report = Validator(rules).Validate(UblTestData("01-valid.xml"));

        var supplied = report.RuleSets[supplyCen ? 0 : 1];
        Assert.Equal(RuleSetState.Completed, supplied.State);
        Assert.Equal(supplyCen ? "1.3.16" : "3.0.22", supplied.Version);
        Assert.Equal(RuleSetState.NotSupplied, report.RuleSets[supplyCen ? 1 : 0].State);
        if (supplyCen)
        {
            Assert.Equal(ValidationStatus.NotCheckable, report.Status);
            Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
        }
        else
        {
            Assert.Equal(ValidationStatus.Invalid, report.Status);
            Assert.Contains(report.Errors, finding => finding.RuleId == "PEPPOL-EN16931-R004" && finding.Source == supplied.Name);
        }
    }

    [Fact]
    public void Format_errors_stop_validation_and_valid_CII_has_no_Peppol_scenario()
    {
        var validator = Validator(null);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate("<Invoice"u8.ToArray()).Status);
        var xsdInvalid = validator.Validate(UblTestData("14-duplicate-header-total.xml"));
        Assert.Equal(ValidationStatus.Invalid, xsdInvalid.Status);
        Assert.NotEmpty(xsdInvalid.FormatFindings);
        Assert.Equal([RuleSetState.Skipped, RuleSetState.Skipped], xsdInvalid.RuleSets.Select(layer => layer.State));

        var cii = validator.Validate(CiiWriter.ToBytes(TestInvoices.Simple()));
        Assert.Equal(ValidationStatus.NotCheckable, cii.Status);
        Assert.Equal(NotCheckableReason.NoScenario, cii.NotCheckableReason);
        Assert.Empty(cii.RuleSets);
    }

    private static InvoiceValidator Validator(PeppolBillingRules? rules) => new(new InvoiceValidatorOptions
    {
        Scenarios = ValidationScenarios.PeppolBilling,
        PeppolBillingRules = rules,
    });
}
