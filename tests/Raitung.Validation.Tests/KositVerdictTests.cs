namespace Raitung.Validation.Tests;

/// <summary>
/// The validator with the KoSIT scenarios against the KoSIT validator 1.6.3 itself: for every document of every
/// corpus the same verdict, the same scenario and the same schema verdict as recorded in the oracle expectations
/// (rule set <c>kosit</c>). Needs the CEN rules; skipped without them.
/// </summary>
public sealed class KositVerdictTests
{
    public static TheoryData<string> CorpusNames => new(TestInputs.Corpora);

    [Theory]
    [MemberData(nameof(CorpusNames))]
    public void Verdicts_match_the_KoSIT_validator(string corpus)
    {
        var directory = TestInputs.CorpusDirectory(corpus);
        var expectations = TestInputs.ExpectationFile(corpus);
        Assert.SkipWhen(directory is null, $"The corpus {corpus} is not available; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");
        Assert.SkipWhen(expectations is null, $"The oracle expectations for {corpus} are not checked in (they name EUPL-1.2 files); generate them in .tools/oracle/expected with just fetch-oracles and just oracle-refresh {corpus} (Docker).");
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        var rows = TestInputs.KositRows(expectations!);
        var files = Directory.GetFiles(directory!, "*.xml", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(files.Count, rows.Count);

        var deviations = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var decidedByCustomLevels = new List<string>();
        foreach (var row in rows)
        {
            Assert.Contains(row.File, files);
            var xml = File.ReadAllBytes(Path.Combine(directory!, row.File));
            var report = validator.Validate(xml);
            var explained = validator.ValidateWithExplanations(xml);
            Assert.Equal(report, explained.Report);
            Assert.Equal(report.Findings, explained.Findings.Select(item => item.Finding));
            counts[row.Verdict] = counts.GetValueOrDefault(row.Verdict) + 1;

            var expected = Expected(row.Verdict);
            if (report.Status != expected.Status || report.NotCheckableReason != expected.Reason)
            {
                deviations.Add($"  {row.File}: KoSIT {row.Verdict}, validator {report}; errors: {string.Join("; ", report.Errors.Take(3))}");
            }

            if ((report.Scenario?.Name ?? string.Empty) != row.Scenario)
            {
                deviations.Add($"  {row.File}: KoSIT scenario '{row.Scenario}', validator '{report.Scenario?.Name}'");
            }

            if (row.Schema.Length > 0 && (report.FormatFindings.Count > 0) != (row.Schema == "xsd-invalid"))
            {
                deviations.Add($"  {row.File}: KoSIT {row.Schema}, validator found {report.FormatFindings.Count} format errors: {string.Join("; ", report.FormatFindings)}");
            }

            // Would the verdict differ if the custom levels did not exist?
            if (report.Status is ValidationStatus.Valid or ValidationStatus.Invalid && report.FormatFindings.Count == 0
                && report.BusinessRuleFindings.Any(f => f.Source != AdditionalChecks.Source && InvoiceValidator.Level(f.Flag, null) == IssueSeverity.Error) != (report.Status == ValidationStatus.Invalid))
            {
                decidedByCustomLevels.Add(row.File);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{corpus}: {rows.Count} documents, {string.Join(", ", counts.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value}"))}; "
            + $"{deviations.Count} deviations; verdict decided by custom levels: {decidedByCustomLevels.Count} ({string.Join(", ", decidedByCustomLevels)})");
        Assert.True(deviations.Count == 0, $"{corpus}: {deviations.Count} deviations from the KoSIT validator:{Environment.NewLine}{string.Join(Environment.NewLine, deviations)}");
    }

    /// <summary>
    /// What the library writes, the KoSIT validator accepts: the EN 16931 and XRechnung samples written as CII and as
    /// UBL (corpora kept current by GeneratedCorpusTests in Raitung.Ubl.Tests). Needs no CEN rules.
    /// </summary>
    [Theory]
    [InlineData("cii-generated", 9)]
    [InlineData("ubl-generated", 9)]
    public void The_KoSIT_validator_accepts_every_generated_document(string corpus, int count)
    {
        var rows = TestInputs.KositRows(TestInputs.ExpectationFile(corpus)!);

        Assert.Equal(count, rows.Count);
        Assert.All(rows, row => Assert.True(row.Verdict == "accept" && row.Schema == "xsd-valid", $"{row.File}: {row.Verdict}, {row.Schema}"));
        Assert.Equal(3, rows.Count(row => row.Scenario.StartsWith("EN16931 XRechnung (", StringComparison.Ordinal)));
    }

    private static (ValidationStatus Status, NotCheckableReason? Reason) Expected(string verdict) => verdict switch
    {
        "accept" => (ValidationStatus.Valid, null),
        "reject" => (ValidationStatus.Invalid, null),
        "error" => (ValidationStatus.NotCheckable, NotCheckableReason.RuleErrors),
        "no-scenario" => (ValidationStatus.NotCheckable, NotCheckableReason.NoScenario),
        _ => throw new InvalidOperationException($"Unknown KoSIT verdict {verdict}."),
    };
}
