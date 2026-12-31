using System.Globalization;
using Raitung.XRechnung;
using static Raitung.XRechnung.XRechnungSkontoProblemKind;

namespace Raitung.Tests;

/// <summary>Cash discount lines (Skonto) in the payment terms (BT-20) of an XRechnung.</summary>
public sealed class XRechnungSkontoTests
{
    private const string Line = "#SKONTO#TAGE=14#PROZENT=2.00#";

    [Fact]
    public void Format_writes_the_examples_of_the_specification()
    {
        // XRechnung 3.0.2, BT-20.
        Assert.Equal(
            "#SKONTO#TAGE=14#PROZENT=2.25#\n#SKONTO#TAGE=28#PROZENT=1.00#\n",
            XRechnungSkonto.Format([Discount(14, 2.25m), Discount(28, 1m)]));
        Assert.Equal(
            "#SKONTO#TAGE=14#PROZENT=2.25#BASISBETRAG=357.93#\n#SKONTO#TAGE=28#PROZENT=1.00#BASISBETRAG=357.93#\n",
            XRechnungSkonto.Format([Discount(14, 2.25m, 357.93m), Discount(28, 1m, 357.93m)]));
    }

    [Theory]
    [InlineData(null, Line + "\n")]
    [InlineData("", Line + "\n")]
    [InlineData("30 Tage netto", "30 Tage netto\n" + Line + "\n")]
    [InlineData("30 Tage netto\n", "30 Tage netto\n" + Line + "\n")]
    [InlineData("30 Tage netto\r\n", "30 Tage netto\r\n" + Line + "\n")]
    [InlineData("30 Tage netto\n\n", "30 Tage netto\n\n" + Line + "\n")]
    public void Format_puts_the_text_on_lines_of_its_own_before_the_discounts(string? text, string expected) =>
        Assert.Equal(expected, XRechnungSkonto.Format([Discount(14, 2m)], text));

    [Fact]
    public void Format_without_discounts_returns_the_text_or_null()
    {
        Assert.Equal("30 Tage netto", XRechnungSkonto.Format([], "30 Tage netto"));
        Assert.Null(XRechnungSkonto.Format([]));
        Assert.Null(XRechnungSkonto.Format([], ""));
    }

    [Theory]
    [InlineData(0, "0", null, "#SKONTO#TAGE=0#PROZENT=0.00#\n")]
    [InlineData(int.MaxValue, "100", "0", "#SKONTO#TAGE=2147483647#PROZENT=100.00#BASISBETRAG=0.00#\n")]
    [InlineData(7, "2.5000", "-100.5", "#SKONTO#TAGE=7#PROZENT=2.50#BASISBETRAG=-100.50#\n")]
    [InlineData(7, "-0.0", "-0.00", "#SKONTO#TAGE=7#PROZENT=0.00#BASISBETRAG=0.00#\n")]
    [InlineData(7, "3", "1234567.89", "#SKONTO#TAGE=7#PROZENT=3.00#BASISBETRAG=1234567.89#\n")]
    [InlineData(7, "3", "79228162514264337593543950335", "#SKONTO#TAGE=7#PROZENT=3.00#BASISBETRAG=79228162514264337593543950335.00#\n")]
    public void Formatted_values_are_exact_and_read_back(int days, string percentage, string? baseAmount, string expected)
    {
        var discount = Discount(days, Decimal(percentage), baseAmount is null ? null : Decimal(baseAmount));

        var terms = XRechnungSkonto.Format([discount]);
        var read = XRechnungSkonto.Parse(terms);

        Assert.Equal(expected, terms);
        Assert.Equal([discount], read.Discounts);
        Assert.Empty(read.Problems);
        Assert.Empty(read.Text);
    }

