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
/// to them. The expected outcomes are in tests/reference/vat-check-outcomes.md.
/// </summary>
public sealed class ArithmeticCounterexampleTests
{
    // The cells of each row, without the line under the header.
    private static readonly Lazy<string[][]> s_table = new(() =>
    [
        .. File.ReadLines(Path.Combine(TestInputs.RepositoryRoot, "tests", "reference", "vat-check-outcomes.md"))
            .Where(line => line.StartsWith("| ", StringComparison.Ordinal) && !line.StartsWith("| --- ", StringComparison.Ordinal))
            .Select(line => line.Trim('|', ' ').Split(" | ")),
    ]);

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

    [Fact]
    public void The_table_has_these_columns_and_no_other_invoices()
    {
        Assert.Equal(
            [
                "Invoice", "Net and rate", "Stored tax", "Stored total with VAT", "Exact tax", "`TotalsVerifier`", "`VatConsistency`",
                "CEN CII", "CEN UBL", "Factur-X EN 16931", "Factur-X EXTENDED",
            ], s_table.Value[0]);
        Assert.Equal(Examples.Select(example => example.Data.Item1), s_table.Value.Skip(1).Select(row => row[0]));
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void The_exact_tax_the_supplementary_checks_and_Factur_X_give_the_recorded_outcomes(
        string name, decimal net, decimal rate, decimal exact, decimal stored, decimal? total)
    {
        var gross = total ?? net + stored;
        var invoice = Store(TestInvoices.Simple(), net, rate, exact, stored, gross);
        var extended = invoice with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
        var row = Row(name);

        Assert.Equal(string.Join(" | ", row[1..5]),
            string.Create(CultureInfo.InvariantCulture, $"{net:0.00} at {rate} % | {stored:0.00} | {gross:0.00} | {exact:0.00}"));
        Assert.Equal(row[5], Names(TotalsVerifier.Verify(invoice).Select(issue => issue.RuleId)));
        Assert.Equal(row[6], Names(VatConsistency.Check(invoice).Select(finding => finding.Kind.ToString())));
        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            Assert.Equal(row[9], FacturX(invoice, release));
            Assert.Equal(row[10], FacturX(extended, release));
        }
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void The_CEN_and_XRechnung_rules_give_the_recorded_outcomes(
        string name, decimal net, decimal rate, decimal exact, decimal stored, decimal? total)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        foreach (var source in new[] { TestInvoices.Simple(), XRechnungInvoices.Simple() })
        {
            var invoice = Store(source, net, rate, exact, stored, total ?? net + stored);

            Assert.Equal(Row(name)[7], Cen(CiiWriter.ToBytes(invoice)));
            Assert.Equal(Row(name)[8], Cen(UblWriter.ToBytes(invoice)));
        }
    }

    [Theory]
    [InlineData("372.50", "1.49", true)]
    [InlineData("375", "1.50", false)]
    [InlineData("1000", "4.00", false)]
    public void From_an_exact_tax_of_1_50_at_0_4_percent_no_amount_passes_the_published_rules(string net, string exact, bool passes)
    {
        // BR-CO-17 demands an amount from -0.50 to 0.49, and BR-S-09 one that is less than 1.00 away from the exact tax,
        // both without regard to the sign. So -0.50 comes closest.
        var (basis, tax) = (decimal.Parse(net, CultureInfo.InvariantCulture), decimal.Parse(exact, CultureInfo.InvariantCulture));
        foreach (var stored in new[] { -0.51m, -0.50m, 0m, 0.49m, 0.50m, tax - 1m, tax - 0.99m, tax })
        {
            var invoice = Store(TestInvoices.Simple(), basis, 0.4m, tax, stored, basis + stored);

            Assert.Equal(passes && stored == -0.50m, FacturX(invoice, FacturXRelease.V1092) == "valid");
        }
    }

    private static string[] Row(string name) => Assert.Single(s_table.Value, row => row[0] == name);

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

    private static string Cen(byte[] xml) =>
        Outcome(xml, new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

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
