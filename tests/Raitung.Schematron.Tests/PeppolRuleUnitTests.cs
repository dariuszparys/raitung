using System.Xml.Linq;

namespace Raitung.Schematron.Tests;

/// <summary>OpenPeppol tests individual rules on XML fragments, including fragments that fail the UBL schema.</summary>
public sealed class PeppolRuleUnitTests
{
    private static readonly XNamespace Vefa = "http://difi.no/xsd/vefa/validator/1.0";

    [Theory]
    [InlineData("3.0.22", 678)]
    [InlineData("3.1.0", 715)]
    public void The_engine_matches_the_scoped_assertions_in_the_OpenPeppol_UBL_unit_suite(string version, int expectedCases)
    {
        var release = $"peppol-{version}";
        var upstream = Path.Combine(Oracle.RepositoryRoot, ".tools", "oracle", release);
        Assert.SkipUnless(Directory.Exists(upstream), "Run just fetch-test-inputs for the OpenPeppol unit fixtures.");
        var schema = SchematronSchema.Load(Path.Combine(Oracle.RepositoryRoot, ".tools", "rules", release, "PEPPOL-EN16931-UBL.sch"),
            new SchematronOptions { RecoverMatchErrors = true });
        var mismatches = new List<string>();
        var cases = 0;
        foreach (var directory in Directory.GetDirectories(upstream, "unit-UBL-*").Order(StringComparer.Ordinal))
        {
            foreach (var file in Directory.GetFiles(directory, "*.xml").Order(StringComparer.Ordinal))
            {
                var testSet = XDocument.Load(file).Root!;
                foreach (var test in testSet.Elements(Vefa + "test"))
                {
                    var fragment = test.Elements().Single(e => e.Name.Namespace != Vefa);
                    using var reader = fragment.CreateReader();
                    var result = schema.Validate(XdmDocument.Load(reader));
                    foreach (var expected in test.Element(Vefa + "assert")!.Elements().Where(e => e.Name != Vefa + "description"))
                    {
                        var findings = result.Findings.Where(f => f.Id == expected.Value).ToList();
                        var expectedCount = (int?)expected.Attribute("number");
                        var matches = expected.Name.LocalName switch
                        {
                            "success" => findings.Count == 0,
                            "error" => MatchesFailureCount("fatal"),
                            "warning" => MatchesFailureCount("warning"),
                            _ => throw new InvalidDataException($"Unknown VEFA assertion {expected.Name}."),
                        };
                        if (!matches)
                        {
                            var expectation = expectedCount.HasValue ? $"{expectedCount} {expected.Name.LocalName}" : expected.Name.LocalName;
                            mismatches.Add($"{Path.GetFileName(file)}: expected {expectation} for {expected.Value}, got [{string.Join(", ", findings.Select(f => $"{f.Outcome} {f.Flag} {f.ErrorCode}"))}].");
                        }

                        bool MatchesFailureCount(string flag)
                        {
                            var actual = findings.Count(f => f.Outcome == SchematronOutcome.Failed && f.Flag == flag);
                            return expectedCount.HasValue ? actual == expectedCount.Value : actual > 0;
                        }
                    }

                    cases++;
                }
            }
        }

        Assert.Equal(expectedCases, cases);
        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }
}
