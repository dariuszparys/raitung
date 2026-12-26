using System.Globalization;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Ubl.Tests;

/// <summary>
/// Invoices on which the exact equation, Raitung's own checks and the published rules don't agree, with controls next
/// to them. The expected outcomes are the rows of the table in docs/totals-evidence.md.
/// </summary>
public sealed class ArithmeticCounterexampleTests
{
    private static readonly Lazy<string> s_page = new(() =>
        File.ReadAllText(Path.Combine(TestInputs.RepositoryRoot, "docs", "totals-evidence.md")));

    /// <summary>
    /// The exact tax is worked by hand. An invoice has one line, and BT-112 is BT-109 plus the stored tax unless given.
    /// </summary>
    public static TheoryData<string, decimal, decimal, decimal, decimal, decimal?> Examples => new()
    {
        { "Correct invoice", 100m, 19m, 19.00m, 19.00m, null },
        { "Correct credit", -100m, 19m, -19.00m, -19.00m, null },
        { "Total without the VAT", 100m, 19m, 19.00m, 19.00m, 100m },
        { "Reversed tax sign", 100m, 19m, 19.00m, -19.00m, null },
        { "Reversed tax sign on a credit", -100m, 19m, -19.00m, 19.00m, null },
        { "Tax 0.99 too high", 100m, 19m, 19.00m, 19.99m, null },
        { "Tax 1.00 too high", 100m, 19m, 19.00m, 20.00m, null },
        { "Tax 1.01 too high", 100m, 19m, 19.00m, 20.01m, null },
        { "Correct tax at 0.5 %", 1000m, 0.5m, 5.00m, 5.00m, null },
        { "Correct tax at 0.4 %", 1000m, 0.4m, 4.00m, 4.00m, null },
        { "No tax at 0.4 %", 1000m, 0.4m, 4.00m, 0.00m, null },
        { "Correct tax of 0.49 at 0.4 %", 122.50m, 0.4m, 0.49m, 0.49m, null },
        { "Correct tax of 0.50 at 0.4 %", 125m, 0.4m, 0.50m, 0.50m, null },
        { "Correct credit of 0.50 at 0.4 %", -125m, 0.4m, -0.50m, -0.50m, null },
    };

    [Theory]
    [MemberData(nameof(Examples))]
    public void Each_check_gives_the_outcome_in_the_table(
        string name, decimal net, decimal rate, decimal exact, decimal stored, decimal? total)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var gross = total ?? net + stored;
        var invoice = Store(TestInvoices.Simple(), net, rate, exact, stored, gross);

        var cii = Cen(invoice, ubl: false);
        var ubl = Cen(invoice, ubl: true);
        var profile = FacturX(invoice, FacturXRelease.V1092);
        var extended = FacturX(Extended(invoice), FacturXRelease.V1092);

        // XRechnung adds no rule about these amounts, and Factur-X 1.10 changes none.
        var german = Store(XRechnungInvoices.Simple(), net, rate, exact, stored, gross);
        Assert.Equal((cii, ubl), (Cen(german, ubl: false), Cen(german, ubl: true)));
        Assert.Equal((profile, extended), (FacturX(invoice, FacturXRelease.V110), FacturX(Extended(invoice), FacturXRelease.V110)));

        var verifier = Names(TotalsVerifier.Verify(invoice).Select(issue => issue.RuleId));
        var consistency = Names(VatConsistency.Check(invoice).Select(finding => finding.Kind.ToString()));
        var row = string.Create(CultureInfo.InvariantCulture,
            $"| {name} | {net:0.00} at {rate} % | {stored:0.00} | {gross:0.00} | {exact:0.00} | {verifier} | {consistency} | {cii} | {ubl} | {profile} | {extended} |");

        Assert.True(s_page.Value.Contains(row, StringComparison.Ordinal), $"docs/totals-evidence.md doesn't contain this outcome:\n{row}");
    }

    [Fact]
    public void No_tax_amount_satisfies_the_published_rules_for_1000_at_a_rate_of_0_4_percent()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        foreach (var tax in new[] { -0.50m, 0m, 0.49m, 0.50m, 3m, 3.01m, 4m, 4.99m, 5m })
        {
            var invoice = Store(TestInvoices.Simple(), 1000m, 0.4m, 4m, tax, 1000m + tax);

            // BR-CO-17 demands a tax that rounds to zero, and BR-S-09 one that is less than 1.00 away from 4.00.
            Assert.NotEqual("valid", Cen(invoice, ubl: false));
            Assert.NotEqual("valid", Cen(invoice, ubl: true));
            Assert.NotEqual("valid", FacturX(invoice, FacturXRelease.V1092));
            Assert.NotEqual("valid", FacturX(invoice, FacturXRelease.V110));
        }
    }

    private static Invoice Store(Invoice source, decimal net, decimal rate, decimal exact, decimal stored, decimal gross)
    {
        var line = source.Lines[0] with
        {
            Quantity = net < 0m ? -1m : 1m, Price = new PriceDetails { NetPrice = Math.Abs(net) }, VatRate = rate,
        };
        var calculated = InvoiceCalculator.Calculate(source with { Lines = [line] });
        Assert.Equal((exact, net + exact), (calculated.VatBreakdown[0].TaxAmount, calculated.Totals.TaxInclusiveTotal));
        return calculated with
        {
            VatBreakdown = [calculated.VatBreakdown[0] with { TaxAmount = stored }],
            Totals = calculated.Totals with { VatTotal = stored, TaxInclusiveTotal = gross, AmountDue = gross },
        };
    }

    private static Invoice Extended(Invoice invoice) =>
        invoice with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };

    private static string Cen(Invoice invoice, bool ubl) => Outcome(ubl ? UblWriter.ToBytes(invoice) : CiiWriter.ToBytes(invoice),
        new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    private static string FacturX(Invoice invoice, FacturXRelease release) =>
        Outcome(CiiWriter.ToBytes(invoice, release), new InvoiceValidatorOptions { FacturXRelease = release });

    private static string Outcome(byte[] xml, InvoiceValidatorOptions options)
    {
        var report = new InvoiceValidator(options).Validate(xml);
        Assert.All(report.Findings, finding => Assert.Equal(IssueSeverity.Error, finding.Severity));
        Assert.Equal(report.IsValid, report.Findings.Count == 0);
        return report.IsValid ? "valid" : Names(report.Findings.Select(finding => finding.RuleId));
    }

    private static string Names(IEnumerable<string?> names) =>
        string.Join(", ", names.Select(name => $"`{name}`")) is { Length: > 0 } text ? text : "nothing";
}
