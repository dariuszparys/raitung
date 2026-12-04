using System.Xml.Linq;

namespace Rechnungswerk.Validation.Tests;

/// <summary>
/// The pinned KoSIT scenarios against the configuration they were taken from (scenarios.xml of the KoSIT validator
/// configuration for XRechnung 3.0.2, 2026-08-31, fetched by eng/oracle/fetch-oracles.sh): names, order, match
/// expressions, schemas, rule sets and custom levels. Skipped when the configuration is not fetched.
/// </summary>
public sealed class ScenarioTableTests
{
    private static readonly XNamespace S = "http://www.xoev.de/de/validator/framework/1/scenarios";

    private static readonly Dictionary<string, string> Schemas = new(StringComparer.Ordinal)
    {
        ["CrossIndustryInvoice_100pD16B.xsd"] = "UN/CEFACT CII D16B XSD",
        ["UBL-Invoice-2.1.xsd"] = "OASIS UBL 2.1 Invoice XSD",
        ["UBL-CreditNote-2.1.xsd"] = "OASIS UBL 2.1 CreditNote XSD",
    };

    private static readonly Dictionary<string, string> RuleSets = new(StringComparer.Ordinal)
    {
        ["EN16931-CII-validation.xsl"] = "CEN EN 16931 CII",
        ["EN16931-UBL-validation.xsl"] = "CEN EN 16931 UBL",
        ["XRechnung-CII-validation.xsl"] = "XRechnung CII",
        ["XRechnung-UBL-validation.xsl"] = "XRechnung UBL",
    };

    [Fact]
    public void The_KoSIT_scenarios_are_those_of_the_configuration()
    {
        Assert.SkipUnless(File.Exists(TestInputs.KositScenarios), $"The KoSIT configuration is not in {TestInputs.KositScenarios}; run eng/oracle/fetch-oracles.sh (just fetch-oracles).");

        var configured = XDocument.Load(TestInputs.KositScenarios).Root!.Elements(S + "scenario").ToList();
        Assert.Equal(configured.Count, ValidationScenarios.KoSit.Count);
        for (var i = 0; i < configured.Count; i++)
        {
            var expected = configured[i];
            var actual = ValidationScenarios.KoSit[i];
            Assert.Equal(expected.Element(S + "name")!.Value, actual.Name);
            Assert.Equal(WithoutSpace(expected.Element(S + "match")!.Value), WithoutSpace(actual.Match));
            Assert.Equal(Schemas[FileName(expected.Element(S + "validateWithXmlSchema")!)], actual.Schema);
            Assert.Equal(
                expected.Elements(S + "validateWithSchematron").Select(e => RuleSets[FileName(e)]).ToList(),
                actual.RuleSets.ToList());

            var levels = expected.Element(S + "createReport")!.Elements(S + "customLevel")
                .SelectMany(e => e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Select(rule => (Rule: rule, Level: e.Attribute("level")!.Value)))
                .ToDictionary(x => x.Rule, x => x.Level, StringComparer.Ordinal);
            Assert.Equal(
                levels.OrderBy(x => x.Key, StringComparer.Ordinal),
                actual.CustomLevels.ToDictionary(x => x.Key, x => x.Value.ToString().ToLowerInvariant(), StringComparer.Ordinal).OrderBy(x => x.Key, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Every_identifier_selects_one_scenario_of_each_list()
    {
        foreach (var list in new[] { ValidationScenarios.Default, ValidationScenarios.KoSit })
        {
            var keys = list.SelectMany(s => s.SpecificationIdentifiers.Select(id => (s.Syntax, id))).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }

        Assert.DoesNotContain(ValidationScenarios.En16931Cii, ValidationScenarios.Default);
        Assert.Contains(ValidationScenarios.FacturXEn16931, ValidationScenarios.Default);
    }

    private static string FileName(XElement validation) => Path.GetFileName(validation.Element(S + "resource")!.Element(S + "location")!.Value.Trim());

    private static string WithoutSpace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
