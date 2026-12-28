using Raitung.Calculation;

namespace Raitung.Tests;

public sealed class InvoiceReconciliationTests
{
    [Fact]
    public void The_quote_explains_the_cent_only_when_it_matches_the_line()
    {
        var quote = Notebook().Calculate();
        var invoice = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [quote.Line] });
        var trace = InvoiceCalculator.Trace(invoice);
        var comparison = trace.Reconcile(9.99m, quote);

        Assert.Same(trace, comparison.Trace);
        Assert.Equal(ReconciliationOutcome.QuoteRounding, comparison.Outcome);
        Assert.Empty(comparison.Differences);
        Assert.Equal(9.99m, comparison.QuotedAmount);
        Assert.Equal(new ReconciledAmount(new("Totals.TaxInclusiveTotal", "BT-112"), 9.98m, 9.98m), comparison.Gross);
        Assert.Equal(new ReconciledAmount(new("Totals.AmountDue", "BT-115"), 9.98m, 9.98m, 9.99m), comparison.Payable);
        Assert.Equal(0m, comparison.Payable.StoredMinusCalculated);
        Assert.Equal(0.01m, comparison.Payable.ExpectedMinusStored);
        Assert.Equal(0.01m, comparison.Payable.ExpectedMinusCalculated);
        Assert.Null(invoice.Totals.RoundingAmount);
        Assert.Null(comparison.Gross.ExpectedMinusStored);
        Assert.Null(trace.Reconcile().Payable.Expected);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, trace.Reconcile(9.99m).Outcome);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, trace.Reconcile(9.97m, quote).Outcome);
        var unrelated = (Notebook() with { Id = "other" }).Calculate();
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, trace.Reconcile(9.99m, unrelated).Outcome);
        Assert.DoesNotContain("9.99", comparison.Payable.ToString(), StringComparison.Ordinal);

        var adjusted = InvoiceCalculator.Calculate(invoice with { Totals = invoice.Totals with { RoundingAmount = 0.01m } });
        var paid = InvoiceCalculator.Trace(adjusted).Reconcile(9.99m, quote);
        Assert.Equal(ReconciliationOutcome.Match, paid.Outcome);
        Assert.Equal(comparison.Gross, paid.Gross);
        Assert.Equal(9.99m, paid.Payable.Calculated);
        Assert.Equal(0m, paid.Payable.ExpectedMinusStored);
        Assert.Equal(0.01m, paid.Trace.Supplied.Totals.RoundingAmount);
    }

    [Fact]
    public void A_return_keeps_the_negative_residual_and_an_explicit_prepayment_prevents_inference()
    {
        var refund = (Notebook() with { Quantity = -1m }).Calculate();
        var invoice = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [refund.Line] });
        var comparison = InvoiceCalculator.Trace(invoice).Reconcile(-9.99m, refund);
        Assert.Equal(ReconciliationOutcome.QuoteRounding, comparison.Outcome);
        Assert.Equal(-9.98m, comparison.Gross.Calculated);
        Assert.Equal(-0.01m, comparison.Payable.ExpectedMinusCalculated);

        var paid = InvoiceCalculator.Calculate(invoice with { Totals = invoice.Totals with { PrepaidAmount = 1m } });
        var uncertain = InvoiceCalculator.Trace(paid).Reconcile(-9.99m, refund);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, uncertain.Outcome);
        Assert.Equal(0.99m, uncertain.Payable.ExpectedMinusCalculated);
        Assert.Equal(-10.98m, uncertain.Payable.Stored);
    }

    [Fact]
    public void A_manually_overwritten_payable_is_detected_even_when_it_matches_checkout()
    {
        var quote = Notebook().Calculate();
        var invoice = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [quote.Line] });
        var overwritten = invoice with { Totals = invoice.Totals with { AmountDue = 9.99m } };
        var comparison = InvoiceCalculator.Trace(overwritten).Reconcile(9.99m, quote);

        Assert.Equal(ReconciliationOutcome.InvoiceDifference, comparison.Outcome);
        Assert.Same(comparison.Payable, Assert.Single(comparison.Differences));
        Assert.Equal(0.01m, comparison.Payable.StoredMinusCalculated);
        Assert.Equal(0m, comparison.Payable.ExpectedMinusStored);
        Assert.Equal(0.01m, comparison.Payable.ExpectedMinusCalculated);
        Assert.Null(comparison.Trace.Supplied.Totals.RoundingAmount);
        Assert.Equal(9.99m, comparison.Trace.Supplied.Totals.AmountDue);
    }

    [Fact]
    public void An_incorrect_one_cent_discount_precedes_the_consequences_in_the_totals()
    {
        var source = TestInvoices.Simple();
        var line = source.Lines[0] with { Quantity = 1m, VatCategoryCode = "Z", VatRate = 0m };
        var item = new DocumentAllowanceCharge { Amount = 0.99m, ReasonCode = "95", VatCategoryCode = "Z", VatRate = 0m };
        var fixedAmount = InvoiceCalculator.Calculate(source with { Lines = [line], Allowances = [item] });
        var stated = fixedAmount with { Allowances = [item with { Percentage = 1m, BaseAmount = 100m }] };

        var comparison = InvoiceCalculator.Trace(stated).Reconcile(99m);

        Assert.Equal(ReconciliationOutcome.InvoiceDifference, comparison.Outcome);
        var first = comparison.Differences[0];
        Assert.Equal(new InvoiceField("Allowances[0].Amount", "BT-92"), first.Field);
        Assert.Equal(-0.01m, first.StoredMinusCalculated);
        Assert.Equal(0.99m, first.Stored);
        Assert.Equal(1.00m, first.Calculated);
        Assert.Equal(99.01m, comparison.Gross.Stored);
        Assert.Equal(99m, comparison.Gross.Calculated);
        Assert.Equal(-0.01m, comparison.Payable.ExpectedMinusStored);
        Assert.Equal(0m, comparison.Payable.ExpectedMinusCalculated);
        Assert.Equal(0.99m, stated.Allowances[0].Amount);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, InvoiceCalculator.Trace(fixedAmount).Reconcile(99m).Outcome);
    }

    [Fact]
    public void Offsetting_VAT_errors_cannot_hide_behind_a_matching_balance_or_a_reordered_group()
    {
        var invoice = TestInvoices.MultiRate();
        var groups = invoice.VatBreakdown;
        var changed = invoice with
        {
            VatBreakdown =
            [
                groups[1] with { TaxAmount = groups[1].TaxAmount - 0.01m },
                groups[0] with { TaxAmount = groups[0].TaxAmount + 0.01m }, groups[2],
            ],
        };
        var comparison = InvoiceCalculator.Trace(changed).Reconcile(185.61m);

        Assert.Equal(ReconciliationOutcome.InvoiceDifference, comparison.Outcome);
        Assert.Equal(0m, comparison.Payable.ExpectedMinusStored);
        Assert.Equal([0.01m, -0.01m], comparison.Differences.Select(d => d.StoredMinusCalculated));
        Assert.Equal("VatBreakdown[1].TaxAmount", comparison.Differences[0].StoredField!.Path);
        Assert.Equal("VatBreakdown[0].TaxAmount", comparison.Differences[0].Field.Path);
    }

    [Fact]
    public void Mixed_rates_prepayments_and_credits_keep_their_signs()
    {
        var mixed = InvoiceCalculator.Trace(TestInvoices.MultiRate()).Reconcile(185.61m);
        Assert.Equal(ReconciliationOutcome.Match, mixed.Outcome);
        Assert.Equal(235.62m, mixed.Gross.Stored);
        Assert.Equal(185.61m, mixed.Payable.Calculated);
        Assert.Equal(50m, mixed.Trace.Supplied.Totals.PrepaidAmount);
        Assert.Equal(-0.01m, mixed.Trace.Supplied.Totals.RoundingAmount);
        var credit = InvoiceCalculator.Trace(TestInvoices.CreditNote()).Reconcile(-248.16m);
        Assert.Equal(-248.15m, credit.Payable.Stored);
        Assert.Equal(-0.01m, credit.Payable.ExpectedMinusCalculated);
        Assert.Equal(ReconciliationOutcome.UnexplainedCheckoutDifference, credit.Outcome);
    }

    [Fact]
    public void Missing_detail_keeps_the_stored_balance_and_cannot_establish_a_match()
    {
        var minimum = InvoiceCalculator.Trace(TestInvoices.Minimum()).Reconcile(119.01m);
        Assert.Equal(ReconciliationOutcome.InsufficientEvidence, minimum.Outcome);
        Assert.Equal(119m, minimum.Gross.Stored);
        Assert.Null(minimum.Gross.Calculated);
        Assert.Null(minimum.Payable.StoredMinusCalculated);
        Assert.Null(minimum.Payable.ExpectedMinusCalculated);
        Assert.Equal(0.01m, minimum.Payable.ExpectedMinusStored);
        Assert.Equal("BG-25", Assert.Single(minimum.Trace.MissingInputs).Term);

        var invoice = TestInvoices.Simple();
        var missingVat = InvoiceCalculator.Trace(invoice with { VatBreakdown = [] }).Reconcile(1190m);
        Assert.Equal(ReconciliationOutcome.InsufficientEvidence, missingVat.Outcome);
        Assert.Null(missingVat.Differences[0].Stored);
        Assert.Equal("BT-116", missingVat.Differences[0].Field.Term);
        var draft = InvoiceCalculator.Trace(invoice with { Lines = [invoice.Lines[0] with { NetAmount = null }] }).Reconcile();
        Assert.Equal(ReconciliationOutcome.InsufficientEvidence, draft.Outcome);
        Assert.Equal((new InvoiceField("Lines[0].NetAmount", "BT-131"), null), (draft.Differences[0].Field, draft.Differences[0].Stored));
        var extra = invoice with { VatBreakdown = [.. invoice.VatBreakdown, new() { CategoryCode = "Z", Rate = 0m }] };
        Assert.Equal(ReconciliationOutcome.InsufficientEvidence, InvoiceCalculator.Trace(extra).Reconcile(1190m).Outcome);
        var stale = InvoiceCalculator.Trace(invoice with { Totals = invoice.Totals with { ChargeTotal = 1m } }).Reconcile();
        Assert.Equal("BT-108", Assert.Single(stale.Differences).Field.Term);
        Assert.NotEqual(ReconciliationOutcome.Match, stale.Outcome);
    }

    [Fact]
    public void An_absent_VAT_total_is_distinct_from_zero_even_when_the_balance_matches()
    {
        var source = XRechnungInvoices.Simple();
        var calculated = InvoiceCalculator.Calculate(source with
        {
            Lines = [source.Lines[0] with { VatCategoryCode = "O", VatRate = null }],
            VatBreakdown = [],
        });
        var invoice = calculated with { Totals = calculated.Totals with { VatTotal = null } };
        var comparison = InvoiceCalculator.Trace(invoice).Reconcile(1000m);

        Assert.Equal(ReconciliationOutcome.InsufficientEvidence, comparison.Outcome);
        var unavailable = Assert.Single(comparison.Differences);
        Assert.Equal("BT-110", unavailable.Field.Term);
        Assert.Null(unavailable.Stored);
        Assert.Equal(0m, unavailable.Calculated);
        Assert.Null(unavailable.StoredMinusCalculated);
        Assert.Equal(0m, comparison.Payable.ExpectedMinusCalculated);
        Assert.Equal(0m, comparison.Payable.ExpectedMinusStored);
        Assert.Null(comparison.Trace.Supplied.Totals.VatTotal);
        Assert.Equal(ReconciliationOutcome.Match, InvoiceCalculator.Trace(calculated).Reconcile(1000m).Outcome);
    }

    [Theory]
    [InlineData("BT-131", "Lines[1].NetAmount")]
    [InlineData("BT-116", "VatBreakdown[1].TaxableAmount")]
    [InlineData("BT-117", "VatBreakdown[1].TaxAmount")]
    [InlineData("BT-106", "Totals.LineNetTotal")]
    [InlineData("BT-107", "Totals.AllowanceTotal")]
    [InlineData("BT-108", "Totals.ChargeTotal")]
    [InlineData("BT-109", "Totals.TaxExclusiveTotal")]
    [InlineData("BT-110", "Totals.VatTotal")]
    [InlineData("BT-112", "Totals.TaxInclusiveTotal")]
    [InlineData("BT-115", "Totals.AmountDue")]
    public void One_wrong_stored_cent_is_the_only_difference_and_stays_on_the_invoice(string term, string path)
    {
        var sale = TestInvoices.MultiRate();
        var credit = Reversed(sale);
        Assert.Equal(-sale.Totals.AmountDue, credit.Totals.AmountDue);
        foreach (var right in new[] { sale, credit })
        {
            var wrong = OneCentMore(right, term);
            var copy = OneCentMore(right, term);
            var comparison = InvoiceCalculator.Trace(wrong).Reconcile(right.Totals.AmountDue);

            Assert.Equal(ReconciliationOutcome.Match, InvoiceCalculator.Trace(right).Reconcile(right.Totals.AmountDue).Outcome);
            Assert.Equal(ReconciliationOutcome.InvoiceDifference, comparison.Outcome);
            var difference = Assert.Single(comparison.Differences);
            Assert.Equal(new InvoiceField(path, term), difference.Field);
            Assert.Equal(0.01m, difference.StoredMinusCalculated);
            Assert.Equal(term == "BT-115" ? -0.01m : 0m, comparison.Payable.ExpectedMinusStored);
            Assert.Equal(0m, comparison.Payable.ExpectedMinusCalculated);
            Assert.Same(wrong, comparison.Trace.Supplied);
            Assert.Equal(copy, wrong);
        }
    }

    [Fact]
    public void An_unrepresentable_difference_is_never_reported_as_a_rounded_decimal()
    {
        var amount = new ReconciledAmount(new("Totals.AmountDue", "BT-115"), decimal.MaxValue, -1m, 0.01m);
        Assert.Null(amount.StoredMinusCalculated);
        Assert.Null(amount.ExpectedMinusStored);
        Assert.Equal(1.01m, amount.ExpectedMinusCalculated);
    }

    private static Invoice Reversed(Invoice sale) => InvoiceCalculator.Calculate(sale with
    {
        Lines = sale.Lines.Select(line => line with
        {
            Quantity = -line.Quantity,
            Allowances = line.Allowances.Select(NegativeOnLine).ToValueList(),
            Charges = line.Charges.Select(NegativeOnLine).ToValueList(),
        }).ToValueList(),
        Allowances = sale.Allowances.Select(Negative).ToValueList(),
        Charges = sale.Charges.Select(Negative).ToValueList(),
        Totals = sale.Totals with { PrepaidAmount = -sale.Totals.PrepaidAmount, RoundingAmount = -sale.Totals.RoundingAmount },
    });

    private static DocumentAllowanceCharge Negative(DocumentAllowanceCharge item) =>
        item with { Amount = -item.Amount, BaseAmount = -item.BaseAmount };

    private static LineAllowanceCharge NegativeOnLine(LineAllowanceCharge item) =>
        item with { Amount = -item.Amount, BaseAmount = -item.BaseAmount };

    private static Invoice OneCentMore(Invoice invoice, string term)
    {
        const decimal cent = 0.01m;
        var totals = invoice.Totals;
        var (line, group) = (invoice.Lines[1], invoice.VatBreakdown[1]);
        return term switch
        {
            "BT-131" => invoice with { Lines = [invoice.Lines[0], line with { NetAmount = line.NetAmount + cent }, .. invoice.Lines.Skip(2)] },
            "BT-116" => WithGroup(group with { TaxableAmount = group.TaxableAmount + cent }),
            "BT-117" => WithGroup(group with { TaxAmount = group.TaxAmount + cent }),
            "BT-106" => invoice with { Totals = totals with { LineNetTotal = totals.LineNetTotal + cent } },
            "BT-107" => invoice with { Totals = totals with { AllowanceTotal = totals.AllowanceTotal + cent } },
            "BT-108" => invoice with { Totals = totals with { ChargeTotal = totals.ChargeTotal + cent } },
            "BT-109" => invoice with { Totals = totals with { TaxExclusiveTotal = totals.TaxExclusiveTotal + cent } },
            "BT-110" => invoice with { Totals = totals with { VatTotal = totals.VatTotal + cent } },
            "BT-112" => invoice with { Totals = totals with { TaxInclusiveTotal = totals.TaxInclusiveTotal + cent } },
            _ => invoice with { Totals = totals with { AmountDue = totals.AmountDue + cent } },
        };

        Invoice WithGroup(VatBreakdown changed) =>
            invoice with { VatBreakdown = [invoice.VatBreakdown[0], changed, .. invoice.VatBreakdown.Skip(2)] };
    }

    private static VatInclusiveLine Notebook() => new()
    {
        Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
        PriceIncludingVat = 9.99m, VatCategoryCode = "S", VatRate = 19m,
    };
}