    [Theory]
    [InlineData(-1, "2", null, "days")]
    [InlineData(14, "-2", null, "percentage is negative")]
    [InlineData(14, "2.255", null, "percentage has more")]
    [InlineData(14, "2", "100.001", "base amount has more")]
    [InlineData(14, "2", "-100.001", "base amount has more")]
    public void Format_refuses_values_the_form_cannot_hold(int days, string percentage, string? baseAmount, string reason)
    {
        var unsuitable = Discount(days, Decimal(percentage), baseAmount is null ? null : Decimal(baseAmount));

        var exception = Assert.Throws<ArgumentException>("discounts", () => XRechnungSkonto.Format([Discount(7, 3m), unsuitable]));

        Assert.Contains("index 1", exception.Message, StringComparison.Ordinal);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("#")]
    [InlineData("Auftrag #12, 30 Tage netto")]
    [InlineData("30 Tage netto\n#SKONTO#TAGE=14#PROZENT=2.00#\n")]
    public void Format_refuses_a_number_sign_in_the_text(string text)
    {
        Assert.Throws<ArgumentException>(nameof(text), () => XRechnungSkonto.Format([Discount(14, 2m)], text));
        Assert.Throws<ArgumentException>(nameof(text), () => XRechnungSkonto.Format([], text));
    }

    [Fact]
    public void Format_refuses_null()
    {
        Assert.Throws<ArgumentNullException>("discounts", () => XRechnungSkonto.Format(null!));
        Assert.Throws<ArgumentException>("discounts", () => XRechnungSkonto.Format([null!]));
    }

    [Fact]
    public void Parse_returns_the_discounts_in_order_and_everything_else_as_text()
    {
        const string terms = "Zahlbar in 30 Tagen.\r\n#SKONTO#TAGE=7#PROZENT=3.00#\r\n#SKONTO#TAGE=014#PROZENT=2.50#BASISBETRAG=-357.93#\n\nBitte Nummer nennen.";

        var result = XRechnungSkonto.Parse(terms);

        Assert.Same(terms, result.Input);
        Assert.Equal([Discount(7, 3m), Discount(14, 2.5m, -357.93m)], result.Discounts);
        Assert.Equal("Zahlbar in 30 Tagen.\r\n\nBitte Nummer nennen.", result.Text);
        Assert.Empty(result.Problems);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("2 % Skonto innerhalb von 14 Tagen, 30 Tage netto")]
    [InlineData("SKONTO TAGE=14 PROZENT=2.00\nTAGE=14")]
    public void Text_without_discount_lines_stays_text(string? terms)
    {
        var result = XRechnungSkonto.Parse(terms);

        Assert.Equal(terms, result.Input);
        Assert.Equal(terms ?? "", result.Text);
        Assert.Empty(result.Discounts);
        Assert.Empty(result.Problems);
    }

