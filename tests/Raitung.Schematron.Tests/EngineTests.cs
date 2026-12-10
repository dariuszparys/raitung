using System.Text;

namespace Raitung.Schematron.Tests;

/// <summary>The Schematron features the engine implements, one small schema at a time.</summary>
public sealed class EngineTests
{
    private const string Document = """
        <inv:Invoice xmlns:inv="urn:test:invoice">
          <inv:Id>RE-1</inv:Id>
          <inv:Line no="1"><inv:Amount>10.00</inv:Amount><inv:Code>S</inv:Code></inv:Line>
          <inv:Line no="2"><inv:Amount>20.50</inv:Amount><inv:Code>Z</inv:Code></inv:Line>
          <inv:Line no="3"><inv:Amount>-5</inv:Amount><inv:Code>S</inv:Code></inv:Line>
          <inv:Total>25.50</inv:Total>
        </inv:Invoice>
        """;

    internal static string Schema(string body, string attributes = "") => $"""
        <schema xmlns="http://purl.oclc.org/dsdl/schematron" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:fn="urn:test:functions" queryBinding="xslt2" {attributes}>
          <ns prefix="inv" uri="urn:test:invoice"/>
          <ns prefix="f" uri="urn:test:functions"/>
          {body}
        </schema>
        """;

    internal static SchematronSchema Load(string schema, SchematronResources? resources = null, SchematronOptions? options = null) =>
        SchematronSchema.Load(new MemoryStream(Encoding.UTF8.GetBytes(schema)), resources, "main.sch", options);

    internal static SchematronResult Run(string schema, string document = Document, SchematronResources? resources = null, SchematronOptions? options = null) =>
        Load(schema, resources, options).Validate(XdmDocument.Load(Encoding.UTF8.GetBytes(document)));

    private static List<string> Ids(SchematronResult result) => result.Findings.Select(f => $"{f.Outcome}:{f.Id}").ToList();

