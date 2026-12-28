using System.Reflection;
using System.Text;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Validation.Tests;

/// <summary>
/// The two bundled Factur-X releases side by side: 1.09.2 (ZUGFeRD 2.5) and 1.10 (ZUGFeRD 2.6), which
/// calls without a release use. Both use the same specification identifiers, so only the caller's selection tells them apart. The
/// reference verdicts come from Mustang 2.26.0 (1.09.2) and Mustang 2.27.0 (1.10) through the oracle expectations.
/// </summary>
public sealed class FacturXReleaseTests
{
    private const string En16931 = "Factur-X EN16931";

    private static readonly InvoiceValidator Default = new();
    private static readonly InvoiceValidator Release1092 = new(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });
    private static readonly InvoiceValidator Release110 = new(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V110 });

    /// <summary>
    /// What each release reports for the fixtures of a code or rule that 1.10 changes: the verdict and the rules with
    /// a warning or an error. <c>xsd</c> stands for a schema error, after which no rule runs.
    /// </summary>
    public static TheoryData<string, string, string> Changes => new()
    {
        // Codes that 1.10 adds: an ISO 6523 scheme, the Spanish VAT exemption reasons.
        { "minimum-legal-scheme-0251.xml", "Invalid FX-SCH-A-000410", "Valid" },
        { "basic-wl-exemption-vatex-es.xml", "Invalid FX-SCH-A-000181", "Valid" },
        { "basic-exemption-vatex-es.xml", "Invalid FX-SCH-A-000510", "Valid" },
        { "en16931-global-id-scheme-0249.xml", "Invalid FX-SCH-A-000579", "Valid" },
        { "extended-exemption-vatex-es.xml", "Invalid BR-FXEXT-E-08rev FX-SCH-A-000855", "Valid BR-FXEXT-E-08rev" },

        // Codes that neither release knows.
        { "minimum-legal-scheme-unknown.xml", "Invalid FX-SCH-A-000410", "Invalid FX-SCH-A-000410" },
        { "basic-wl-exemption-code-unknown.xml", "Invalid FX-SCH-A-000181", "Invalid FX-SCH-A-000181" },
        { "en16931-exemption-code-unknown.xml", "Invalid FX-SCH-A-000589", "Invalid FX-SCH-A-000589" },
        { "extended-line-status-code-unknown.xml", "Invalid FX-SCH-A-000334", "Invalid FX-SCH-A-000334" },

        // BR-CO-25 is new in BASIC WL, BASIC and EN 16931, as a warning. For 1.09.2 Raitung adds a warning of its own.
        { "basic-wl-no-payment-terms.xml", "Valid RAITUNG-PAYMENT-TERMS-MISSING", "Valid BR-CO-25" },
        { "basic-no-payment-terms.xml", "Valid RAITUNG-PAYMENT-TERMS-MISSING", "Valid BR-CO-25" },
        { "en16931-no-payment-terms.xml", "Valid RAITUNG-PAYMENT-TERMS-MISSING", "Valid BR-CO-25" },

        // The IGIC rules are renamed from BR-AF to BR-IG.
        { "en16931-igic.xml", "Valid", "Valid" },
        { "en16931-igic-without-seller-tax-id.xml", "Invalid BR-AF-02", "Invalid BR-IG-02" },

        // The 1.10 schema limits a unit code to three characters; in 1.09.2 the code list rejects the value.
        { "basic-unit-code-too-long.xml", "Invalid FX-SCH-A-000534", "Invalid xsd" },

        // EXTENDED can repeat the net price group in 1.10, but only one group may be the applied price.
        { "extended-two-applied-net-prices.xml", "Invalid xsd", "Invalid BR-FXEXT-14" },
    };

    public static TheoryData<string, FacturXRelease> CorporaAndReleases
    {
        get
        {
            var data = new TheoryData<string, FacturXRelease>();
            foreach (var corpus in TestInputs.FacturXReleaseCorpora)
            {
                data.Add(corpus, FacturXRelease.V1092);
                data.Add(corpus, FacturXRelease.V110);
            }

            return data;
        }
    }

    [Fact]
    public void Calls_without_a_release_use_1_10()
    {
        Assert.Equal(FacturXRelease.V110, new InvoiceValidatorOptions().FacturXRelease);
        Assert.Equal(FacturXRelease.V110, Default.Options.FacturXRelease);
        foreach (var file in Directory.GetFiles(TestInputs.CorpusDirectory("cii-facturx-1.10")!, "*.xml"))
        {
            var xml = File.ReadAllBytes(file);
            Assert.Equal(Release110.Validate(xml), Default.Validate(xml));
        }
    }

    [Fact]
    public void An_unknown_release_is_rejected()
    {
        var options = new InvoiceValidatorOptions { FacturXRelease = (FacturXRelease)int.MaxValue };

        Assert.Throws<ArgumentOutOfRangeException>(() => new InvoiceValidator(options));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void Each_release_applies_its_own_codes_and_rules(string file, string with1092, string with110)
    {
        var xml = File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory("cii-facturx-1.10")!, file));

        Assert.Equal(with1092, Summary(Release1092.Validate(xml)));
        Assert.Equal(with110, Summary(Release110.Validate(xml)));
    }

    [Fact]
    public void Every_fixture_of_a_change_has_an_expectation()
    {
        var files = Directory.GetFiles(TestInputs.CorpusDirectory("cii-facturx-1.10")!, "*.xml").Select(Path.GetFileName);

        Assert.Equal(Changes.Select(row => row.Data.Item1).Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(CorporaAndReleases))]
    public void Verdicts_match_the_Mustang_version_of_the_release(string corpus, FacturXRelease release)
    {
        var (validator, mustang, version) = release == FacturXRelease.V110 ? (Release110, "2.27.0", "1.10.0") : (Release1092, "2.26.0", "1.09.2");
        var directory = TestInputs.CorpusDirectory(corpus)!;
        var rows = TestInputs.MustangRows(TestInputs.ExpectationFile(corpus)!, mustang);
        Assert.Equal(Directory.GetFiles(directory, "*.xml").Select(Path.GetFileName).Order(StringComparer.Ordinal), rows.Select(row => row.File).Order(StringComparer.Ordinal));

        var deviations = new List<string>();
        foreach (var row in rows)
        {
            var report = validator.Validate(File.ReadAllBytes(Path.Combine(directory, row.File)));
            var schemaInvalid = report.FormatFindings.Count > 0;
            if (report.Status != (row.Verdict == "valid" ? ValidationStatus.Valid : ValidationStatus.Invalid))
            {
                deviations.Add($"  {row.File}: Mustang {mustang} {row.Verdict}, validator {report}; errors: {string.Join("; ", report.Errors.Take(3))}");
            }

            if (schemaInvalid != (row.Schema == "xsd-invalid"))
            {
                deviations.Add($"  {row.File}: Mustang {mustang} {row.Schema}, validator found {report.FormatFindings.Count} format errors: {string.Join("; ", report.FormatFindings)}");
            }

            if (report.SpecificationIdentifier != row.Profile)
            {
                deviations.Add($"  {row.File}: Mustang {mustang} profile '{row.Profile}', validator '{report.SpecificationIdentifier}'");
            }

            // The report names the release that was applied, also when the schema error stopped the rules.
            var ruleSet = Assert.Single(report.RuleSets);
            Assert.Equal(version, ruleSet.Version);
            Assert.Equal(schemaInvalid ? RuleSetState.Skipped : RuleSetState.Completed, ruleSet.State);
        }

        Assert.True(deviations.Count == 0, $"{corpus}: {deviations.Count} deviations from Mustang {mustang}:{Environment.NewLine}{string.Join(Environment.NewLine, deviations)}");
    }

    [Fact]
    public void All_generated_EXTENDED_pricing_invoices_are_valid_in_1_10()
    {
        foreach (var (name, create) in TestInvoices.Pricing)
        {
            var xml = CiiWriter.ToBytes(create(), FacturXRelease.V110);
            var report = Release110.Validate(xml);
            Assert.True(report.Status == ValidationStatus.Valid, $"{name}: {string.Join(", ", report.Errors)}");
            Assert.Equal(name == "price-both-releases" ? ValidationStatus.Valid : ValidationStatus.Invalid, Release1092.Validate(xml).Status);
        }
    }

    [Fact]
    public void The_fixtures_cover_every_profile_with_a_valid_and_an_invalid_1_10_invoice()
    {
        var verdicts = TestInputs.FacturXReleaseCorpora
            .SelectMany(corpus => TestInputs.MustangRows(TestInputs.ExpectationFile(corpus)!, "2.27.0"))
            .Select(row => (InvoiceProfiles.Find(row.Profile)!.Name, row.Verdict))
            .ToHashSet();

        foreach (var profile in InvoiceProfiles.All.Where(p => p != InvoiceProfiles.XRechnung))
        {
            Assert.Contains((profile.Name, "valid"), verdicts);
            Assert.Contains((profile.Name, "invalid"), verdicts);
        }
    }

    [Fact]
    public void A_report_names_the_release_that_was_applied()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());

        Assert.Equal([new RuleSetResult(En16931, "1.09.2", RuleSetState.Completed)], Release1092.Validate(xml).RuleSets);
        Assert.Equal([new RuleSetResult(En16931, "1.10.0", RuleSetState.Completed)], Release110.Validate(xml).RuleSets);
        Assert.Same(ValidationScenarios.FacturXEn16931, Release110.Validate(xml).Scenario);
    }

    [Fact]
    public void A_schema_error_of_the_selected_release_stops_the_validation()
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Simple()))
            .Replace("</rsm:ExchangedDocument>", "<ram:Bogus/></rsm:ExchangedDocument>", StringComparison.Ordinal);

        var report = Release110.Validate(Encoding.UTF8.GetBytes(text));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.NotEmpty(report.FormatFindings);
        Assert.Empty(report.BusinessRuleFindings);
        Assert.Equal([new RuleSetResult(En16931, "1.10.0", RuleSetState.Skipped)], report.RuleSets);
    }

    [Theory]
    [InlineData("cii-generated")]
    [InlineData("ubl-generated")]
    [InlineData("ubl-testdata")]
    public void The_release_changes_no_other_scenario(string corpus)
    {
        var kosit = new InvoiceValidator(new InvoiceValidatorOptions { Scenarios = ValidationScenarios.KoSit });
        var kosit110 = new InvoiceValidator(kosit.Options with { FacturXRelease = FacturXRelease.V110 });
        var other = 0;
        foreach (var file in Directory.GetFiles(TestInputs.CorpusDirectory(corpus)!, "*.xml"))
        {
            var xml = File.ReadAllBytes(file);
            Assert.Equal(kosit.Validate(xml), kosit110.Validate(xml));

            var report = Default.Validate(xml);
            if (report.Scenario is null || !report.Scenario.Name.StartsWith("Factur-X ", StringComparison.Ordinal))
            {
                Assert.Equal(report, Release110.Validate(xml));
                other++;
            }
        }

        Assert.True(other > 0, $"{corpus} holds no document outside the Factur-X scenarios.");
    }

    [Fact]
    public void The_bundled_1_10_files_are_the_files_of_the_pinned_Mustang_jar()
    {
        var release = Path.Combine(TestInputs.RepositoryRoot, ".tools", "rules", "factur-x-1.10");
        Assert.SkipUnless(Directory.Exists(release), "Run just fetch-test-inputs for the Factur-X 1.10 schemas and rules of Mustang-CLI 2.27.0.");

        var compared = Compare(typeof(CiiSchemaValidator).Assembly, "Raitung/Schemas/FacturX-1.10/", Path.Combine(release, "schema"))
            + Compare(typeof(InvoiceValidator).Assembly, "Raitung.Validation/Rules/ferd-1.10/", Path.Combine(release, "schematron"));

        // Four schema files and two rule files for each of the five profiles.
        Assert.Equal(30, compared);

        static int Compare(Assembly assembly, string prefix, string directory)
        {
            var embedded = assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
            var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
                .Where(file => Path.GetFileName(file) != ".sha256")
                .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToList();
            Assert.Equal(files, embedded.Select(name => name[prefix.Length..]));
            foreach (var name in embedded)
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                Assert.True(buffer.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory, name[prefix.Length..]))), $"{name} differs from the file in {directory}.");
            }

            return embedded.Count;
        }
    }

    /// <summary>The verdict, then the rules with a warning or an error in document order, or <c>xsd</c> for schema errors.</summary>
    private static string Summary(InvoiceValidationReport report)
    {
        var rules = report.FormatFindings.Count > 0
            ? ["xsd"]
            : report.Findings.Where(f => f.Severity != IssueSeverity.Information).Select(f => f.RuleId ?? "(no id)").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return string.Join(' ', [report.Status.ToString(), .. rules]);
    }
}
