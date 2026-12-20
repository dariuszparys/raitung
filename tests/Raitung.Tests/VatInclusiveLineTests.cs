using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class VatInclusiveLineTests
{
    [Fact]
    public void The_quoted_price_survives_without_becoming_a_discount_or_rounding_amount()
    {
        var original = TestInvoices.Simple();
        var bytes = CiiWriter.ToBytes(original);
        var quote = Example();
        var result = quote.Calculate();
        var calculated = InvoiceCalculator.Calculate(original with { Lines = [result.Line] });

        Assert.Equal(9.99m, result.QuotedAmount);
        Assert.Equal(8.39495798m, result.Line.Price.NetPrice);
        Assert.Equal(8.39m, result.Line.NetAmount);
        Assert.Equal(1.59m, result.IndicativeVat);
        Assert.Equal(0.01m, result.Difference);
        Assert.Null(result.Line.Price.GrossPrice);
        Assert.Null(result.Line.Price.NetPriceVat);
        Assert.Null(result.Line.AmountIncludingVat);
        Assert.Equal(9.98m, calculated.Totals.TaxInclusiveTotal);
        Assert.Equal(9.98m, calculated.Totals.AmountDue);
        Assert.Null(calculated.Totals.RoundingAmount);
        Assert.Equal(calculated, InvoiceCalculator.Calculate(calculated));
        Assert.Equal(1190m, original.Totals.AmountDue);
        Assert.Equal(bytes, CiiWriter.ToBytes(original));
        Assert.Empty(TotalsVerifier.Verify(calculated));
    }

    [Fact]
    public void A_price_basis_and_fractional_quantity_use_the_unrounded_unit_price()
    {
        var quote = Example() with { Quantity = 5.5m, BaseQuantity = 2m };
        var result = quote.Calculate();

        Assert.Equal(2m, result.Line.Price.BaseQuantity);
        Assert.Equal(quote.UnitCode, result.Line.Price.BaseQuantityUnitCode);
        Assert.Equal(23.09m, result.Line.NetAmount);
        Assert.Equal(27.47m, result.QuotedAmount);
        Assert.Equal(4.39m, result.IndicativeVat);
        Assert.Equal(-0.01m, result.Difference);
    }

    [Fact]
    public void Net_adjustments_round_individually_and_the_original_inclusive_amounts_are_available_for_EXTENDED()
    {
        var quote = Example() with
        {
            PriceIncludingVat = 11.90m,
            Quantity = 2m,
            Allowances = [new(1.19m, "Discount", "95")],
            Charges = [new(2.38m, "Packing", "PC")],
        };
        var result = quote.Calculate();

        Assert.Equal(24.99m, result.QuotedAmount);
        Assert.Equal(21m, result.Line.NetAmount);
        Assert.Equal(0m, result.Difference);
        Assert.Equal(1m, Assert.Single(result.Line.Allowances).Amount);
        Assert.Equal("95", result.Line.Allowances[0].ReasonCode);
        Assert.Equal("Packing", Assert.Single(result.Line.Charges).Reason);
        Assert.Null(result.Line.Charges[0].AmountIncludingVat);
        var extended = result.ExtendedLine;
        Assert.Equal(11.90m, extended.Price.NetPriceVat?.PriceIncludingVat);
        Assert.Equal(1.19m, extended.Allowances[0].AmountIncludingVat);
        Assert.Equal(2.38m, extended.Charges[0].AmountIncludingVat);
        Assert.Equal(result.QuotedAmount, extended.AmountIncludingVat);
        Assert.Equal(result.QuotedAmount, FacturXPricing.CalculateLineAmountIncludingVat(extended));
        Assert.Empty(FacturXPricing.VerifyPrices(extended));
    }

    [Fact]
    public void A_credit_reverses_the_signed_difference_and_mixed_rates_use_the_invoice_breakdown()
    {
        var credit = (Example() with { Quantity = -1m }).Calculate();
        var reduced = (Example() with { Id = "2", PriceIncludingVat = 10.70m, VatRate = 7m }).Calculate();
        var zero = (Example() with { Id = "3", PriceIncludingVat = 2m, VatCategoryCode = "Z", VatRate = 0m }).Calculate();
        var invoice = InvoiceCalculator.Calculate(TestInvoices.CreditNote() with { Lines = [credit.Line, reduced.Line, zero.Line] });

        Assert.Equal(-9.99m, credit.QuotedAmount);
        Assert.Equal(-0.01m, credit.Difference);
        Assert.Equal([-1.59m, 0.70m, 0m], invoice.VatBreakdown.Select(group => group.TaxAmount));
        Assert.Equal(2.72m, invoice.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(invoice));
    }

    [Fact]
    public void Group_rounding_can_differ_from_the_sum_of_indicative_line_taxes()
    {
        var first = Example().Calculate();
        var second = (Example() with { Id = "2" }).Calculate();
        var invoice = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [first.Line, second.Line] });

        Assert.Equal(3.19m, invoice.Totals.VatTotal);
        Assert.Equal(0.01m, first.QuotedAmount + second.QuotedAmount - invoice.Totals.AmountDue);
        Assert.Equal(0.02m, first.Difference + second.Difference);
    }

    [Fact]
    public void Unsupported_or_incomplete_quotes_are_identifiable()
    {
        var quote = Example();
        Assert.Throws<ArgumentException>(() => (quote with { UnitCode = "" }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { BaseQuantity = 0m }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { VatCategoryCode = "unknown" }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { VatRate = null }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { VatRate = -1m }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { VatCategoryCode = "Z" }).Calculate());
        Assert.Throws<ArgumentException>(() => (quote with { VatCategoryCode = "O", VatRate = 0m }).Calculate());
        var outside = (quote with { VatCategoryCode = "O", VatRate = null }).Calculate();
        Assert.Null(outside.Line.VatRate);
        Assert.Equal(9.99m, outside.Line.NetAmount);
    }

    [Fact]
    public void An_unrepresentable_price_or_conversion_factor_never_becomes_a_free_item_or_a_zero_rate()
    {
        var quote = Example() with { PriceIncludingVat = 0.0000000000000000000000000001m };
        Assert.Throws<OverflowException>(() => (quote with { VatRate = 200m }).Calculate());
        Assert.Throws<OverflowException>(() => (quote with { VatRate = 0.0000000000000000000000000001m }).Calculate());
    }

    [Fact]
    public void The_selected_net_price_precision_drives_recalculation_without_changing_the_quote()
    {
        var quote = Example() with { Quantity = 10m };
        var cents = quote.Calculate(2);
        var precise = quote.Calculate(27);

        Assert.Equal(8.39m, cents.Line.Price.NetPrice);
        Assert.Equal(83.90m, cents.Line.NetAmount);
        Assert.Equal(8.394957983193277310924369748m, precise.Line.Price.NetPrice);
        Assert.Equal(83.95m, precise.Line.NetAmount);
        Assert.Equal(99.90m, precise.QuotedAmount);
        Assert.Equal(precise.QuotedAmount, cents.QuotedAmount);
        Assert.Throws<ArgumentOutOfRangeException>(() => quote.Calculate(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => quote.Calculate(29));
    }

    private static VatInclusiveLine Example() => new()
    {
        Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
        PriceIncludingVat = 9.99m, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 19m,
    };
}
