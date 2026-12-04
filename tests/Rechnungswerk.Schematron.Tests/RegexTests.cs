using System.Text;

namespace Rechnungswerk.Schematron.Tests;

/// <summary>XML Schema regular expressions (XPath 2.0 F&amp;O 7.6) translated to .NET.</summary>
public sealed class RegexTests
{
    private static readonly XdmDocument Context = XdmDocument.Load(Encoding.UTF8.GetBytes("<r/>"));

    private static string Eval(string expression) => XPathHarness.Evaluate(expression, Context, new Dictionary<string, string>());

    [Theory]
    // \s and \S are the four XML white space characters only (no NBSP, no ideographic space).
    [InlineData("matches(concat('a', codepoints-to-string(9), 'b'), '^a\\sb$')", "boolean:true")]
    [InlineData("matches(concat('a', codepoints-to-string(160), 'b'), 'a\\sb')", "boolean:false")]
    [InlineData("matches(concat('a', codepoints-to-string(12288), 'b'), 'a\\sb')", "boolean:false")]
    [InlineData("matches(concat('a', codepoints-to-string(11), 'b'), 'a\\sb')", "ERROR FOCH0001")]
    // \d is any Unicode decimal digit, \w excludes punctuation and separators.
    [InlineData("matches(codepoints-to-string(1636), '^\\d$')", "boolean:true")]
    [InlineData("matches('_', '\\w')", "boolean:false")]
    [InlineData("matches(codepoints-to-string(228), '^\\w$')", "boolean:true")]
    // \i and \c: XML name start and name characters.
    [InlineData("matches('a-1', '^\\i\\c*$')", "boolean:true")]
    [InlineData("matches('1a', '^\\i')", "boolean:false")]
    // . excludes line breaks unless flag s; ^ and $ are string anchors unless flag m; $ does not match before a final newline.
    [InlineData("matches(concat('a', codepoints-to-string(10), 'b'), 'a.b')", "boolean:false")]
    [InlineData("matches(concat('a', codepoints-to-string(10), 'b'), 'a.b', 's')", "boolean:true")]
    [InlineData("matches(concat('a', codepoints-to-string(10)), '^a$')", "boolean:false")]
    [InlineData("matches(concat('a', codepoints-to-string(10), 'b'), '^b$', 'm')", "boolean:true")]
    // Flags i and x; matching is unanchored.
    [InlineData("matches('ABC', 'b', 'i')", "boolean:true")]
    [InlineData("matches('abc', 'a b c', 'x')", "boolean:true")]
    [InlineData("matches('xx-abc-xx', 'abc')", "boolean:true")]
    // Character class subtraction, Unicode blocks and categories.
    [InlineData("matches('b', '^[a-z-[aeiou]]$')", "boolean:true")]
    [InlineData("matches('e', '^[a-z-[aeiou]]$')", "boolean:false")]
    [InlineData("matches(codepoints-to-string(937), '^\\p{IsGreek}$')", "boolean:true")]
    [InlineData("matches('A', '^\\p{Lu}$')", "boolean:true")]
    // Back-references, replacement groups, tokenizing.
    [InlineData("matches('abab', '^(ab)\\1$')", "boolean:true")]
    [InlineData("replace('2026-12-04', '(\\d+)-(\\d+)-(\\d+)', '$3.$2.$1')", "string:04.12.2026")]
    [InlineData("replace('a.b', '\\.', '\\$')", "string:a$b")]
    [InlineData("string-join(tokenize(' a  b ', '\\s+'), '|')", "string:|a|b|")]
    [InlineData("count(tokenize('', ','))", "integer:0")]
    // Patterns of the official rules.
    [InlineData("matches('DE12345678', '^[A-Z]{2}[0-9A-Za-z]{2,13}$')", "boolean:true")]
    [InlineData("matches('2026-02-30', '^[0-9]{4}-[0-9]{2}-[0-9]{2}$')", "boolean:true")]
    public void Patterns_follow_XML_Schema(string expression, string expected) => Assert.Equal(expected, Eval(expression));

    [Theory]
    [InlineData("matches('a', '(?=a)')", "FORX0002")]
    [InlineData("matches('a', 'a(?!b)')", "FORX0002")]
    [InlineData("matches('a', '\\ba')", "FORX0002")]
    [InlineData("matches('a', '[a-')", "FORX0002")]
    [InlineData("matches('a', 'a{2,1}')", "FORX0002")]
    [InlineData("matches('a', 'a', 'g')", "FORX0001")]
    [InlineData("replace('abc', 'x*', '-')", "FORX0003")]
    [InlineData("tokenize('abc', 'x*')", "FORX0003")]
    [InlineData("replace('abc', 'b', '$')", "FORX0004")]
    public void Invalid_patterns_are_errors(string expression, string code) =>
        Assert.StartsWith($"STATIC {code}", Eval(expression).Replace("ERROR ", "STATIC ", StringComparison.Ordinal), StringComparison.Ordinal);

    [Fact]
    public void A_pattern_built_at_run_time_is_compiled_then()
    {
        Assert.Equal("boolean:true", Eval("matches('a1', concat('^a', '\\d$'))"));
        Assert.Equal("ERROR FORX0002", Eval("matches('a', concat('(?', '=a)'))"));
    }
}
