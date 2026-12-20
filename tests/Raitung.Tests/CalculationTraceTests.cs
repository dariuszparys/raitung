using System.Globalization;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class CalculationTraceTests
{
    public static TheoryData<string> Examples => TestInvoices.GeneratedNames;

    [Theory]
    [MemberData(nameof(Examples))]
    public void The_steps_reproduce_every_calculated_amount_and_leave_the_invoice_alone(string example)
    {
        var source = TestInvoices.Generated[example]();
        var before = CiiWriter.ToBytes(source);
        var trace = InvoiceCalculator.Trace(source);

        Assert.Same(source, trace.Supplied);
        Assert.Equal(before, CiiWriter.ToBytes(source));
        Replay(trace);
        Assert.Equal(InvoiceCalculator.Trace(source).Steps, trace.Steps);
    }

    [Fact]
    public void The_cent_difference_is_visible_and_only_explicit_rounding_changes_the_balance()
    {
        var quote = Quote().Calculate();
        var invoice = TestInvoices.Simple() with { Lines = [quote.Line], VatBreakdown = [], Totals = new() };
        var trace = InvoiceCalculator.Trace(invoice);

        Replay(trace);
        var product = Step(trace, "Lines[0].PriceProduct");
        Assert.Equal([8.39495798m, 1m, 1m], product.Inputs.Select(i => i.Value));
        Assert.Equal(["BT-146", "BT-129", "BT-149"], product.Inputs.Select(i => i.Field.Term));
        Assert.Equal(CalculationOrigin.Default, product.Inputs[2].Origin);
        Assert.True(product.Rounded);
        Assert.Equal(8.39m, product.Result);
        Assert.False(Step(trace, "Lines[0].NetAmount").Rounded);
        var tax = Step(trace, "VatBreakdown[0].TaxAmount");
        Assert.True(tax.Rounded);
        Assert.Equal(1.59m, tax.Result);
        Assert.Null(tax.Stored);
        Assert.Equal(9.98m, Step(trace, "Totals.TaxInclusiveTotal").Result);
        Assert.Equal(0.01m, quote.QuotedAmount - Step(trace, "Totals.AmountDue").Result);
        Assert.Null(trace.Calculated!.Totals.RoundingAmount);

        var adjusted = InvoiceCalculator.Trace(invoice with { Totals = new() { RoundingAmount = 0.01m } });
        Replay(adjusted);
        Assert.Equal(9.98m, Step(adjusted, "Totals.TaxInclusiveTotal").Result);
        var due = Step(adjusted, "Totals.AmountDue");
        Assert.Equal(9.99m, due.Result);
        Assert.Equal(new CalculationInput(new("Totals.RoundingAmount", "BT-114"), 0.01m), due.Inputs[1]);
        Assert.False(due.Rounded);
        Assert.DoesNotContain("9.99", due.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_allocation_traces_the_basis_and_the_residual_cent_to_the_right_group()
    {
        var quote = Quote();
        var book = quote with { Id = "2", PriceIncludingVat = 10.70m, VatRate = 7m };
        var order = TestInvoices.Simple() with { Lines = [quote.Calculate().Line, book.Calculate().Line] };
        ValueList<VatAllocationGroup> eligible = [new("S", 19m), new("S", 7m)];
        var discount = AdjustmentAllocation.ForAllowance(order, new() { Amount = 1.01m, ReasonCode = "95" }, eligible);
        var shipping = AdjustmentAllocation.ForCharge(discount.Invoice, new() { Amount = 0.01m, ReasonCode = "FC" }, eligible);
        var trace = InvoiceCalculator.Trace(shipping.Invoice, [discount, shipping]);

        Replay(trace);
        Assert.Equal(19.56m, trace.Calculated!.Totals.AmountDue);
        Assert.Equal([discount, shipping], trace.Allocations);
        var reduced = Step(trace, "VatBreakdown[1].TaxableAmount");
        Assert.Equal(["Lines[1].NetAmount", "Allowances[0].Amount", "Charges[0].Amount"], reduced.Inputs.Select(i => i.Field.Path));
        Assert.Equal([10m, 0.55m, 0.01m], reduced.Inputs.Select(i => i.Value));
        Assert.True(reduced.Inputs[1].Subtract);
        Assert.Equal(9.46m, reduced.Result);
        Assert.Equal(CalculationOrigin.Allocated, reduced.Inputs[2].Origin);
        Assert.Same(shipping.Shares[0], reduced.Inputs[2].Share);
        Assert.True(reduced.Inputs[2].Share!.ReceivedResidualCent);
        Assert.Equal(10m, reduced.Inputs[2].Share!.Basis);
        Assert.Equal(0m, trace.Allocations[1].Shares[1].Adjustment.Amount);
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Trace(order, [discount]));
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Trace(shipping.Invoice, [discount, discount]));
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Trace(shipping.Invoice with { Lines = [book.Calculate().Line] }, [shipping]));
    }

    [Fact]
    public void Fractional_price_bases_and_signed_quantities_show_the_rounded_product_before_adjustments()
    {
        var source = TestInvoices.Simple();
        var line = source.Lines[0] with
        {
            Quantity = -1.5m,
            Price = new PriceDetails { NetPrice = 1.005m, BaseQuantity = 0.5m },
            Charges = [new LineAllowanceCharge { Amount = -0.10m }],
            Allowances = [new LineAllowanceCharge { BaseAmount = -3.50m, Percentage = 5m, Amount = -0.17m }],
        };
        var trace = InvoiceCalculator.Trace(source with { Lines = [line] });

        Replay(trace);
        Assert.Equal(-3.02m, Step(trace, "Lines[0].PriceProduct").Result);
        var discount = Step(trace, "Lines[0].Allowances[0].Amount");
        Assert.Equal(-0.17m, discount.Stored!.Value);
        Assert.Equal(-0.18m, discount.Result);
        Assert.True(discount.Rounded);
        Assert.Equal(-2.94m, Step(trace, "Lines[0].NetAmount").Result);
    }

    [Fact]
    public void Only_contributing_lines_and_logistics_charges_enter_EXTENDED_groups()
    {
        var invoice = TestInvoices.Extended();
        var line = invoice.Lines[0];
        var trace = InvoiceCalculator.Trace(invoice with
        {
            Lines = [line with { Id = "Group", SubtypeCode = LineSubtypeCodes.Group }, line],
            LogisticsServiceCharges = [new LogisticsServiceCharge { Description = "Delivery", Amount = 12m, Taxes = [new() { CategoryCode = "S", Rate = 19m }] }],
        });

        Replay(trace);
        Assert.Equal(["Lines[1].NetAmount", "LogisticsServiceCharges[0].Amount"],
            Step(trace, "VatBreakdown[0].TaxableAmount").Inputs.Select(i => i.Field.Path));
        Assert.Equal(12m, Step(trace, "Totals.ChargeTotal").Result);
        Assert.DoesNotContain(trace.Steps, step => step.Field.Path.StartsWith("Lines[0]", StringComparison.Ordinal));
    }

    [Fact]
    public void The_extension_keeps_third_party_payments_out_of_gross()
    {
        var invoice = TestInvoices.Simple() with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            Totals = new() { PrepaidAmount = 20m, RoundingAmount = 0.01m },
            ThirdPartyPayments = [new() { Amount = 50m }, new() { Amount = -3.25m }],
        };
        var trace = InvoiceCalculator.Trace(invoice);

        Replay(trace);
        Assert.Equal(1190m, Step(trace, "Totals.TaxInclusiveTotal").Result);
        var due = Step(trace, "Totals.AmountDue");
        Assert.Equal(1216.76m, due.Result);
        Assert.Equal(["BT-112", "BT-113", "BT-114", "BT-DEX-002", "BT-DEX-002"], due.Inputs.Select(i => i.Field.Term));
        Assert.True(due.Inputs[1].Subtract);
        Assert.Equal("ThirdPartyPayments[1].Amount", due.Inputs[^1].Field.Path);
    }

    [Fact]
    public void Missing_detail_never_becomes_a_derived_zero()
    {
        var invoice = TestInvoices.Simple();
        foreach (var source in new[]
        {
            TestInvoices.Minimum(), invoice with { SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier },
            invoice with { Lines = [] },
        })
        {
            var trace = InvoiceCalculator.Trace(source);
            Assert.Null(trace.Calculated);
            Assert.Empty(trace.Steps);
            Assert.Equal(new InvoiceField("Lines", "BG-25"), Assert.Single(trace.MissingInputs));
            Assert.Same(source, trace.Supplied);
        }

        var missing = InvoiceCalculator.Trace(invoice with
        {
            Lines = [invoice.Lines[0] with { VatRate = null }],
            Charges = [new() { Amount = 2m }],
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            ThirdPartyPayments = [new()],
        });
        Assert.Equal(["BT-152", "BT-102", "BT-DEX-002"], missing.MissingInputs.Select(field => field.Term));
        Assert.Null(missing.Calculated);
    }

    [Fact]
    public void Stored_VAT_uses_group_identity_and_paths_are_culture_independent()
    {
        var source = TestInvoices.MultiRate();
        var reordered = source with { VatBreakdown = [.. source.VatBreakdown.Reverse()] };
        var trace = InvoiceCalculator.Trace(reordered);
        var first = Step(trace, "VatBreakdown[0].TaxAmount");
        Assert.Equal("VatBreakdown[2].TaxAmount", first.Stored!.Field.Path);
        Assert.Equal(new InvoiceField("Lines[0].VatRate", "BT-152"), first.Inputs[1].Field);
        Assert.Equal(19m, first.Inputs[1].Value);
        Assert.Equal(first.Result, first.Stored.Value);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-EG");
            Assert.Equal(trace.Steps, InvoiceCalculator.Trace(reordered).Steps);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private static VatInclusiveLine Quote() => new()
    {
        Id = "1", Quantity = 1m, PriceIncludingVat = 9.99m, UnitCode = "H87",
        Item = new Item { Name = "Notebook" }, VatCategoryCode = "S", VatRate = 19m,
    };

    private static CalculationStep Step(CalculationTrace trace, string path) =>
        Assert.Single(trace.Steps, step => step.Field.Path == path);

    // Replay the recorded operations only. The test makes no grouping, eligibility or allocation decisions.
    private static void Replay(CalculationTrace trace)
    {
        Assert.Empty(trace.MissingInputs);
        Assert.NotNull(trace.Calculated);
        Assert.Equal(InvoiceCalculator.Calculate(trace.Supplied), trace.Calculated);
        var previous = new Dictionary<InvoiceField, decimal>();
        foreach (var step in trace.Steps)
        {
            var args = step.Inputs;
            foreach (var input in args.Where(i => i.Origin == CalculationOrigin.Calculated))
            {
                Assert.Equal(previous[input.Field], input.Value);
            }

            var value = step.Operation switch
            {
                CalculationOperation.PriceProduct => args[0].Value * args[1].Value / args[2].Value,
                CalculationOperation.Percentage => args[0].Value * args[1].Value / 100m,
                CalculationOperation.Sum => args.Sum(i => i.Subtract ? -i.Value : i.Value),
                CalculationOperation.Exempt => 0m,
                _ => throw new InvalidOperationException(),
            };
            Assert.Equal(Amounts.Round(value), step.Result);
            Assert.Equal(value != step.Result, step.Rounded);
            previous.Add(step.Field, step.Result);
        }

        Assert.Equal(trace.Calculated.Totals.AmountDue, previous[new("Totals.AmountDue", "BT-115")]);
    }
}
