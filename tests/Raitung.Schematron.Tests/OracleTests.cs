namespace Raitung.Schematron.Tests;

/// <summary>
/// The engine against Saxon: for every corpus and rule set, the same rule IDs, flags and locations as recorded in the
/// oracle expectations. Corpora and rules that are not in the repository (the XRechnung test suite and the EUPL-1.2
/// CEN files) are fetched by eng/fetch-test-inputs.sh and eng/fetch-cen-rules.sh; without them the test is skipped.
/// </summary>
public sealed class OracleTests
{
    public static TheoryData<string, string> Combinations()
    {
        var data = new TheoryData<string, string>();
        foreach (var corpus in Oracle.CiiCorpora)
        {
            foreach (var ruleSet in Oracle.CiiRuleSets)
            {
                data.Add(corpus, ruleSet);
            }
        }

        foreach (var corpus in Oracle.UblCorpora)
        {
            foreach (var ruleSet in Oracle.UblRuleSets)
            {
                data.Add(corpus, ruleSet);
            }
        }

        foreach (var corpus in Oracle.FacturXReleaseCorpora)
        {
            foreach (var ruleSet in Oracle.FacturXRuleSets.Concat(Oracle.FacturX110RuleSets))
            {
                data.Add(corpus, ruleSet);
            }
        }

        foreach (var corpus in Oracle.FacturX110Corpora)
        {
            foreach (var ruleSet in Oracle.FacturX110RuleSets)
            {
                data.Add(corpus, ruleSet);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Findings_match_Saxon(string corpus, string ruleSet)
    {
        var directory = Oracle.CorpusDirectory(corpus);
        var expectationFile = Oracle.ExpectationFile(corpus);
        if (directory is null)
        {
            Assert.Skip($"The corpus {corpus} is not available; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");
        }

        if (expectationFile is null)
        {
            Assert.Skip($"The oracle expectations for {corpus} are not checked in (they name EUPL-1.2 files); generate them in .tools/oracle/expected with just fetch-oracles and just oracle-refresh {corpus} (Docker).");
        }

        var schema = Oracle.RuleSet(ruleSet);
        if (schema is null)
        {
            Assert.Skip(Oracle.CenMissingMessage);
        }

        var expectations = Oracle.ReadExpectations(expectationFile);
        var files = Directory.GetFiles(directory, "*.xml", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);
        var deviations = new List<string>();
        var compared = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (!expectations.TryGetValue((name, ruleSet), out var expected))
            {
                deviations.Add($"  {name}: no expectation for {ruleSet}; refresh the oracle (just oracle-refresh)");
                continue;
            }

            compared++;
            var actual = Oracle.Run(schema, XdmDocument.LoadFile(file));
            if (Oracle.Difference(expected, actual) is { } difference)
            {
                deviations.Add($"  {name}: {difference}");
            }
        }

        Assert.True(deviations.Count == 0, $"{corpus} / {ruleSet}: {deviations.Count} of {files.Count} documents deviate from Saxon:{Environment.NewLine}{string.Join(Environment.NewLine, deviations)}");
        Assert.Equal(files.Count, compared);
    }
}
