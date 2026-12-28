using Raitung.Cii;
using Raitung.Tests;
using static Raitung.Validation.Tests.InvoiceValidatorTests;

namespace Raitung.Validation.Tests;

public sealed class PeppolBillingRulesTests
{
    private static readonly string RulesDirectory = Path.Combine(TestInputs.RepositoryRoot, ".tools", "rules");
    private const string CenFile = "CEN-EN16931-UBL.sch";
    private const string PeppolFile = "PEPPOL-EN16931-UBL.sch";

    [Theory]
    [InlineData(PeppolBillingRelease.V3022, true, CenFile)]
    [InlineData(PeppolBillingRelease.V3022, false, PeppolFile)]
    [InlineData(PeppolBillingRelease.V310, true, CenFile)]
    [InlineData(PeppolBillingRelease.V310, false, PeppolFile)]
    public void A_rule_file_with_a_different_fingerprint_is_rejected_before_compilation(PeppolBillingRelease release, bool cen, string file)
    {
        using var changed = new MemoryStream("<wrong-release/>"u8.ToArray());
        var error = Assert.Throws<InvalidDataException>(() =>
            PeppolBillingRules.FromSchematron(cen ? changed : null, cen ? null : changed, release));
        Assert.Contains(file, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PeppolBillingRelease.V3022, PeppolFile)]
    [InlineData(PeppolBillingRelease.V310, CenFile)]
    public void Releases_cannot_be_mixed(PeppolBillingRelease release, string unexpectedFile)
    {
        var oldCen = Path.Combine(RulesDirectory, "peppol-3.0.22", CenFile);
        var newPeppol = Path.Combine(RulesDirectory, "peppol-3.1.0", PeppolFile);
        Assert.SkipUnless(File.Exists(oldCen) && File.Exists(newPeppol), "Run just fetch-peppol-rules for 3.0.22 and 3.1.0.");
        using var cen = File.OpenRead(oldCen);
        using var peppol = File.OpenRead(newPeppol);
        var error = Assert.Throws<InvalidDataException>(() => PeppolBillingRules.FromSchematron(cen, peppol, release));
        Assert.Contains(unexpectedFile, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_release_is_rejected()
    {
        using var stream = new MemoryStream();
        Assert.Throws<ArgumentOutOfRangeException>("release", () =>
            PeppolBillingRules.FromSchematron(stream, null, (PeppolBillingRelease)int.MaxValue));
    }

    [Fact]
    public void The_directory_overload_without_a_release_selects_3_1_0()
    {
        var directory = Path.Combine(RulesDirectory, "peppol-3.1.0");
        Assert.SkipUnless(File.Exists(Path.Combine(directory, CenFile)) && File.Exists(Path.Combine(directory, PeppolFile)),
            "Run just fetch-peppol-rules.");
        var xml = UblTestData("01-valid.xml");
        var unselected = Validator(PeppolBillingRules.FromDirectory(directory)).Validate(xml);
        var selected = Validator(PeppolBillingRules.FromDirectory(directory, PeppolBillingRelease.V310)).Validate(xml);

        Assert.Equal(unselected, selected);
        Assert.Equal(
            [
                new RuleSetResult("CEN EN 16931 UBL", "1.3.17", RuleSetState.Completed),
                new RuleSetResult("Peppol BIS Billing UBL", "3.1.0", RuleSetState.Completed),
            ], selected.RuleSets);
        Assert.Equal("3.1.0", PeppolBillingRules.TestedVersion);
    }

    [Fact]
    public void Files_of_3_0_22_need_the_release()
    {
        var directory = Path.Combine(RulesDirectory, "peppol-3.0.22");
        Assert.SkipUnless(File.Exists(Path.Combine(directory, CenFile)) && File.Exists(Path.Combine(directory, PeppolFile)),
            "Run just fetch-peppol-rules 3.0.22.");

        Assert.Throws<InvalidDataException>(() => PeppolBillingRules.FromDirectory(directory));
        var report = Validator(PeppolBillingRules.FromDirectory(directory, PeppolBillingRelease.V3022)).Validate(UblTestData("01-valid.xml"));
        Assert.Equal(["1.3.16", "3.0.22"], report.RuleSets.Select(rules => rules.Version));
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
    [InlineData(PeppolBillingRelease.V3022, "3.0.22", true, "1.3.16")]
    [InlineData(PeppolBillingRelease.V3022, "3.0.22", false, "3.0.22")]
    [InlineData(PeppolBillingRelease.V310, "3.1.0", true, "1.3.17")]
    [InlineData(PeppolBillingRelease.V310, "3.1.0", false, "3.1.0")]
    public void Each_supplied_layer_runs_even_when_the_other_is_missing(
        PeppolBillingRelease release, string version, bool supplyCen, string layerVersion)
    {
        var path = Path.Combine(RulesDirectory, "peppol-" + version, supplyCen ? CenFile : PeppolFile);
        Assert.SkipUnless(File.Exists(path), $"Run just fetch-peppol-rules {version}.");
        using var stream = File.OpenRead(path);
        var rules = PeppolBillingRules.FromSchematron(supplyCen ? stream : null, supplyCen ? null : stream, release);
        // This XRechnung passes CEN but fails the Peppol specification identifier rule.
        var report = Validator(rules).Validate(UblTestData("01-valid.xml"));

        var supplied = report.RuleSets[supplyCen ? 0 : 1];
        Assert.Equal(RuleSetState.Completed, supplied.State);
        Assert.Equal(layerVersion, supplied.Version);
        var missing = report.RuleSets[supplyCen ? 1 : 0];
        Assert.Equal(RuleSetState.NotSupplied, missing.State);
        Assert.Null(missing.Version);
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
