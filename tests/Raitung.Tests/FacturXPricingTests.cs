using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class FacturXPricingTests
{
    [Fact]
    public void The_applied_price_alone_drives_the_net_method()
    {
        var invoice = TestInvoices.Adjustments();
        var line = invoice.Lines[0];
        Assert.Equal(492m, InvoiceCalculator.CalculateLineNetAmount(line));
        Assert.Equal(98.4m, FacturXPricing.CalculateEffectiveNetPrice(line));
        Assert.Equal(585.48m, FacturXPricing.CalculateLineAmountIncludingVat(line));
        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
        Assert.Empty(FacturXPricing.VerifyVatInclusive(invoice));

        var decrease = TestInvoices.PriceDecrease();
        var change = decrease.Lines[0];
        Assert.Equal(-500m, change.NetAmount);
        Assert.Equal(-595m, decrease.Totals.TaxInclusiveTotal);
        Assert.Empty(FacturXPricing.VerifyPrices(change));
        var wrong = change.Price with { NetPrice = -99m, GrossPrice = -99m, EffectiveNetPrice = new EffectiveNetPrice { Amount = -50m } };
        var findings = FacturXPricing.VerifyPrices(change with { Price = wrong });
        Assert.Equal(2, findings.Count(issue => issue.RuleId == "BR-FXEXT-15"));
        Assert.Contains(findings, issue => issue.RuleId == "BR-FX-01");
        Assert.Empty(FacturXPricing.VerifyPrices(TestInvoices.OptionalPrices().Lines[0]));
    }

    [Fact]
    public void Bases_are_positive_and_use_the_invoiced_unit()
    {
        var line = TestInvoices.Adjustments().Lines[0];
        foreach (var basis in new[] { -2m, 0m })
        {
            var broken = line with { Price = line.Price with { BaseQuantity = basis } };
            Assert.Throws<ArgumentException>(() => InvoiceCalculator.CalculateLineNetAmount(broken));
            Assert.Throws<ArgumentException>(() => FacturXPricing.CalculateLineAmountIncludingVat(broken));
            Assert.Contains(FacturXPricing.VerifyPrices(broken), issue => issue.RuleId == "BR-FX-07");
        }

        foreach (var unit in new[] { null, "C62" })
        {
            var broken = line with { Price = line.Price with { BaseQuantityUnitCode = unit } };
            Assert.Contains(FacturXPricing.VerifyPrices(broken), issue => issue.RuleId == "BR-FX-02" && issue.Severity == IssueSeverity.Error);
        }
    }

    [Fact]
    public void Changes_need_the_same_basis_but_historical_prices_can_have_their_own_VAT_rate()
    {
        var change = TestInvoices.PriceDecrease().Lines[0];
        var prices = change.Price.NetPriceVariations;
        var price = change.Price with { NetPriceVariations = [prices[1] with { BaseQuantity = 4m }, prices[0]] };
        Assert.Contains(FacturXPricing.VerifyPrices(change with { Price = price }), issue => issue.RuleId == "BR-FXEXT-15");
        var old = new NetPriceVariation
        {
            TypeCode = PriceTypeCodes.OldPrice, Amount = 80m, Vat = new PriceVat { CategoryCode = "S", Rate = 7m, PriceIncludingVat = 85.60m },
        };
        var oldGross = new GrossPriceVariation
        {
            TypeCode = PriceTypeCodes.OldPrice, Amount = 90m, PriceIncludingVat = 96.30m,
            Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 10m, AmountIncludingVat = 10.70m }],
        };
        var historical = new PriceDetails { NetPrice = 100m, NetPriceVariations = [old], GrossPriceVariations = [oldGross] };
        Assert.Empty(FacturXPricing.VerifyPrices(change with { Price = historical }));
        var difference = new PriceDetails
        {
            NetPrice = 10m,
            NetPriceVariations = [old with { Amount = 1e-28m, Vat = null }, new NetPriceVariation { TypeCode = PriceTypeCodes.NewPrice, Amount = 10m }],
        };
        Assert.Equal("BR-FXEXT-15", Assert.Single(FacturXPricing.VerifyPrices(change with { Price = difference })).RuleId);
    }

    [Fact]
    public void An_effective_price_must_express_the_unit_price_even_for_a_small_quantity()
    {
        var price = new PriceDetails { NetPrice = 10m, EffectiveNetPrice = new EffectiveNetPrice { Amount = 5m } };
        var line = TestInvoices.Extended().Lines[0] with { Quantity = 0.001m, NetAmount = 0.01m, Price = price };
        Assert.Equal(10m, FacturXPricing.CalculateEffectiveNetPrice(line));
        Assert.Contains(FacturXPricing.VerifyPrices(line), issue => issue.RuleId == "BR-FXEXT-16");
        var zero = line with { Quantity = 0m };
        Assert.Throws<ArgumentException>(() => FacturXPricing.CalculateEffectiveNetPrice(zero));
        Assert.Contains(FacturXPricing.VerifyPrices(zero), issue => issue.RuleId == "BR-FXEXT-16");
        var recurring = line with
        {
            Quantity = -3m, NetAmount = 1m,
            Price = price with { EffectiveNetPrice = new EffectiveNetPrice { Amount = -0.33333333m } },
        };
        Assert.Equal(-1m / 3m, FacturXPricing.CalculateEffectiveNetPrice(recurring));
        Assert.Empty(FacturXPricing.VerifyPrices(recurring));
        var adjusted = TestInvoices.Adjustments().Lines[0];
        var noBasis = adjusted with { Price = adjusted.Price with { EffectiveNetPrice = new EffectiveNetPrice { Amount = 98.40m } } };
        Assert.Equal(98.40m, FacturXPricing.CalculateEffectiveNetPrice(noBasis));
        Assert.Equal("BR-FX-01", Assert.Single(FacturXPricing.VerifyPrices(noBasis)).RuleId);
    }

    [Fact]
    public void Calculate_first_and_round_only_at_the_prescribed_boundary()
    {
        foreach (var sign in new[] { -1m, 1m })
        {
            Check(sign * 13.455m, 1m, 1m, sign * 13.46m);
            Check(sign * 7.9049999999999999999999999999m, 2m, 2m, sign * 7.90m);
            Check(sign * 1e-14m, 1e-15m, 1e-28m, sign * 0.10m);
            Check(sign * 1e20m, 1e20m, 1e22m, sign * 1e18m);
            var line = One(sign * 1.005m, 1m, 1m) with
            {
                Allowances = [new LineAllowanceCharge { Amount = sign * 2m, AmountIncludingVat = sign * 2m }],
            };
            Assert.Equal(-sign * 1m, FacturXPricing.CalculateLineAmountIncludingVat(line));
            Assert.Equal(-sign * 0.99m, InvoiceCalculator.CalculateLineNetAmount(line));
        }

        static void Check(decimal amount, decimal quantity, decimal basis, decimal expected)
        {
            var line = One(amount, quantity, basis);
            Assert.Equal(expected, FacturXPricing.CalculateLineAmountIncludingVat(line));
            Assert.Equal(expected, InvoiceCalculator.CalculateLineNetAmount(line));
        }

        static InvoiceLine One(decimal amount, decimal quantity, decimal basis) => TestInvoices.Extended().Lines[0] with
        {
            Quantity = quantity,
            Price = new PriceDetails { NetPrice = amount, BaseQuantity = basis, NetPriceVat = new PriceVat { PriceIncludingVat = amount } },
        };
    }

    [Fact]
    public void High_precision_percentages_do_not_round_intermediate_products()
    {
        const decimal percent = 7.9024999999999999999999999999m;
        var invoice = TestInvoices.Extended();
        var line = invoice.Lines[0] with
        {
            Quantity = 2m, VatRate = percent,
            Allowances = [new LineAllowanceCharge { BaseAmount = 200m, Percentage = percent }],
        };
        var result = InvoiceCalculator.Calculate(invoice with
        {
            Lines = [line],
            Charges = [new DocumentAllowanceCharge { BaseAmount = 200m, Percentage = percent, VatCategoryCode = "S", VatRate = percent }],
        });
        Assert.Equal(15.80m, result.Lines[0].Allowances[0].Amount);
        Assert.Equal(15.80m, result.Charges[0].Amount);
        Assert.Equal(15.80m, result.Totals.VatTotal);
    }

    [Fact]
    public void Supplied_price_precision_can_exceed_that_of_the_expected_value()
    {
        var invoice = TestInvoices.Rounding();
        var line = invoice.Lines[0];
        var price = line.Price with { NetPrice = 1.2345678901234567890123456789m };
        var wrong = line with { Price = price };
        Assert.Equal("BR-FXEXT-26", Assert.Single(FacturXPricing.VerifyPrices(wrong)).RuleId);
        Assert.Contains(FacturXPricing.VerifyVatInclusive(invoice with { Lines = [wrong] }), issue => issue.RuleId == "BR-FXEXT-26");
        var converted = line.Price with
        {
            GrossPrice = 16.79831933m,
            GrossPriceIncludingVat = 19.99m,
            Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 8.40336134m, AmountIncludingVat = 10m }],
        };
        Assert.Empty(FacturXPricing.VerifyPrices(line with { Price = converted }));
    }

    [Fact]
    public void A_gross_price_adjustment_is_counted_once_and_its_supplied_VAT_pair_is_checked()
    {
        var line = TestInvoices.Adjustments().Lines[0];
        var price = line.Price;
        var wrong = price.Adjustments.Select(item => item with { AmountIncludingVat = 0m }).ToValueList();
        var inconsistent = line with { Price = price with { Adjustments = wrong } };
        Assert.Equal(492m, InvoiceCalculator.CalculateLineNetAmount(inconsistent));
        Assert.Equal(585.48m, FacturXPricing.CalculateLineAmountIncludingVat(inconsistent));
        Assert.Equal(5, FacturXPricing.VerifyPrices(inconsistent).Count(issue => issue.RuleId == "BR-FXEXT-26"));
        var old = TestInvoices.BothReleases().Lines[0];
        Assert.Empty(FacturXPricing.VerifyPrices(old));
        Assert.NotEmpty(FacturXPricing.VerifyPrices(old with { Price = old.Price with { GrossPrice = 999m } }));
        Assert.NotEmpty(FacturXPricing.VerifyPrices(old with { Price = old.Price with { Adjustments = [], PriceDiscount = 999m } }));
    }

    [Fact]
    public void An_isolated_amount_does_not_select_the_inclusive_method_or_supply_missing_values()
    {
        var invoice = TestInvoices.BothReleases();
        var line = invoice.Lines[0];
        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
        Assert.Empty(FacturXPricing.VerifyPrices(line));
        Assert.Throws<ArgumentException>(() => FacturXPricing.CalculateLineAmountIncludingVat(line));
        Assert.Contains(FacturXPricing.VerifyVatInclusive(invoice), issue => issue.RuleId == "BR-FXEXT-18");
        Assert.Throws<ArgumentException>(() => FacturXPricing.VerifyVatInclusive(TestInvoices.Simple()));
        var adjusted = TestInvoices.Adjustments().Lines[0];
        var partial = adjusted with { Charges = [new LineAllowanceCharge { Amount = 2m }] };
        Assert.Throws<ArgumentException>(() => FacturXPricing.CalculateLineAmountIncludingVat(partial));
    }

    [Fact]
    public void Each_VAT_split_method_is_recognized_without_a_blanket_one_cent_tolerance()
    {
        Assert.Empty(FacturXPricing.VerifyVatInclusive(TestInvoices.Rounding()));
        foreach (var sign in new[] { -1m, 1m })
        {
            // 9.99 at 19% yields 1.60 as the residual but 1.59 on the rounded 8.39 base.
            Split(19m, 9.99m, 8.39m, 1.59m);
            Split(19m, 9.99m, 8.39m, 1.60m);
            Split(19m, 9.99m, 8.40m, 1.59m, valid: false);
            // 0.03 at 20% gives 0.025 and 0.005 unrounded. Either value may be the residual.
            Split(20m, 0.03m, 0.02m, 0.01m);
            Split(20m, 0.03m, 0.03m, 0m);
            Split(20m, 0.03m, 0.03m, 0.01m);
            Split(20m, 0.03m, 0.02m, 0m, valid: false);

            void Split(decimal rate, decimal amount, decimal net, decimal tax, bool valid = true)
            {
                var invoice = TestInvoices.Rounding();
                var lineNet = (rate == 19m ? 8.39m : 0.03m) * sign;
                var price = new PriceDetails { NetPrice = sign * amount / (1 + (rate / 100)), NetPriceVat = new PriceVat { PriceIncludingVat = sign * amount } };
                var sample = invoice with
                {
                    Lines = [invoice.Lines[0] with { NetAmount = lineNet, AmountIncludingVat = amount * sign, Price = price, VatRate = rate }],
                    VatBreakdown = [invoice.VatBreakdown[0] with { Rate = rate, TaxableAmountIncludingVat = amount * sign, TaxableAmount = net * sign, TaxAmount = tax * sign }],
                    Totals = invoice.Totals with { LineNetTotal = lineNet, TaxExclusiveTotal = net * sign, TaxInclusiveTotal = amount * sign, VatTotal = tax * sign },
                };
                var issues = FacturXPricing.VerifyVatInclusive(sample);
                if (valid)
                {
                    Assert.Empty(issues);
                }
                else
                {
                    Assert.Contains(issues, issue => issue.RuleId == "BR-FXEXT-22");
                }
            }
        }
    }

    [Fact]
    public void Only_detail_and_unspecified_lines_contribute_and_each_rate_is_converted_separately()
    {
        var invoice = TestInvoices.Adjustments();
        var line = invoice.Lines[0];
        var group = line with { Id = "G", SubtypeCode = LineSubtypeCodes.Group, NetAmount = 592m, AmountIncludingVat = 692.48m };
        var detail = line with { ParentLineId = "G", SubtypeCode = LineSubtypeCodes.Detail };
        var second = TestInvoices.Extended().Lines[0] with
        {
            Id = "2", Quantity = 1m, NetAmount = 100m, VatRate = 7m, AmountIncludingVat = 107m,
            Price = new PriceDetails { NetPrice = 100m, NetPriceVat = new PriceVat { PriceIncludingVat = 107m } },
        };
        var mixed = invoice with
        {
            Lines = [group, detail, second, group with { Id = "I", SubtypeCode = LineSubtypeCodes.Information }],
            VatBreakdown = [invoice.VatBreakdown[0], new VatBreakdown { CategoryCode = "S", Rate = 7m, TaxableAmount = 100m, TaxableAmountIncludingVat = 107m, TaxAmount = 7m }],
            Totals = invoice.Totals with { LineNetTotal = 592m, TaxExclusiveTotal = 594m, VatTotal = 100.86m, TaxInclusiveTotal = 694.86m, AmountDue = 694.86m },
        };
        Assert.Equal(mixed, InvoiceCalculator.Calculate(mixed));
        Assert.Empty(FacturXPricing.VerifyVatInclusive(mixed));
        Assert.Null(Assert.Single(InvoiceCalculator.Calculate(invoice with
        {
            VatBreakdown = [invoice.VatBreakdown[0] with { Rate = 7m }],
        }).VatBreakdown).TaxableAmountIncludingVat);
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(mixed with { Lines = [group with { SubtypeCode = "?" }] }));
    }

    [Fact]
    public void Exemptions_at_the_same_rate_keep_the_amounts_assigned_to_their_own_breakdown()
    {
        var invoice = TestInvoices.ExemptionGroups();
        Assert.Empty(FacturXPricing.VerifyVatInclusive(invoice));
        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
        var calculated = InvoiceCalculator.Calculate(invoice with { VatBreakdown = [] });
        Assert.Equal([18m, 31m], calculated.VatBreakdown.Select(entry => entry.TaxableAmount));
        Assert.All(calculated.VatBreakdown, entry => Assert.Null(entry.TaxableAmountIncludingVat));
        var replaced = invoice with
        {
            VatBreakdown = [invoice.VatBreakdown[0] with { CategoryCode = "G", ExemptionReason = "Export" }],
        };
        Assert.Equal(calculated.VatBreakdown, InvoiceCalculator.Calculate(replaced).VatBreakdown);
        Assert.Equal(["Exemption A", "Exemption B"], calculated.VatBreakdown.Select(entry => entry.ExemptionReason));
        var whitespace = invoice with { Lines = [invoice.Lines[0] with { VatExemptionReason = "  Exemption\t  A  " }, invoice.Lines[1]] };
        Assert.Equal(whitespace, InvoiceCalculator.Calculate(whitespace));
        Assert.Empty(FacturXPricing.VerifyVatInclusive(whitespace));
        var ambiguous = invoice with { Allowances = [invoice.Allowances[0] with { VatExemptionReason = null }] };
        Assert.Contains(FacturXPricing.VerifyVatInclusive(ambiguous), issue => issue.RuleId == "BR-FXEXT-25");
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(ambiguous));
        var first = invoice.VatBreakdown[0];
        var second = invoice.VatBreakdown[1];
        var swapped = invoice with { VatBreakdown = [first with { TaxableAmountIncludingVat = 31m }, second with { TaxableAmountIncludingVat = 18m }] };
        Assert.Equal(2, FacturXPricing.VerifyVatInclusive(swapped).Count(issue => issue.RuleId == "BR-FXEXT-21"));
    }

    [Fact]
    public void Outside_scope_lines_without_a_rate_and_logistics_with_zero_rate_share_one_breakdown()
    {
        var invoice = TestInvoices.ExemptionGroups();
        var line = invoice.Lines[0] with
        {
            VatCategoryCode = "O", VatRate = null,
            Price = new PriceDetails { NetPrice = 20m, NetPriceVat = new PriceVat { CategoryCode = "O", Rate = 0m, PriceIncludingVat = 20m } },
        };
        var fee = new LogisticsServiceCharge
        {
            Amount = 2m, Description = "Dispatch",
            Taxes = [new LogisticsChargeVat { CategoryCode = "O", Rate = 0m, ExemptionReason = line.VatExemptionReason, AmountIncludingVat = 2m }],
        };
        foreach (var rate in new decimal?[] { null, 0m })
        {
            var sample = invoice with
            {
                Lines = [line], Allowances = [], Charges = [], LogisticsServiceCharges = [fee],
                VatBreakdown = [invoice.VatBreakdown[0] with { CategoryCode = "O", Rate = rate, TaxableAmount = 22m, TaxableAmountIncludingVat = 22m }],
                Totals = new DocumentTotals { LineNetTotal = 20m, ChargeTotal = 2m, TaxExclusiveTotal = 22m, VatTotal = 0m, TaxInclusiveTotal = 22m, AmountDue = 22m },
            };
            Assert.Empty(FacturXPricing.VerifyVatInclusive(sample));
            Assert.Equal(sample, InvoiceCalculator.Calculate(sample));
            var fresh = InvoiceCalculator.Calculate(sample with { VatBreakdown = [] });
            Assert.Equal(22m, Assert.Single(fresh.VatBreakdown).TaxableAmount);
        }
    }

    [Fact]
    public void The_complete_method_checks_the_contributing_terms_and_document_totals()
    {
        var invoice = TestInvoices.Adjustments();
        var line = invoice.Lines[0];
        var vat = invoice.VatBreakdown[0];
        var fee = invoice.LogisticsServiceCharges[0];
        var totals = invoice.Totals;
        Check(invoice with { Lines = [line with { AmountIncludingVat = null }] }, "BR-FXEXT-25");
        Check(invoice with { Lines = [line with { NetAmount = 0m }] }, "BR-FXEXT-19");
        Check(invoice with { Charges = [invoice.Charges[0] with { Amount = 0m }] }, "BR-FXEXT-20");
        Check(invoice with { Allowances = [invoice.Allowances[0] with { AmountIncludingVat = null }] }, "BR-FXEXT-25");
        Check(invoice with { LogisticsServiceCharges = [fee with { Taxes = [fee.Taxes[0] with { AmountIncludingVat = null }] }] }, "BR-FXEXT-25");
        Check(invoice with { VatBreakdown = [vat with { TaxableAmountIncludingVat = 587.85m }] }, "BR-FXEXT-21");
        Check(invoice with { VatBreakdown = [vat with { TaxAmount = 93.85m }] }, "BR-FXEXT-22");
        Check(invoice with { VatBreakdown = [vat, vat] }, "BR-FXEXT-25");
        Check(invoice with { Totals = totals with { TaxInclusiveTotal = 587.87m } }, "BR-FXEXT-23");
        Check(invoice with { Totals = totals with { TaxExclusiveTotal = 494.05m } }, "BR-FXEXT-24");
        Check(invoice with { Totals = totals with { LineNetTotal = 492.02m } }, "BR-FXEXT-CO-10");
        Assert.Equal(IssueSeverity.Error, Assert.Single(FacturXPricing.VerifyVatInclusive(invoice with
        {
            Totals = totals with { LineNetTotal = 492.02m },
        })).Severity);
        Check(invoice with { Totals = totals with { AllowanceTotal = 2.02m } }, "BR-FXEXT-CO-11");
        Check(invoice with { Totals = totals with { ChargeTotal = 4.03m } }, "BR-FXEXT-CO-12");
        Assert.Empty(FacturXPricing.VerifyVatInclusive(invoice with
        {
            Totals = totals with { LineNetTotal = 492.01m, AllowanceTotal = 2.01m, ChargeTotal = 4.02m, TaxExclusiveTotal = 494.04m },
        }));
        var ambiguous = invoice with { LogisticsServiceCharges = [fee with { Taxes = [fee.Taxes[0], fee.Taxes[0]] }] };
        Check(ambiguous, "BR-FXEXT-25");
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(ambiguous));
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(invoice with { VatBreakdown = [vat, vat] }));

        static void Check(Invoice sample, string rule) => Assert.Contains(FacturXPricing.VerifyVatInclusive(sample), issue => issue.RuleId == rule);
    }
}
