using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class ExtendedTotalsTests
{
    [Fact]
    public void The_totals_checks_report_a_billed_line_without_a_net_amount()
    {
        var invoice = TestInvoices.Simple();
        var added = invoice with { Lines = [.. invoice.Lines, invoice.Lines[0] with { Id = "2", NetAmount = null }] };
        var issue = Assert.Single(TotalsVerifier.Verify(added));
        Assert.Equal("BR-CO-10", issue.RuleId);
        Assert.Contains("Line '2'", issue.Message, StringComparison.Ordinal);
        Assert.Equal("BR-FXEXT-CO-10", Assert.Single(FacturXPricing.VerifyLineAndChargeTotals(
            added with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier })).RuleId);

        // The total can be right, so it isn't blamed for the missing amount.
        var right = added with { Totals = added.Totals with { LineNetTotal = added.Totals.LineNetTotal + 50m } };
        Assert.Contains("Line '2'", Assert.Single(TotalsVerifier.Verify(right), i => i.RuleId == "BR-CO-10").Message, StringComparison.Ordinal);

        // The check of the prices including VAT names what needs the missing amount and blames nothing else.
        var inclusive = TestInvoices.Adjustments();
        var missing = inclusive with { Lines = [inclusive.Lines[0] with { NetAmount = null }, .. inclusive.Lines.Skip(1)] };
        Assert.Equal(FacturXPricing.VerifyVatInclusive(inclusive).Select(i => i.RuleId).Concat(["BR-FXEXT-CO-10", "BR-FXEXT-16"]).Order(),
            FacturXPricing.VerifyVatInclusive(missing).Select(i => i.RuleId).Order());

        // Nor does a sale pass without a net price, or without the amount that its effective price is checked against.
        var line = inclusive.Lines[0];
        foreach (var (sale, term) in new[]
        {
            (line with { Price = line.Price with { NetPrice = null } }, "BT-146"),
            (line with { Quantity = null }, "BT-129"),
            (line with { VatCategoryCode = "" }, "BT-151"),
        })
        {
            Assert.Contains(FacturXPricing.VerifyPrices(sale), i => i.Severity == IssueSeverity.Error && i.Message.Contains(term, StringComparison.Ordinal));
            Assert.Contains(FacturXPricing.VerifyVatInclusive(inclusive with { Lines = [sale, .. inclusive.Lines.Skip(1)] }),
                i => i.Severity == IssueSeverity.Error && i.Message.Contains(term, StringComparison.Ordinal));
        }

        var effective = line with { NetAmount = null, Price = line.Price with { EffectiveNetPrice = new() { Amount = 1m, BaseQuantity = line.Price.BaseQuantity, BaseQuantityUnitCode = line.Price.BaseQuantityUnitCode } } };
        Assert.Contains(FacturXPricing.VerifyPrices(effective), i => i.RuleId == "BR-FXEXT-16");
        Assert.DoesNotContain(FacturXPricing.VerifyPrices(effective with { SubtypeCode = LineSubtypeCodes.Group }), i => i.RuleId == "BR-FXEXT-16");

        var heading = added.Lines[1] with { SubtypeCode = LineSubtypeCodes.Group };
        Assert.Empty(TotalsVerifier.Verify(added with { Lines = [invoice.Lines[0], heading] }));
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Check_stored_detail_and_fees_without_requiring_inclusive_prices(FacturXRelease release)
    {
        var invoice = Example();
        var bytes = CiiWriter.ToBytes(invoice, release);
        var read = CiiReader.Read(bytes);

        Assert.Equal(1405m, read.Totals.LineNetTotal);
        Assert.Equal(18m, read.Totals.ChargeTotal);
        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(read));
        Assert.Equal(bytes, CiiWriter.ToBytes(read, release));
        Assert.NotEmpty(FacturXPricing.VerifyVatInclusive(read));
    }

    [Fact]
    public void Double_counting_a_group_and_omitting_a_fee_are_independent_errors()
    {
        var invoice = Example();
        var wrong = invoice with { Totals = invoice.Totals with { LineNetTotal = 2810m, ChargeTotal = 3m } };

        var findings = FacturXPricing.VerifyLineAndChargeTotals(wrong);

        Assert.Equal(["BR-FXEXT-CO-10", "BR-FXEXT-CO-12"], findings.Select(item => item.RuleId));
        Assert.All(findings, item => Assert.Equal(IssueSeverity.Error, item.Severity));
        Assert.Equal(2810m, wrong.Totals.LineNetTotal);
        Assert.Equal(3m, wrong.Totals.ChargeTotal);
        var duplicate = invoice with { Charges = [invoice.Charges[0], invoice.Charges[0]] };
        Assert.Equal("BR-FXEXT-CO-12", Assert.Single(FacturXPricing.VerifyLineAndChargeTotals(duplicate)).RuleId);
    }

    [Fact]
    public void The_tolerance_counts_all_lines_and_both_charge_types()
    {
        var invoice = Example();
        var boundary = invoice with { Totals = invoice.Totals with { LineNetTotal = 1405.04m, ChargeTotal = 17.98m } };
        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(boundary));
        var beyond = invoice with { Totals = invoice.Totals with { LineNetTotal = 1404.95m, ChargeTotal = 18.03m } };
        Assert.Equal(2, FacturXPricing.VerifyLineAndChargeTotals(beyond).Count);
    }

    [Fact]
    public void A_fee_contributes_even_without_ordinary_charges()
    {
        var invoice = Example() with { Charges = [] };
        var fees = invoice with { Totals = invoice.Totals with { ChargeTotal = 15m } };
        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(fees));
        Assert.Equal("BR-FXEXT-CO-12", Assert.Single(FacturXPricing.VerifyLineAndChargeTotals(invoice)).RuleId);
        var missing = invoice with { Totals = invoice.Totals with { ChargeTotal = null } };
        Assert.Equal("BR-FXEXT-CO-12", Assert.Single(FacturXPricing.VerifyLineAndChargeTotals(missing)).RuleId);
        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(TestInvoices.Extended()));
    }

    [Fact]
    public void Round_the_two_charge_sums_separately_before_applying_the_tolerance()
    {
        var invoice = Example();
        var fractional = invoice with
        {
            Charges = [invoice.Charges[0] with { Amount = 2.995m }],
            LogisticsServiceCharges = [invoice.LogisticsServiceCharges[0] with { Amount = 14.995m }],
            Totals = invoice.Totals with { ChargeTotal = 18.02m },
        };

        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(fractional));
    }

    [Fact]
    public void Contributions_use_the_stored_line_amount_and_do_not_recalculate_from_a_price()
    {
        var invoice = Example();
        var detail = invoice.Lines[1] with { Id = "1", ParentLineId = null, NetAmount = 1405m };
        var stored = invoice with { Lines = [detail] };

        Assert.Empty(FacturXPricing.VerifyLineAndChargeTotals(stored));
        Assert.NotEqual(1405m, InvoiceCalculator.Calculate(stored).Totals.LineNetTotal);
    }

    [Fact]
    public void Other_profiles_keep_their_own_totals_checks()
    {
        var ordinary = TestInvoices.Simple();
        var extension = XRechnungInvoice.PrepareExtension(ordinary);
        foreach (var invoice in new[] { ordinary, extension })
        {
            Assert.Throws<ArgumentException>(() => FacturXPricing.VerifyLineAndChargeTotals(invoice));
            Assert.Empty(TotalsVerifier.Verify(invoice));
        }
    }

    private static Invoice Example()
    {
        var invoice = TestInvoices.Extended();
        var line = invoice.Lines[0];
        return InvoiceCalculator.Calculate(invoice with
        {
            Lines =
            [
                line with { SubtypeCode = LineSubtypeCodes.Group, NetAmount = 1405m },
                line with { Id = "2", ParentLineId = "1", SubtypeCode = LineSubtypeCodes.Detail },
                line with { Id = "3", Quantity = 1m, Price = new PriceDetails { NetPrice = 405m } },
                line with { Id = "4", SubtypeCode = LineSubtypeCodes.Information, NetAmount = 17m },
            ],
            Charges = [new DocumentAllowanceCharge { Amount = 3m, Reason = "Packing", VatCategoryCode = "S", VatRate = 19m }],
            LogisticsServiceCharges =
            [
                new LogisticsServiceCharge
                {
                    Amount = 15m, Description = "Delivery",
                    Taxes = [new LogisticsChargeVat { CategoryCode = "S", Rate = 19m }],
                },
            ],
        });
    }
}
