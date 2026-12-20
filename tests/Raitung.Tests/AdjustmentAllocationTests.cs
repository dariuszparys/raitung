using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class AdjustmentAllocationTests
{
    private static readonly VatAllocationGroup s_reduced = new("S", 7m);
    private static readonly VatAllocationGroup s_standard = new("S", 19m);

    [Fact]
    public void The_basis_uses_contributing_lines_after_line_adjustments_and_excludes_other_rates()
    {
        var original = Basket();
        var allowance = new DocumentAllowanceCharge { Amount = 1.01m, Reason = "Discount", ReasonCode = "95" };

        var allocation = AdjustmentAllocation.ForAllowance(original, allowance, [s_standard, s_reduced]);
        var calculated = InvoiceCalculator.Calculate(allocation.Invoice);

        Assert.False(allocation.IsCharge);
        Assert.Equal(allowance, allocation.Original);
        Assert.Empty(original.Allowances);
        Assert.Equal(original.Totals, allocation.Invoice.Totals);
        Assert.Equal([7m, 19m], allocation.Shares.Select(s => s.Adjustment.VatRate));
        Assert.Equal([10m, 20m], allocation.Shares.Select(s => s.Basis));
        Assert.Equal([new AllocationLine(1, 10m)], allocation.Shares[0].Lines);
        Assert.Equal([new AllocationLine(0, 9m), new AllocationLine(2, 11m)], allocation.Shares[1].Lines);
        Assert.Equal([0.34m, 0.67m], calculated.Allowances.Select(item => item.Amount));
        Assert.True(allocation.Shares[0].ReceivedResidualCent);
        Assert.False(allocation.Shares[1].ReceivedResidualCent);
        Assert.Equal([19.33m, 9.66m, 5m], calculated.VatBreakdown.Select(group => group.TaxableAmount));
        Assert.Equal([3.67m, 0.68m, 0m], calculated.VatBreakdown.Select(group => group.TaxAmount));
        Assert.Equal(38.34m, calculated.Totals.AmountDue);
        Assert.Equal(allowance.Amount, calculated.Totals.AllowanceTotal);
        Assert.All(calculated.Allowances, item => Assert.Equal(allowance with
        {
            Amount = item.Amount, VatCategoryCode = "S", VatRate = item.VatRate,
        }, item));
        Assert.Empty(TotalsVerifier.Verify(calculated));
    }

    [Fact]
    public void A_one_cent_tie_is_independent_of_line_and_selection_order_and_keeps_equal_rates_separate()
    {
        var line = Basket().Lines[3];
        var exempt = line with { Id = "E", VatCategoryCode = "E" };
        var charge = new DocumentAllowanceCharge { Amount = 0.01m, ReasonCode = "FC", Reason = "Delivery" };
        var first = AdjustmentAllocation.ForCharge(Basket() with { Lines = [line, exempt] }, charge, [new("Z", 0m), new("E", 0m)]);
        var second = AdjustmentAllocation.ForCharge(Basket() with { Lines = [exempt, line] }, charge, [new("E", 0m), new("Z", 0m)]);

        Assert.True(first.IsCharge);
        Assert.Equal(first.Invoice.Charges, second.Invoice.Charges);
        Assert.Equal("E", Assert.Single(first.Invoice.Charges).VatCategoryCode);
        Assert.Equal([0.01m, 0m], first.Shares.Select(s => s.Adjustment.Amount));
        Assert.Equal("Z", first.Shares[1].Adjustment.VatCategoryCode);
        Assert.Equal(10.01m, InvoiceCalculator.Calculate(first.Invoice).Totals.AmountDue);
    }

    [Fact]
    public void A_signed_charge_reverses_for_a_credit_and_preserves_a_prior_explicit_adjustment()
    {
        var basket = Basket();
        var credit = basket with
        {
            TypeCode = InvoiceTypeCodes.CreditNote,
            Lines = basket.Lines.Select(line => line with { Quantity = -line.Quantity, Allowances = [] }).ToValueList(),
            Charges = [new DocumentAllowanceCharge { Amount = -1m, VatCategoryCode = "S", VatRate = 7m, Reason = "Handling" }],
        };
        var shipping = new DocumentAllowanceCharge { Amount = -3.10m, ReasonCode = "FC" };
        var result = AdjustmentAllocation.ForCharge(credit, shipping, [s_standard, s_reduced]);
        var calculated = InvoiceCalculator.Calculate(result.Invoice);

        Assert.Equal(credit.Charges[0], calculated.Charges[0]);
        Assert.Equal([-1m, -2.10m], result.Shares.Select(s => s.Adjustment.Amount));
        Assert.Equal(-4.10m, calculated.Totals.ChargeTotal);
        Assert.Equal([-23.10m, -12m, -5m], calculated.VatBreakdown.Select(v => v.TaxableAmount));
        Assert.Equal(-45.33m, calculated.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(calculated));
    }

    [Fact]
    public void Reject_unknown_missing_zero_mixed_sign_and_ambiguous_bases()
    {
        var basket = Basket();
        var charge = new DocumentAllowanceCharge { Amount = 1m };
        var line = basket.Lines[1];
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge, []));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge, [s_standard, s_standard]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge, [new("S", 12m)]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge, [new("S", null)]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge with { Amount = 0.001m }, [s_standard]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge with { VatCategoryCode = "S" }, [s_standard]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket, charge with { Percentage = 2m }, [s_standard]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(basket with { Lines = [line with { Quantity = 0m }] }, charge, [s_reduced]));
        var mixed = basket with { Lines = [line with { Quantity = -1m }, basket.Lines[2]] };
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(mixed, charge, [s_reduced, s_standard]));
        var split = TestInvoices.ExemptionGroups();
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(split, charge, [new("E", 0m)]));
        Assert.Throws<ArgumentException>(() => AdjustmentAllocation.ForCharge(TestInvoices.Minimum(), charge, [s_standard]));
    }

    [Fact]
    public void An_EXTENDED_subtotal_never_enters_the_allocation_basis()
    {
        var example = TestInvoices.Extended();
        var line = example.Lines[0];
        var invoice = example with { Lines = [line, line with { Id = "G", NetAmount = 1000m, SubtypeCode = LineSubtypeCodes.Group }] };

        var result = AdjustmentAllocation.ForCharge(invoice, new DocumentAllowanceCharge { Amount = 2m }, [s_standard]);

        var share = Assert.Single(result.Shares);
        Assert.Equal(1000m, share.Basis);
        Assert.Equal(0, Assert.Single(share.Lines).LineIndex);
    }

    [Fact]
    public void Splits_conserve_every_cent_with_multiple_residuals_and_large_products()
    {
        var line = Basket().Lines[1];
        var basket = Basket() with
        {
            Lines =
            [
                line, line with { Id = "1", VatRate = 19m }, line with { Id = "3", VatRate = 12m },
            ],
        };
        ValueList<VatAllocationGroup> groups = [s_standard, s_reduced, new("S", 12m)];
        foreach (var amount in new[] { 0m, 0.02m, 1m, 2.99m, 100000000000000000000000000.02m })
        {
            var allocation = AdjustmentAllocation.ForCharge(basket, new() { Amount = amount, Reason = "Shipping" }, groups);

            Assert.Equal(amount, allocation.Shares.Sum(s => s.Adjustment.Amount));
            Assert.Equal(amount, allocation.Invoice.Charges.Sum(c => c.Amount));
            Assert.All(allocation.Shares, s => Assert.Equal(Amounts.Round(s.Adjustment.Amount), s.Adjustment.Amount));
            if (amount == 0.02m)
            {
                Assert.Equal([0.01m, 0.01m, 0m], allocation.Shares.Select(s => s.Adjustment.Amount));
            }
        }
    }

    private static Invoice Basket()
    {
        var line = TestInvoices.Simple().Lines[0] with { Quantity = 1m, Price = new PriceDetails { NetPrice = 10m } };
        return TestInvoices.Simple() with
        {
            Lines =
            [
                line with { Allowances = [new LineAllowanceCharge { BaseAmount = 10m, Percentage = 10m, ReasonCode = "95" }] },
                line with { Id = "2", VatRate = 7m },
                line with { Id = "3", Price = new PriceDetails { NetPrice = 11m } },
                line with { Id = "4", VatCategoryCode = "Z", VatRate = 0m, Price = new PriceDetails { NetPrice = 5m } },
            ],
        };
    }
}
