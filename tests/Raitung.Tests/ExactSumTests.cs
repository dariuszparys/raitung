using System.Globalization;
using Raitung.Calculation;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class ExactSumTests
{
    // Two of these still fit in decimal, but their sum cannot retain a cent.
    private const decimal Large = 4e26m;

    [Fact]
    public void The_cent_survives_every_order_of_two_cancelling_pairs()
    {
        // Insert the cent into each gap in each distinct ordering of the signed pairs.
        string[] pairs = ["++--", "+-+-", "+--+", "-++-", "-+-+", "--++"];
        var orders = pairs.SelectMany(pair => Enumerable.Range(0, 5).Select(i => pair.Insert(i, "c"))).Distinct().ToArray();
        Assert.Equal(30, orders.Length);
        Assert.All(orders, order =>
        {
            var amounts = order.Select(c => c switch { '+' => Large, '-' => -Large, _ => 0.01m }).ToArray();
            var result = InvoiceCalculator.Calculate(Draft(amounts));

            var group = Assert.Single(result.VatBreakdown);
            Assert.Equal(0.01m, result.Totals.LineNetTotal);
            Assert.Equal(0.01m, group.TaxableAmount);
            Assert.Equal(0m, group.TaxAmount);
            Assert.Equal(0m, result.Totals.VatTotal);
            Assert.Equal(0.01m, result.Totals.TaxExclusiveTotal);
            Assert.Equal(0.01m, result.Totals.TaxInclusiveTotal);
            Assert.Equal(0.01m, result.Totals.AmountDue);
            Assert.Equal(amounts, result.Lines.Select(line => line.NetAmount!.Value));
            Assert.Empty(TotalsVerifier.Verify(result));
            var wrong = result with { Totals = result.Totals with { LineNetTotal = 0m } };
            Assert.Contains(TotalsVerifier.Verify(wrong), issue => issue.RuleId == "BR-CO-10");

            var trace = InvoiceCalculator.Trace(wrong);
            Assert.Same(wrong, trace.Supplied);
            Assert.Equal(result, trace.Calculated);
            Assert.DoesNotContain(trace.Steps, step => step.Rounded);
            var comparison = trace.Reconcile(0.01m);
            Assert.Equal(ReconciliationOutcome.InvoiceDifference, comparison.Outcome);
            var difference = Assert.Single(comparison.Differences);
            Assert.Equal("BT-106", difference.Field.Term);
            Assert.Equal(-0.01m, difference.StoredMinusCalculated);
        });
    }

    [Fact]
    public void Intermediate_sums_can_exceed_decimal_and_final_amounts_can_use_its_full_range()
    {
        var result = InvoiceCalculator.Calculate(Draft(decimal.MaxValue, 1m, decimal.MinValue));
        Assert.Equal(1.00m, result.Totals.AmountDue);
        Assert.Equal(2, result.Totals.AmountDue.Scale);
        Assert.Empty(TotalsVerifier.Verify(result));

        foreach (var amount in new[] { decimal.MaxValue, decimal.MinValue })
        {
            var large = InvoiceCalculator.Calculate(Draft(amount));
            Assert.Equal(amount, large.Totals.AmountDue);
            Assert.Empty(TotalsVerifier.Verify(large));
        }
    }

    [Fact]
    public void An_unrepresentable_final_cent_is_never_silently_discarded()
    {
        Assert.Throws<OverflowException>(() => InvoiceCalculator.Calculate(Draft(Large, Large, 0.01m)));
        Assert.Throws<OverflowException>(() => InvoiceCalculator.Calculate(Draft(decimal.MaxValue, 1m)));
        var due = Draft(-Large, -Large) with { Totals = new DocumentTotals { PrepaidAmount = 0.01m } };
        Assert.Throws<OverflowException>(() => InvoiceCalculator.Calculate(due));
        Assert.Throws<OverflowException>(() => InvoiceCalculator.Trace(due));
    }

    [Fact]
    public void An_oversized_price_product_can_cancel_before_BT_131_but_cannot_be_recorded_as_a_decimal()
    {
        var draft = Draft(decimal.MaxValue);
        var line = draft.Lines[0] with { Quantity = 2m, Allowances = [new() { Amount = decimal.MaxValue }] };
        Assert.Equal(decimal.MaxValue, InvoiceCalculator.CalculateLineNetAmount(line));
        var adjusted = draft with { Lines = [line] };
        Assert.Equal(decimal.MaxValue, InvoiceCalculator.Calculate(adjusted).Totals.AmountDue);
        Assert.Throws<OverflowException>(() => InvoiceCalculator.Trace(adjusted));
    }

    [Fact]
    public void Verifier_reports_the_exact_expected_amount_even_if_it_cannot_fit_in_decimal()
    {
        var result = InvoiceCalculator.Calculate(Draft(Large, Large));
        var extra = Draft(0.01m).Lines[0] with { Id = "3", NetAmount = 0.01m };
        var supplied = result with { Lines = [.. result.Lines, extra] };
        var issue = Assert.Single(TotalsVerifier.Verify(supplied));
        Assert.Equal("BR-CO-10", issue.RuleId);
        Assert.Contains("800000000000000000000000000.01", issue.Message, StringComparison.Ordinal);
        var extended = supplied with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
        Assert.Equal("BR-FXEXT-CO-10", Assert.Single(FacturXPricing.VerifyLineAndChargeTotals(extended)).RuleId);
    }

    [Fact]
    public void A_rounded_substitute_cannot_pass_as_gross_payable_or_category_tax()
    {
        var result = InvoiceCalculator.Calculate(Draft(Large, Large));
        var gross = result with { Totals = result.Totals with { VatTotal = 0.01m } };
        Assert.Contains(TotalsVerifier.Verify(gross), issue => issue.RuleId == "BR-CO-15");
        var due = result with { Totals = result.Totals with { RoundingAmount = 0.01m } };
        Assert.Equal("BR-CO-16", Assert.Single(TotalsVerifier.Verify(due)).RuleId);

        var tax = new VatBreakdown { CategoryCode = "S", Rate = 200m, TaxableAmount = Large + 0.01m, TaxAmount = 2 * Large };
        Assert.Contains(TotalsVerifier.Verify(result with { VatBreakdown = [tax] }), issue => issue.RuleId == "BR-CO-17");
    }

    [Fact]
    public void Rounding_does_not_scale_up_large_decimals_or_round_away_a_28th_digit_before_the_midpoint()
    {
        Assert.Equal(decimal.MaxValue, Amounts.RoundAsSchematron(decimal.MaxValue));
        Assert.Equal(decimal.MinValue, Amounts.XPathRound(decimal.MinValue));
        Assert.Equal(0m, Amounts.RoundAsSchematron(0.0049999999999999999999999999m));
        Assert.Equal(-0.01m, Amounts.RoundAsSchematron(-0.0050000000000000000000000001m));
        Assert.False(decimal.IsNegative(Amounts.RoundAsSchematron(-0.005m)));
        var draft = Draft(0m);
        var line = draft.Lines[0] with
        {
            Charges = [new() { Amount = Large }, new() { Amount = 0.005m }],
            Allowances = [new() { Amount = Large }, new() { Amount = 1e-28m }],
        };
        var trace = InvoiceCalculator.Trace(draft with { Lines = [line] });
        Assert.Equal(0m, trace.Calculated!.Totals.AmountDue);
        Assert.Equal("BT-131", Assert.Single(trace.Steps, step => step.Rounded).Field.Term);
    }

    [Fact]
    public void VAT_totals_preserve_the_cent_across_distinct_rates()
    {
        var draft = Draft(Large, Large / 2m, 0.10m, -Large / 4m, -Large / 5m);
        decimal[] rates = [100m, 200m, 10m, 400m, 500m];
        var result = InvoiceCalculator.Calculate(draft with
        {
            Lines = draft.Lines.Select((line, i) => line with { VatCategoryCode = "S", VatRate = rates[i] }).ToValueList(),
        });
        Assert.Equal([Large, Large, 0.01m, -Large, -Large], result.VatBreakdown.Select(entry => entry.TaxAmount));
        Assert.Equal(0.01m, result.Totals.VatTotal);
        Assert.Equal(420_000_000_000_000_000_000_000_000.11m, result.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    [Fact]
    public void Negative_half_cents_keep_distinct_calculator_and_XPath_rounding()
    {
        var draft = Draft(0m);
        var line = draft.Lines[0] with
        {
            Charges = [new() { Amount = Large }, new() { Amount = Large }],
            Allowances = [new() { Amount = 0.005m }, new() { Amount = Large }, new() { Amount = Large }],
        };
        Assert.Equal(-0.01m, InvoiceCalculator.CalculateLineNetAmount(line));
        Assert.Equal(0.00m, Amounts.RoundAsSchematron(-0.005m));
        var result = InvoiceCalculator.Calculate(draft);
        var lines = new[] { Large, Large, -0.005m, -Large, -Large }.Select(amount => line with { NetAmount = amount }).ToValueList();
        Assert.Empty(TotalsVerifier.Verify(result with { Lines = lines }));
    }

    [Fact]
    public void Extended_VAT_inclusive_pricing_preserves_line_and_document_cancellation()
    {
        var draft = Draft(Large, Large, 0.01m, -Large, -Large);
        var result = InvoiceCalculator.Calculate(draft with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Lines = draft.Lines.Select(line => line with
            {
                Price = line.Price with { NetPriceVat = new PriceVat { PriceIncludingVat = line.Price.NetPrice } },
                AmountIncludingVat = line.Price.NetPrice * line.Quantity,
            }).ToValueList(),
            VatBreakdown = [new VatBreakdown { CategoryCode = "Z", Rate = 0m, TaxableAmountIncludingVat = 0.01m }],
        });
        Assert.Empty(FacturXPricing.VerifyVatInclusive(result));
        var adjusted = result.Lines[2] with
        {
            Allowances = [new() { Amount = Large, AmountIncludingVat = Large }, new() { Amount = Large, AmountIncludingVat = Large }],
            Charges =
            [
                new() { Amount = 0.01m, AmountIncludingVat = 0.01m },
                new() { Amount = Large, AmountIncludingVat = Large },
                new() { Amount = Large, AmountIncludingVat = Large },
            ],
        };
        Assert.Equal(0.02m, FacturXPricing.CalculateLineAmountIncludingVat(adjusted));
    }

    [Fact]
    public void Extended_logistics_fees_can_cancel_a_charge_sum_that_exceeds_decimal()
    {
        var draft = Draft(0m);
        var charge = new DocumentAllowanceCharge { Amount = decimal.MaxValue, VatCategoryCode = "Z", VatRate = 0m };
        var fee = new LogisticsServiceCharge
        {
            Description = "Delivery credit", Amount = decimal.MinValue, Taxes = [new() { CategoryCode = "Z", Rate = 0m }],
        };
        var invoice = draft with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Lines = [draft.Lines[0], draft.Lines[0] with { Id = "2", SubtypeCode = LineSubtypeCodes.Group, NetAmount = 12m }],
            Charges = [charge, charge with { Amount = 0.01m }],
            LogisticsServiceCharges = [fee],
        };
        var trace = InvoiceCalculator.Trace(invoice);
        var result = trace.Calculated!;
        Assert.Equal(0.01m, result.Totals.ChargeTotal);
        Assert.Equal(0.01m, Assert.Single(result.VatBreakdown).TaxableAmount);
        Assert.Equal(0.01m, result.Totals.AmountDue);
        Assert.Equal(12m, result.Lines[1].NetAmount);
        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(result));
        Assert.Equal(3, Assert.Single(trace.Steps, step => step.Field.Term == "BT-108").Inputs.Count);
    }

    [Fact]
    public void Line_adjustments_preserve_fractions_until_the_final_rounding()
    {
        var line = Draft(0.01m).Lines[0] with
        {
            Charges = [new() { Amount = Large }, new() { Amount = Large }, new() { Amount = 0.002m }, new() { Amount = 0.003m }],
            Allowances = [new() { Amount = Large }, new() { Amount = Large }],
        };
        Assert.Equal(0.02m, InvoiceCalculator.CalculateLineNetAmount(line));
    }

    [Fact]
    public void Document_adjustments_and_VAT_groups_preserve_the_residual()
    {
        var draft = Draft(0.01m);
        var adjustments = new[] { Large, Large, 0.01m, -Large, -Large }
            .Select(amount => new DocumentAllowanceCharge { Amount = amount, VatCategoryCode = "Z", VatRate = 0m })
            .ToValueList();
        var result = InvoiceCalculator.Calculate(draft with { Allowances = adjustments, Charges = adjustments });
        Assert.Equal(0.01m, result.Totals.AllowanceTotal);
        Assert.Equal(0.01m, result.Totals.ChargeTotal);
        Assert.Equal(0.01m, Assert.Single(result.VatBreakdown).TaxableAmount);
        Assert.Equal(0.01m, result.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    [Fact]
    public void Every_order_of_amounts_with_different_scales_gives_the_same_rounded_sum()
    {
        // The exact sum is 0.015. The sum of the rounded amounts is 0.01.
        decimal[] amounts = [Large, -Large, 0.0149m, 0.00005m, 0.00005m];
        var orders = Orders(amounts).ToArray();
        Assert.Equal(120, orders.Length);
        Assert.All(orders, order =>
        {
            var charges = order.Select(amount => new DocumentAllowanceCharge { Amount = amount, VatCategoryCode = "Z", VatRate = 0m }).ToValueList();
            var result = InvoiceCalculator.Calculate(Draft(0m) with { Charges = charges });

            Assert.Equal(0.02m, result.Totals.ChargeTotal);
            Assert.Equal(0.02m, Assert.Single(result.VatBreakdown).TaxableAmount);
            Assert.Equal(0.02m, result.Totals.AmountDue);
        });

        static IEnumerable<decimal[]> Orders(decimal[] rest) => rest.Length == 0
            ? [[]]
            : rest.SelectMany((first, i) => Orders([.. rest[..i], .. rest[(i + 1)..]]).Select(order => (decimal[])[first, .. order]));
    }

    [Fact]
    public void Net_and_due_preserve_the_cent_across_large_intermediate_differences()
    {
        var amount = -Large + 0.01m;
        var adjustment = new DocumentAllowanceCharge { Amount = Large, VatCategoryCode = "Z", VatRate = 0m };
        var result = InvoiceCalculator.Calculate(Draft(amount) with
        {
            Allowances = [adjustment],
            Charges = [adjustment],
            Totals = new DocumentTotals { PrepaidAmount = Large, RoundingAmount = Large },
        });
        Assert.Equal(amount, result.Totals.TaxExclusiveTotal);
        Assert.Equal(amount, result.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    [Fact]
    public void Allocation_and_trace_retain_the_cent_after_cancellation_in_a_tied_group()
    {
        var draft = Draft(Large, Large, 0.01m, -Large, -Large, 0.01m);
        var lines = draft.Lines.Select((line, i) => i == 5 ? line with { VatCategoryCode = "S", VatRate = 7m } : line).ToValueList();
        var item = new DocumentAllowanceCharge { Amount = 0.01m, Reason = "Packing" };
        ValueList<VatAllocationGroup> groups = [new("Z", 0m), new("S", 7m)];
        var split = AdjustmentAllocation.ForCharge(draft with { Lines = lines }, item, groups);
        var reversed = AdjustmentAllocation.ForCharge(draft with { Lines = lines.Reverse().ToValueList() }, item, groups.Reverse().ToValueList());
        Assert.Equal(split.Invoice.Charges, reversed.Invoice.Charges);
        Assert.Equal("S", Assert.Single(split.Invoice.Charges).VatCategoryCode);
        Assert.All(split.Shares, share => Assert.Equal(0.01m, share.Basis));
        Assert.Equal(item.Amount, split.Shares.Sum(share => share.Adjustment.Amount));
        var trace = InvoiceCalculator.Trace(split.Invoice, [split]);
        var allocated = Assert.Single(Assert.Single(trace.Steps, step => step.Field.Term == "BT-108").Inputs);
        Assert.True(allocated.Share!.ReceivedResidualCent);
        Assert.Equal(0.03m, trace.Calculated!.Totals.AmountDue);
        Assert.Equal(0.03m, InvoiceCalculator.Calculate(reversed.Invoice).Totals.AmountDue);
    }

    [Fact]
    public void Reconciliation_does_not_explain_a_quoted_difference_with_a_rounded_substitute()
    {
        var quote = new VatInclusiveLine
        {
            Id = "1", UnitCode = "H87", Item = new Item { Name = "Example" }, VatCategoryCode = "Z", VatRate = 0m,
            PriceIncludingVat = 0.0149m, Quantity = 2e26m, BaseQuantity = 0.001m,
            Allowances = [new(2.49e27m), new(0.005m)],
        }.Calculate(netPriceDecimals: 2);

        // The two outputs fit individually. Their exact difference is 9.8e26 plus one cent.
        Assert.Equal(4.9e26m, quote.QuotedAmount);
        Assert.Equal(-4.9e26m - 0.01m, quote.Line.NetAmount);
        Assert.Throws<OverflowException>(() => quote.Difference);
        var result = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [quote.Line] });
        var comparison = InvoiceCalculator.Trace(result).Reconcile(quote.QuotedAmount, quote);
        Assert.Null(comparison.Payable.ExpectedMinusCalculated);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, comparison.Outcome);
    }

    [Fact]
    public void XRechnung_checks_the_exact_sub_line_sum_without_counting_it_twice()
    {
        var original = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var line = original.Lines[0] with { Quantity = 1m, Price = new PriceDetails { NetPrice = 0.01m } };
        var children = new[] { Large, Large, 0.01m, -Large, -Large }.Select((amount, i) => new SubInvoiceLine
        {
            Id = i.ToString(CultureInfo.InvariantCulture), NetAmount = amount, Item = line.Item, VatCategoryCode = "S",
        }).ToValueList();
        var result = InvoiceCalculator.Calculate(original with { Lines = [line with { SubLines = children }] });
        Assert.Equal(0.01m, result.Totals.LineNetTotal);
        Assert.Empty(XRechnungInvoice.Check(result));
        var wrong = result with { Lines = [result.Lines[0] with { NetAmount = 0m }] };
        Assert.Equal("BR-DEX-02", Assert.Single(XRechnungInvoice.Check(wrong)).RuleId);
    }

    [Fact]
    public void XRechnung_third_party_payments_can_cancel_across_the_decimal_limit()
    {
        var result = InvoiceCalculator.Calculate(Draft(1m) with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            ThirdPartyPayments = [new() { Amount = decimal.MaxValue }, new() { Amount = 0.01m }, new() { Amount = decimal.MinValue }],
        });
        Assert.Equal(1.01m, result.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    [Fact]
    public void XRechnung_compares_the_unrounded_balance_even_when_only_the_final_amount_fits()
    {
        var result = InvoiceCalculator.Calculate(Draft(Large) with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            ThirdPartyPayments = [new() { Amount = Large }, new() { Amount = 0.01m }],
            Totals = new DocumentTotals { RoundingAmount = -Large },
        });
        Assert.Equal(Large + 0.01m, result.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    private static Invoice Draft(params decimal[] amounts) => TestInvoices.Simple() with
    {
        Lines = amounts.Select((amount, index) => new InvoiceLine
        {
            Id = (index + 1).ToString(CultureInfo.InvariantCulture),
            Quantity = amount < 0 ? -1 : 1,
            Price = new PriceDetails { NetPrice = Math.Abs(amount) },
            VatCategoryCode = VatCategoryCodes.ZeroRated,
            VatRate = 0m,
            Item = new Item { Name = "Example" },
        }).ToValueList(),
    };
}