    [Theory]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.0#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2,00#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=-2.00#")]
    [InlineData("#SKONTO#TAGE=-1#PROZENT=2.00#")]
    [InlineData("#SKONTO#TAGE=#PROZENT=2.00#")]
    [InlineData("#SKONTO#TAGE=\u0661#PROZENT=2.00#")]
    [InlineData("#SKONTO#TAGE=14 #PROZENT=2.00#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#BASISBETRAG=1#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#BASISBETRAG=1.00")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00##")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00# netto")]
    [InlineData("#SKONTO#PROZENT=2.00#TAGE=14#")]
    [InlineData("#skonto#TAGE=14#PROZENT=2.00#")]
    [InlineData("#VERZUG#TAGE=14#PROZENT=2.00#")]
    [InlineData("#")]
    public void A_malformed_line_is_reported_and_kept_as_text(string line)
    {
        var result = XRechnungSkonto.Parse($"Danke\n{line}\n{Line}\n");

        var problem = Assert.Single(result.Problems);
        Assert.Equal((Malformed, 2, line), (problem.Kind, problem.LineNumber, problem.Line));
        Assert.StartsWith("Line 2: ", problem.ToString(), StringComparison.Ordinal);
        Assert.Equal([Discount(14, 2m)], result.Discounts);
        Assert.Equal($"Danke\n{line}\n", result.Text);
    }

    [Fact]
    public void Deviations_that_leave_the_discount_readable_are_reported_with_it()
    {
        var result = XRechnungSkonto.Parse($" {Line}\t\r\nAuftrag #12\n{Line}");

        Assert.Equal([Discount(14, 2m), Discount(14, 2m)], result.Discounts);
        Assert.Equal("Auftrag #12\n", result.Text);
        Assert.Equal(
            [(SurroundingWhiteSpace, 1, $" {Line}\t"), (NumberSignInText, 2, "Auftrag #12"), (MissingLineBreak, 3, Line)],
            result.Problems.Select(p => (p.Kind, p.LineNumber, p.Line)));
    }

    [Theory]
    [InlineData("#SKONTO#TAGE=2147483648#PROZENT=2.00#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=79228162514264337593543950336.00#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=79228162514264337593543950335.01#")]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#BASISBETRAG=-79228162514264337593543950335.01#")]
    public void A_number_that_does_not_fit_is_reported_and_never_rounded(string line)
    {
        var result = XRechnungSkonto.Parse(line + "\n");

        Assert.Equal(ValueOutOfRange, Assert.Single(result.Problems).Kind);
        Assert.Empty(result.Discounts);
        Assert.Equal(line + "\n", result.Text);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    [InlineData("sv-SE")] // writes the minus sign as U+2212
    public void The_culture_does_not_matter(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            const string terms = "Netto\n#SKONTO#TAGE=1000#PROZENT=2.25#BASISBETRAG=-1234.50#\n";

            Assert.Equal(terms, XRechnungSkonto.Format([Discount(1000, 2.25m, -1234.5m)], "Netto"));
            Assert.Equal([Discount(1000, 2.25m, -1234.5m)], XRechnungSkonto.Parse(terms).Discounts);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// Compares the parser with <see cref="XRechnungInvoice.Check"/>, whose BR-DE-18 was written independently, on every
    /// sequence of up to five pieces.
    /// </summary>
    [Fact]
    public void Problems_agree_with_BR_DE_18_and_nothing_is_lost()
    {
        string[] pieces = [Line, "#SKONTO#TAGE=3#PROZENT=1.00#BASISBETRAG=5.00#", "#x#", "#", "a", " ", "\n", "\r\n"];
        var invoice = XRechnungInvoices.Simple();
        List<string> level = [""];
        for (var length = 0; length <= 5; length++)
        {
            foreach (var terms in level)
            {
                var result = XRechnungSkonto.Parse(terms);
                var rejected = XRechnungInvoice.Check(invoice with { PaymentTerms = terms }).Any(issue => issue.RuleId == "BR-DE-18");
                var breaksRule = result.Problems.Any(p => p.Kind is Malformed or MissingLineBreak);
                var hasSign = result.Problems.Any(p => p.Kind == NumberSignInText);

                Assert.True(breaksRule ? rejected : hasSign || !rejected, $"'{terms}' rejected: {rejected}, problems: {result.Problems}");
                if (result.Problems.Count == 0)
                {
                    // Format puts the text first; otherwise nothing changes.
                    var again = XRechnungSkonto.Parse(XRechnungSkonto.Format(result.Discounts, result.Text));
                    Assert.Equal(result.Discounts, again.Discounts);
                    Assert.Equal(result.Text.TrimEnd('\r', '\n'), again.Text.TrimEnd('\r', '\n'));
                    Assert.Empty(again.Problems);
                }
            }

            level = [.. level.SelectMany(prefix => pieces.Select(piece => prefix + piece))];
        }
    }

    private static XRechnungCashDiscount Discount(int days, decimal percentage, decimal? baseAmount = null) =>
        new() { Days = days, Percentage = percentage, BaseAmount = baseAmount };

    private static decimal Decimal(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