    [Fact]
    public void Asserts_fail_and_reports_fire_with_flag_role_location_and_line()
    {
        var result = Run(Schema("""
            <pattern id="p">
              <rule context="inv:Line">
                <assert id="A1" flag="fatal" role="error" test="number(inv:Amount) &gt; 0">Line <value-of select="@no"/> amount <value-of select="inv:Amount"/> is not positive.</assert>
                <report id="R1" flag="warning" test="inv:Code = 'Z'">Line <value-of select="@no"/> is zero rated in <name/>.</report>
              </rule>
            </pattern>
            """));

        Assert.Equal(["Reported:R1", "Failed:A1"], Ids(result));
        var report = result.Findings[0];
        Assert.Equal(("warning", "Line 2 is zero rated in inv:Line."), (report.Flag, report.Message));
        Assert.Equal("/inv:Invoice[1]/inv:Line[2]", report.Location);
        Assert.Equal(4, report.LineNumber);
        var failed = result.Findings[1];
        Assert.Equal(("fatal", "error", "p", "inv:Line"), (failed.Flag, failed.Role, failed.PatternId, failed.RuleContext));
        Assert.Equal("Line 3 amount -5 is not positive.", failed.Message);
        Assert.Equal("number(inv:Amount) > 0", failed.Test);
        Assert.Equal(3, result.FiredRules);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void Each_node_is_handled_by_the_first_matching_rule_of_each_pattern()
    {
        var result = Run(Schema("""
            <pattern>
              <rule context="inv:Line[inv:Code = 'Z']"><report id="first" test="true()"/></rule>
              <rule context="inv:Line"><report id="second" test="true()"/></rule>
            </pattern>
            <pattern>
              <rule context="//inv:Line"><report id="other-pattern" test="@no = '1'"/></rule>
            </pattern>
            """));

        Assert.Equal(["Reported:second", "Reported:first", "Reported:second", "Reported:other-pattern"], Ids(result));
    }

    [Fact]
    public void Format_integer_pads_the_magnitude_and_preserves_input_cardinality_and_type_checks()
    {
        var result = Run(Schema("""
            <pattern><rule context="inv:Invoice">
              <assert id="padded" test="format-integer(inv:Line[2]/@no, '00') = '02'"/>
              <assert id="negative" test="format-integer(-4, '001') = '-004'"/>
              <assert id="large" test="format-integer(123456789012345678901234567890, '00') = '123456789012345678901234567890'"/>
              <assert id="empty" test="format-integer((), '00') = ''"/>
              <assert id="type" test="format-integer('4', '00') = '04'"/>
              <assert id="many" test="format-integer(inv:Line/@no, '00') = '04'"/>
            </rule></pattern>
            """));

        Assert.Equal(["Error:type", "Error:many"], Ids(result));
        Assert.All(result.Findings, finding => Assert.Equal("XPTY0004", finding.ErrorCode));
    }

    [Fact]
    public void Peppol_match_errors_skip_only_the_candidate_and_assertion_errors_still_fire()
    {
        var schema = Schema("""
            <pattern>
              <rule context="item[xs:integer(@n) gt 1] | item[@override]">
                <report id="match" test="true()"/>
                <assert id="value" test="xs:integer(@n) gt 1"/>
              </rule>
            </pattern>
            """);
        const string xml = """<root><item n="bad"/><item n="2"/><item n="bad" override="yes"/></root>""";
        var result = Run(schema, xml, options: new SchematronOptions { RecoverMatchErrors = true });
        Assert.Equal(["Reported:match", "Reported:match", "Error:value"], Ids(result));
        Assert.Equal(["/root[1]/item[2]", "/root[1]/item[3]", "/root[1]/item[3]"], result.Findings.Select(f => f.Location));
        Assert.Equal("FORG0001", result.Findings[2].ErrorCode);
        Assert.Contains("FORG0001", Assert.Single(result.Notices), StringComparison.Ordinal);

        var strict = Run(schema, xml);
        Assert.Null(Assert.Single(strict.Findings).Id);
        Assert.True(strict.HasErrors);
    }

    [Fact]
    public void Rule_contexts_match_attributes_text_and_the_root()
    {
        var result = Run(Schema("""
            <pattern>
              <rule context="/"><report id="root" test="true()"/></rule>
              <rule context="@no[. = '3']"><report id="attribute" test="true()"/></rule>
              <rule context="inv:Id/text()"><report id="text" test=". = 'RE-1'"/></rule>
            </pattern>
            """));

        Assert.Equal(["Reported:root", "Reported:text", "Reported:attribute"], Ids(result));
        Assert.Equal("/inv:Invoice[1]/inv:Line[3]/@no", result.Findings[2].Location);
        Assert.Equal("/", result.Findings[0].Location);
    }

    [Fact]
    public void Variables_are_evaluated_where_they_are_declared()
    {
        var result = Run(Schema("""
            <let name="total" value="sum(//inv:Amount)"/>
            <pattern>
              <let name="limit" value="20"/>
              <rule context="inv:Line">
                <let name="amount" value="xs:decimal(inv:Amount)"/>
                <let name="unused" value="1 div 0"/>
                <assert id="limit" test="$amount le $limit">Line <value-of select="@no"/> exceeds <value-of select="$limit"/>.</assert>
              </rule>
              <rule context="inv:Total">
                <assert id="sum" test=". = $total">Sum <value-of select="$total"/></assert>
              </rule>
            </pattern>
            """));

        // The unused variable would raise FOAR0001: variables are lazy, as in XSLT.
        Assert.Equal(["Failed:limit"], Ids(result));
        Assert.Equal("Line 2 exceeds 20.", result.Findings[0].Message);
    }

    [Fact]
    public void Abstract_patterns_and_rules_are_instantiated()
    {
        var result = Run(Schema("""
            <pattern abstract="true" id="positive">
              <rule abstract="true" id="has-amount">
                <assert id="present" test="exists(inv:Amount)"/>
              </rule>
              <rule context="$item">
                <extends rule="has-amount"/>
                <assert id="$id" test="number($value) &gt; 0">Not positive: <value-of select="$value"/></assert>
              </rule>
            </pattern>
            <pattern is-a="positive" id="lines">
              <param name="item" value="inv:Line"/>
              <param name="value" value="inv:Amount"/>
              <param name="id" value="POS-1"/>
            </pattern>
            """));

        Assert.Equal(["Failed:POS-1"], Ids(result));
        Assert.Equal("Not positive: -5", result.Findings[0].Message);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("template")]
    public void Active_reference_must_select_a_concrete_pattern(string reference)
    {
        var schema = Schema($"""
            <phase id="check"><active pattern="{reference}"/></phase>
            <pattern abstract="true" id="template"><rule context="inv:Line"><assert test="false()">invalid</assert></rule></pattern>
            <pattern id="lines" is-a="template"/>
            """, """defaultPhase="check" """);

        var error = Assert.Throws<SchematronLoadException>(() => Load(schema));
        Assert.Contains(reference, error.Message, StringComparison.Ordinal);
        Assert.Throws<SchematronLoadException>(() => Load(schema, options: new SchematronOptions { Phase = "#ALL" }));
    }

    [Fact]
    public void Phases_select_patterns()
    {
        var schema = Schema(
            """
            <phase id="lines"><active pattern="p-lines"/></phase>
            <phase id="totals"><active pattern="p-total"/></phase>
            <pattern id="p-lines"><rule context="inv:Line"><report id="line" test="true()"/></rule></pattern>
            <pattern id="p-total"><rule context="inv:Total"><report id="total" test="true()"/></rule></pattern>
            """,
            "defaultPhase=\"totals\"");

        Assert.Equal(["Reported:total"], Ids(Run(schema)));
        Assert.Equal(3, Run(schema, options: new SchematronOptions { Phase = "lines" }).Findings.Count);
        Assert.Equal(4, Run(schema, options: new SchematronOptions { Phase = "#ALL" }).Findings.Count);
        Assert.Equal(["lines", "totals"], Load(schema).Phases);
        Assert.Throws<SchematronLoadException>(() => Load(schema, options: new SchematronOptions { Phase = "missing" }));
    }

    [Fact]
    public void Functions_are_typed_recursive_and_limited()
    {
        var result = Run(Schema("""
            <xsl:function name="f:factorial" as="xs:integer">
              <xsl:param name="n" as="xs:integer"/>
              <xsl:sequence select="if ($n le 1) then 1 else $n * f:factorial($n - 1)"/>
            </xsl:function>
            <xsl:function name="f:forever" as="xs:integer">
              <xsl:param name="n" as="xs:integer"/>
              <xsl:variable name="next" select="$n + 1"/>
              <xsl:sequence select="f:forever($next)"/>
            </xsl:function>
            <xsl:function name="f:label" as="xs:string">
              <xsl:param name="code"/>
              <xsl:choose>
                <xsl:when test="$code = 'S'"><xsl:sequence select="'standard'"/></xsl:when>
                <xsl:otherwise><xsl:sequence select="'other'"/></xsl:otherwise>
              </xsl:choose>
            </xsl:function>
            <pattern>
              <rule context="inv:Id">
                <assert id="factorial" test="f:factorial(20) = 2432902008176640000"/>
                <assert id="forever" test="f:forever(0) gt 0"/>
                <report id="label" test="true()"><value-of select="for $c in //inv:Code return f:label($c)"/></report>
              </rule>
            </pattern>
            """));

        Assert.Equal(["Error:forever", "Reported:label"], Ids(result));
        Assert.Equal("RWSC0002", result.Findings[0].ErrorCode);
        Assert.Equal("standard other standard", result.Findings[1].Message);
    }

    [Fact]
    public void A_dynamic_error_is_a_finding_of_its_rule_only()
    {
        var result = Run(Schema("""
            <pattern>
              <rule context="inv:Line">
                <assert id="type" test="inv:Amount + //inv:Amount &gt; 0"/>
                <assert id="cast" test="xs:integer(inv:Amount) ge 0"/>
                <assert id="fine" test="exists(@no)"/>
                <report id="div" test="1 idiv (count(inv:Code) - 1) = 0"/>
              </rule>
            </pattern>
            """));

        Assert.True(result.HasErrors);
        var byRule = result.Findings.GroupBy(f => (f.Id, f.Outcome, f.ErrorCode)).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(3, byRule[("type", SchematronOutcome.Error, "XPTY0004")]);
        Assert.Equal(2, byRule[("cast", SchematronOutcome.Error, "FORG0001")]);
        Assert.Equal(1, byRule[("cast", SchematronOutcome.Failed, null)]);
        Assert.Equal(3, byRule[("div", SchematronOutcome.Error, "FOAR0001")]);
        Assert.Equal(4, byRule.Count);
        Assert.Contains("could not be evaluated: XPTY0004", result.Findings[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Includes_are_resolved_inside_the_resources()
    {
        var resources = SchematronResources.Empty
            .With("parts/lines.sch", Encoding.UTF8.GetBytes("""<pattern xmlns="http://purl.oclc.org/dsdl/schematron"><include href="rule.sch"/></pattern>"""))
            .With("parts/rule.sch", Encoding.UTF8.GetBytes("""<rule xmlns="http://purl.oclc.org/dsdl/schematron" context="inv:Line"><report id="included" test="@no = 1"/></rule>"""));

        Assert.Equal(["Reported:included"], Ids(Run(Schema("""<include href="parts/lines.sch"/>"""), resources: resources)));

        var cycle = SchematronResources.Empty.With("a.sch", Encoding.UTF8.GetBytes("""<pattern xmlns="http://purl.oclc.org/dsdl/schematron"><include href="a.sch"/></pattern>"""));
        var error = Assert.Throws<SchematronLoadException>(() => Load(Schema("""<include href="a.sch"/>"""), cycle));
        Assert.Contains(error.Errors, e => e.Message.Contains("cycle", StringComparison.Ordinal));

        var escape = Assert.Throws<SchematronLoadException>(() => Load(Schema("""<include href="../outside.sch"/>""")));
        Assert.Contains(escape.Errors, e => e.Message.Contains("not a relative path inside", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("codes.xml", "Reported:found")]
    [InlineData("sub/../codes.xml", "Reported:found")]
    [InlineData("../codes.xml", "Error:found")]
    [InlineData("/etc/passwd", "Error:found")]
    [InlineData("file:///etc/passwd", "Error:found")]
    [InlineData("https://example.org/codes.xml", "Error:found")]
    [InlineData("missing.xml", "Error:found")]
    [InlineData("C:\\\\codes.xml", "Error:found")]
    public void Documents_are_read_from_the_resources_only(string uri, string expected)
    {
        var resources = SchematronResources.Empty.With("codes.xml", Encoding.UTF8.GetBytes("<codes><code>S</code><code>Z</code></codes>"));
        var schema = Schema($"""
            <pattern>
              <rule context="inv:Id"><report id="found" test="document('{uri}')//code = 'Z'"/></rule>
            </pattern>
            """);

        var result = Run(schema, resources: resources);

        Assert.Equal([expected], Ids(result));
        if (expected.StartsWith("Error", StringComparison.Ordinal))
        {
            Assert.Equal("FODC0002", result.Findings[0].ErrorCode);
        }
    }

    [Fact]
    public void A_directory_serves_no_file_outside_it()
    {
        var root = Directory.CreateTempSubdirectory("raitung-sch-");
        try
        {
            var rules = Directory.CreateDirectory(Path.Combine(root.FullName, "rules"));
            File.WriteAllText(Path.Combine(root.FullName, "secret.xml"), "<secret>Z</secret>");
            File.WriteAllText(Path.Combine(rules.FullName, "codes.xml"), "<codes><code>Z</code></codes>");
            var resources = SchematronResources.FromDirectory(rules.FullName);

            Assert.True(resources.Contains("codes.xml"));
            Assert.False(resources.Contains("../secret.xml"));
            Assert.False(resources.Contains(Path.Combine(root.FullName, "secret.xml")));
            var result = Run(Schema("""
                <pattern><rule context="inv:Id">
                  <report id="inside" test="document('codes.xml')//code = 'Z'"/>
                  <report id="outside" test="document('../secret.xml') = 'Z'"/>
                </rule></pattern>
                """), resources: resources);
            Assert.Equal(["Reported:inside", "Error:outside"], Ids(result));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("""<rule context="inv:Line"><assert test="unknown-function(1)"/></rule>""", "XPST0017")]
    [InlineData("""<rule context="inv:Line"><assert test="format-integer(1, 'I')"/></rule>""", "RWSC0001")]
    [InlineData("""<rule context="inv:Line"><assert test="format-integer(1, @no)"/></rule>""", "RWSC0001")]
    [InlineData("""<rule context="inv:Line"><assert test="1 +"/></rule>""", "XPST0003")]
    [InlineData("""<rule context="inv:Line"><assert test="$undeclared"/></rule>""", "XPST0008")]
    [InlineData("""<rule context="inv:Line"><assert test=". instance of element()"/></rule>""", "RWSC0001")]
    [InlineData("""<rule context="inv:Line"><assert test="matches(., '(?=a)')"/></rule>""", "FORX0002")]
    [InlineData("""<rule context="inv:Line"><assert test="matches(., 'a', 'q')"/></rule>""", "FORX0001")]
    [InlineData("""<rule context="inv:Line"><let name="x" value="1" as="xs:integer"/><assert test="$x"/></rule>""", "RWSC0001")]
    [InlineData("""<rule context="undeclared:Line"><assert test="true()"/></rule>""", "XPST0081")]
    public void Unsupported_or_wrong_rules_fail_to_load(string rule, string code)
    {
        var error = Assert.Throws<SchematronLoadException>(() => Load(Schema($"<pattern>{rule}</pattern>")));

        Assert.Contains(error.Errors, e => e.Code == code);
        Assert.All(error.Errors, e => Assert.Equal("main.sch", e.File));
    }

    [Fact]
    public void All_load_errors_are_reported_together()
    {
        var error = Assert.Throws<SchematronLoadException>(() => Load(Schema("""
            <pattern>
              <rule context="inv:Line"><assert test="1 +"/><assert test="nope()"/></rule>
              <rule context="inv:Total"><report test="$missing"/></rule>
            </pattern>
            """)));

        Assert.Equal(["XPST0003", "XPST0017", "XPST0008"], error.Errors.Select(e => e.Code));
        Assert.All(error.Errors, e => Assert.True(e.LineNumber > 0));
    }

    [Fact]
    public void A_query_binding_other_than_XPath_2_is_refused()
    {
        var schema = Schema("<pattern/>").Replace("queryBinding=\"xslt2\"", "queryBinding=\"xslt\"", StringComparison.Ordinal);

        Assert.Throws<SchematronLoadException>(() => Load(schema));
    }

    [Fact]
    public void A_compiled_schema_serves_parallel_validations()
    {
        var schema = Load(Schema("""
            <let name="codes" value="document('codes.xml')//code"/>
            <pattern>
              <rule context="inv:Line">
                <let name="amount" value="number(inv:Amount)"/>
                <assert id="code" test="inv:Code = $codes"/>
                <assert id="amount" test="$amount gt 0"/>
              </rule>
            </pattern>
            """), SchematronResources.Empty.With("codes.xml", Encoding.UTF8.GetBytes("<codes><code>S</code></codes>")));
        var documents = Enumerable.Range(1, 40)
            .Select(i => XdmDocument.Load(Encoding.UTF8.GetBytes(Document.Replace("RE-1", $"RE-{i}", StringComparison.Ordinal).Replace(">-5<", $">{20 - i}<", StringComparison.Ordinal))))
            .ToList();
        var expected = documents.Select(d => string.Join(",", Ids(schema.Validate(d)))).ToList();

        var actual = new string[documents.Count * 10];
        Parallel.For(0, actual.Length, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => actual[i] = string.Join(",", Ids(schema.Validate(documents[i % documents.Count]))));

        for (var i = 0; i < actual.Length; i++)
        {
            Assert.Equal(expected[i % documents.Count], actual[i]);
        }

        Assert.Equal("Failed:code", expected[0]);
        Assert.Equal("Failed:code,Failed:amount", expected[^1]);
    }

    [Fact]
    public void Saxon_compatibility_is_noted_where_it_changes_a_result()
    {
        var schema = Schema("""<pattern><rule context="inv:Total"><assert id="zero" test=". = 0"/></rule></pattern>""");
        var document = Document.Replace("25.50</inv:Total>", "-0.00</inv:Total>", StringComparison.Ordinal);

        var saxon = Run(schema, document);
        var specification = Run(schema, document, options: new SchematronOptions { SaxonCompatible = false });

        Assert.Equal(["Failed:zero"], Ids(saxon));
        Assert.Contains("negative zero", Assert.Single(saxon.Notices), StringComparison.Ordinal);
        Assert.Empty(specification.Findings);
        Assert.Empty(specification.Notices);
    }
}
