namespace Rechnungswerk.Schematron.Tests;

/// <summary>
/// The number, comparison and function semantics, expression by expression, against results Saxon-HE 12.8 produced
/// (spike/schematron/oracle/xpath-oracle.sh). None of the expected values is written by hand.
/// </summary>
public sealed class NumericsTests
{
    [Theory]
    [InlineData("cases.txt", "context.xml", "expected-saxon.txt")]
    [InlineData("negative-zero-cases.txt", "negative-zero-context.xml", "negative-zero-expected-saxon.txt")]
    public void Expressions_evaluate_as_in_Saxon(string cases, string context, string expected) =>
        AssertMatchesSaxon(cases, context, expected, schema: null);

    [Fact]
    public void Functions_of_the_XRechnung_rules_evaluate_as_in_Saxon()
    {
        var schema = SchematronSchema.Load(
            SchematronResources.FromDirectory(XPathHarness.TestDataPath("Rules", "xrechnung")),
            "cii/XRechnung-CII-validation.sch");
        AssertMatchesSaxon("functions-cases.txt", "functions-context.xml", "functions-expected-saxon.txt", schema);
    }

    private static void AssertMatchesSaxon(string cases, string context, string expected, SchematronSchema? schema)
    {
        var contextFile = XPathHarness.TestDataPath("Numerics", context);
        var document = XdmDocument.LoadFile(contextFile);
        var namespaces = XPathHarness.RootNamespaces(contextFile);
        var expectations = File.ReadAllLines(XPathHarness.TestDataPath("Numerics", expected))
            .Where(line => line.Length > 0)
            .Select(line => line.Split("\t=>\t"))
            .ToList();
        var expressions = File.ReadAllLines(XPathHarness.TestDataPath("Numerics", cases))
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))
            .ToList();
        Assert.Equal(expressions, expectations.Select(e => e[0]));

        var mismatches = new List<string>();
        foreach (var parts in expectations)
        {
            var actual = XPathHarness.Evaluate(parts[0], document, namespaces, schema);
            if (actual != parts[1] && !SameErrorFoundEarlier(actual, parts[1]))
            {
                mismatches.Add($"{parts[0]}{Environment.NewLine}    Saxon:  {parts[1]}{Environment.NewLine}    engine: {actual}");
            }
        }

        Assert.True(mismatches.Count == 0, $"{mismatches.Count} of {expectations.Count} differ from Saxon:{Environment.NewLine}{string.Join(Environment.NewLine, mismatches)}");
    }

    /// <summary>
    /// The oracle evaluated every case dynamically (xsl:evaluate), so Saxon reports errors in literal regular expressions
    /// and unknown function arities at run time. The engine finds them when it compiles the expression, which turns them
    /// into load errors of the rule file; the error is the same. A call with the wrong number of arguments is XTDE3160
    /// under xsl:evaluate and XPST0017 when compiled.
    /// </summary>
    private static bool SameErrorFoundEarlier(string actual, string expected)
    {
        if (!actual.StartsWith("STATIC ", StringComparison.Ordinal) || !expected.StartsWith("ERROR ", StringComparison.Ordinal))
        {
            return false;
        }

        var actualCode = actual.Split(' ')[1];
        var expectedCode = expected.Split(' ')[1];
        return actualCode == expectedCode || (actualCode, expectedCode) == ("XPST0017", "XTDE3160");
    }
}
