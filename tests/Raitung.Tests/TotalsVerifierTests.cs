using Raitung.Calculation;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class TotalsVerifierTests
{
    [Fact]
    public void Wrong_line_total_violates_BR_CO_10()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Totals = invoice.Totals with { LineNetTotal = 999.99m } };

        var issues = TotalsVerifier.Verify(invoice);

        Assert.Contains(issues, issue => issue.RuleId == "BR-CO-10");
        Assert.All(issues, issue => Assert.Equal(IssueKind.BusinessRule, issue.Kind));
    }

    [Fact]
    public void Missing_allowance_total_violates_BR_CO_11()
    {
        var invoice = TestInvoices.MultiRate();
        invoice = invoice with { Totals = invoice.Totals with { AllowanceTotal = null } };

        Assert.Contains(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-11");
    }

    [Fact]
    public void Wrong_charge_total_violates_BR_CO_12()
    {
        var invoice = TestInvoices.MultiRate();
        invoice = invoice with { Totals = invoice.Totals with { ChargeTotal = 5m } };

        Assert.Contains(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-12");
    }

    [Fact]
    public void Wrong_tax_exclusive_total_violates_BR_CO_13()
    {
        var invoice = TestInvoices.MultiRate();
        invoice = invoice with { Totals = invoice.Totals with { TaxExclusiveTotal = 216.57m } };

        Assert.Contains(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-13");
    }

    [Fact]
    public void Wrong_vat_total_violates_BR_CO_14()
    {
        var invoice = TestInvoices.MultiRate();
        invoice = invoice with { Totals = invoice.Totals with { VatTotal = 19.07m } };

        Assert.Contains(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-14");
    }

    [Fact]
    public void Wrong_grand_total_violates_BR_CO_15_and_BR_CO_16()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Totals = invoice.Totals with { TaxInclusiveTotal = 1190.01m } };

        var rules = TotalsVerifier.Verify(invoice).Select(issue => issue.RuleId).ToList();

        Assert.Equal(["BR-CO-15", "BR-CO-16"], rules);
    }

    [Fact]
    public void BR_CO_15_accepts_a_grand_total_equal_to_the_total_without_VAT_like_the_official_rule()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Totals = invoice.Totals with { TaxInclusiveTotal = 1000.00m, AmountDue = 1000.00m } };

        Assert.DoesNotContain(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-15");
    }

    [Fact]
    public void Wrong_amount_due_violates_BR_CO_16()
    {
        var invoice = TestInvoices.MultiRate();
        invoice = invoice with { Totals = invoice.Totals with { AmountDue = 185.62m } };

        Assert.Equal(["BR-CO-16"], TotalsVerifier.Verify(invoice).Select(issue => issue.RuleId));
    }

    [Fact]
    public void BR_DEX_09_compares_amounts_before_the_rounding_adjustment_to_the_nearest_cent()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            ThirdPartyPayments = [new ThirdPartyPayment { Amount = 5m }],
            Totals = invoice.Totals with { RoundingAmount = 0.005m, AmountDue = 1195m },
        };

        Assert.Empty(TotalsVerifier.Verify(invoice));
        var wrong = invoice with { Totals = invoice.Totals with { AmountDue = 1195.01m } };
        Assert.Equal("BR-DEX-09", Assert.Single(TotalsVerifier.Verify(wrong)).RuleId);
    }

    [Theory]
    [InlineData("190.99", true)]
    [InlineData("191.00", true)]
    [InlineData("191.01", false)]
    [InlineData("188.99", false)]
    public void BR_CO_17_allows_one_unit_of_tolerance_like_the_official_rule(string taxAmount, bool holds)
    {
        var invoice = TestInvoices.Simple();
        var amount = decimal.Parse(taxAmount, System.Globalization.CultureInfo.InvariantCulture);
        invoice = invoice with { VatBreakdown = [invoice.VatBreakdown[0] with { TaxAmount = amount }] };

        var violated = TotalsVerifier.Verify(invoice).Any(issue => issue.RuleId == "BR-CO-17");

        Assert.Equal(!holds, violated);
    }

    [Fact]
    public void BR_CO_17_demands_zero_tax_for_a_zero_rate()
    {
        var invoice = TestInvoices.ReverseCharge();
        invoice = invoice with { VatBreakdown = [invoice.VatBreakdown[0] with { TaxAmount = 0.50m }] };

        Assert.Contains(TotalsVerifier.Verify(invoice), issue => issue.RuleId == "BR-CO-17");
    }

    [Fact]
    public void Issues_name_the_expected_and_the_actual_value()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Totals = invoice.Totals with { LineNetTotal = 999.99m } };

        var issue = TotalsVerifier.Verify(invoice).First(i => i.RuleId == "BR-CO-10");

        Assert.Contains("999.99", issue.Message, StringComparison.Ordinal);
        Assert.Contains("1000.00", issue.Message, StringComparison.Ordinal);
    }
}
