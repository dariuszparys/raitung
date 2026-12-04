namespace Rechnungswerk.Schematron.Tests;

/// <summary>
/// The CEN rules come as abstract patterns with includes (what the oracle tests load) and as one preprocessed file
/// (what Rechnungswerk.Validation loads): both must give the same findings on every corpus. Needs the CEN rules.
/// </summary>
public sealed class CenSourcesTests
{
    public static TheoryData<string, string> Corpora()
    {
        var data = new TheoryData<string, string>();
        foreach (var corpus in Oracle.CiiCorpora)
        {
            data.Add(corpus, "cii");
        }

        foreach (var corpus in Oracle.UblCorpora)
        {
            data.Add(corpus, "ubl");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Corpora))]
    public void Abstract_and_preprocessed_rules_agree(string corpus, string syntax)
    {
        var directory = Oracle.CorpusDirectory(corpus);
        Assert.SkipWhen(directory is null, $"The corpus {corpus} is not available; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");
        var abstractRules = Oracle.RuleSet("cen-" + syntax);
        Assert.SkipWhen(abstractRules is null, Oracle.CenMissingMessage);

        var preprocessed = SchematronSchema.Load(Path.Combine(Oracle.CenRules, syntax, "schematron", "preprocessed", $"EN16931-{syntax.ToUpperInvariant()}-validation-preprocessed.sch"));
        Assert.Equal(abstractRules.AssertionCount, preprocessed.AssertionCount);

        var deviations = new List<string>();
        foreach (var file in Directory.GetFiles(directory!, "*.xml", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Order(StringComparer.Ordinal))
        {
            var document = XdmDocument.LoadFile(file);
            var expected = Describe(abstractRules.Validate(document));
            var actual = Describe(preprocessed.Validate(document));
            if (!expected.SequenceEqual(actual))
            {
                deviations.Add($"  {Path.GetFileName(file)}: abstract {string.Join(", ", expected.Except(actual).Take(3))}; preprocessed {string.Join(", ", actual.Except(expected).Take(3))}");
            }
        }

        Assert.True(deviations.Count == 0, $"{corpus}: {deviations.Count} documents differ:{Environment.NewLine}{string.Join(Environment.NewLine, deviations)}");
    }

    private static List<string> Describe(SchematronResult result) =>
        result.Findings.Select(f => $"{f.Outcome}|{f.Id}|{f.Flag}|{f.Location}|{f.ErrorCode}|{f.Message}").Order(StringComparer.Ordinal).ToList();
}
