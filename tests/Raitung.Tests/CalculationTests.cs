using Raitung.Calculation;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class CalculationTests
{
    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("-0.005", "-0.01")]
    [InlineData("1.004", "1.00")]
    [InlineData("1.005", "1.01")]
    [InlineData("-1.005", "-1.01")]
    [InlineData("2.675", "2.68")]
    [InlineData("-0.004", "0.00")]
    [InlineData("100", "100.00")]
    public void Round_is_half_away_from_zero_with_two_decimals(string value, string expected)
    {
        var rounded = Amounts.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, rounded.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Round_never_returns_a_negative_zero()
    {
        var rounded = Amounts.Round(-0.001m);

        Assert.Equal(0, rounded.Scale - 2);
        Assert.Equal("0.00", rounded.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(decimal.IsNegative(rounded));
    }

    [Theory]
    [InlineData("0.5", "1")]
    [InlineData("-0.5", "0")]
    [InlineData("-12.5", "-12")]
    [InlineData("2.4999", "2")]
    public void XPathRound_rounds_halves_towards_positive_infinity(string value, string expected)
    {
        var parsed = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Amounts.XPathRound(parsed));
    }

    [Fact]
    public void Simple_invoice_totals()
    {
        var invoice = TestInvoices.Simple();

        Assert.Equal(1000.00m, invoice.Lines[0].NetAmount);
        Assert.Equal(
            new DocumentTotals
            {
                LineNetTotal = 1000.00m,
                TaxExclusiveTotal = 1000.00m,
                VatTotal = 190.00m,
                TaxInclusiveTotal = 1190.00m,
                AmountDue = 1190.00m,
            },
            invoice.Totals);
        Assert.Equal([new VatBreakdown { TaxableAmount = 1000.00m, TaxAmount = 190.00m, CategoryCode = "S", Rate = 19m }], invoice.VatBreakdown);
    }

    [Fact]
    public void XRechnung_extension_adds_signed_third_party_payments_to_only_the_amount_due()
    {
        var original = TestInvoices.Simple();
        var invoice = original with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            Totals = original.Totals with { PrepaidAmount = 20m, RoundingAmount = 0.01m },
            ThirdPartyPayments =
            [
                new ThirdPartyPayment { Type = "Fee", Amount = 50m, Description = "Survey" },
                new ThirdPartyPayment { Type = "Refund", Amount = -3.25m, Description = "Correction" },
            ],
        };

        var result = InvoiceCalculator.Calculate(invoice);

        Assert.Equal(invoice.Totals with { AmountDue = 1216.76m }, result.Totals);
        Assert.Equal(original.VatBreakdown, result.VatBreakdown);
        Assert.Equal(invoice.ThirdPartyPayments, result.ThirdPartyPayments);
        Assert.Empty(TotalsVerifier.Verify(result));
        var incorrect = result with { Totals = result.Totals with { AmountDue = 1170.01m } };
        Assert.Equal("BR-DEX-09", Assert.Single(TotalsVerifier.Verify(incorrect)).RuleId);
    }

    [Fact]
    public void Sub_lines_preserve_their_amounts_and_are_counted_through_their_parent()
    {
        var original = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        var parent = original.Lines[0];
        var child = new SubInvoiceLine { Id = "1.1", Item = parent.Item, VatCategoryCode = parent.VatCategoryCode, NetAmount = parent.NetAmount };
        var invoice = original with { Lines = [parent with { SubLines = [child] }] };

        var result = InvoiceCalculator.Calculate(invoice);

        Assert.Equal(original.Totals, result.Totals);
        Assert.Equal(original.VatBreakdown, result.VatBreakdown);
        Assert.Equal(child, Assert.Single(result.Lines[0].SubLines));
        Assert.Empty(TotalsVerifier.Verify(result));
    }

    [Fact]
    public void Several_rates_with_allowances_and_charges()
    {
        var invoice = TestInvoices.MultiRate();

        // Line 1: 3 × 19.99 = 59.97, minus 5 % of 59.97 = 2.9985 → 3.00.
        Assert.Equal(3.00m, invoice.Lines[0].Allowances[0].Amount);
        Assert.Equal(56.97m, invoice.Lines[0].NetAmount);
        // Line 2: 1.5 × 33.33 = 49.995 → 50.00 (midpoint away from zero), plus a charge of 2.50.
        Assert.Equal(52.50m, invoice.Lines[1].NetAmount);
        // Line 3: a unit price with three decimals.
        Assert.Equal(24.69m, invoice.Lines[2].NetAmount);
        Assert.Equal(80.00m, invoice.Lines[3].NetAmount);
        Assert.Equal(2.50m, invoice.Allowances[0].Amount);

        Assert.Equal(
            [
                new VatBreakdown { TaxableAmount = 79.16m, TaxAmount = 15.04m, CategoryCode = "S", Rate = 19m },
                new VatBreakdown { TaxableAmount = 57.40m, TaxAmount = 4.02m, CategoryCode = "S", Rate = 7m },
                new VatBreakdown { TaxableAmount = 80.00m, TaxAmount = 0.00m, CategoryCode = "Z", Rate = 0m },
            ],
            invoice.VatBreakdown);

        Assert.Equal(
            new DocumentTotals
            {
                LineNetTotal = 214.16m,
                AllowanceTotal = 2.50m,
                ChargeTotal = 4.90m,
                TaxExclusiveTotal = 216.56m,
                VatTotal = 19.06m,
                TaxInclusiveTotal = 235.62m,
                PrepaidAmount = 50m,
                RoundingAmount = -0.01m,
                AmountDue = 185.61m,
            },
            invoice.Totals);
    }

    [Fact]
    public void Credit_note_with_negative_amounts_mirrors_an_invoice()
    {
        var invoice = TestInvoices.CreditNote();

        // −0.125 rounds away from zero to −0.13; XPath round() would give −0.12.
        Assert.Equal(-0.13m, invoice.Lines[0].NetAmount);
        Assert.Equal(
            [
                new VatBreakdown { TaxableAmount = -200.13m, TaxAmount = -38.02m, CategoryCode = "S", Rate = 19m },
                new VatBreakdown { TaxableAmount = -10.00m, TaxAmount = 0.00m, CategoryCode = "Z", Rate = 0m },
            ],
            invoice.VatBreakdown);
        Assert.False(decimal.IsNegative(invoice.VatBreakdown[1].TaxAmount!.Value));
        Assert.Equal(-210.13m, invoice.Totals.TaxExclusiveTotal);
        Assert.Equal(-248.15m, invoice.Totals.TaxInclusiveTotal);
        Assert.Equal(-248.15m, invoice.Totals.AmountDue);

        var mirrored = InvoiceCalculator.Calculate(invoice with
        {
            Lines = invoice.Lines.Select(line => line with { Quantity = -line.Quantity }).ToValueList(),
        });
        Assert.Equal(-invoice.Totals.AmountDue, mirrored.Totals.AmountDue);
    }

    [Theory]
    [InlineData("0.99", "5.5", "0.05")] // 0.05445
    [InlineData("1.00", "5.5", "0.06")] // 0.055
    [InlineData("1.01", "5.5", "0.06")] // 0.05555
    [InlineData("0.49", "19", "0.09")] // 0.0931
    [InlineData("0.50", "19", "0.10")] // 0.095
    [InlineData("100.00", "0.0049", "0.00")] // 0.0049
    [InlineData("100.00", "0.0050", "0.01")] // 0.005
    [InlineData("100.00", "0.0051", "0.01")] // 0.0051
    public void Tax_is_rounded_once_at_the_half_cent_and_a_credit_mirrors_it(string taxable, string rate, string tax)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var sign in new[] { 1m, -1m })
        {
            var line = TestInvoices.Simple().Lines[0] with
            {
                Quantity = sign,
                Price = new PriceDetails { NetPrice = decimal.Parse(taxable, invariant) },
                VatRate = decimal.Parse(rate, invariant),
            };

            var result = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [line], VatBreakdown = [] });

            Assert.Equal(sign * decimal.Parse(tax, invariant), Assert.Single(result.VatBreakdown).TaxAmount);
        }
    }

    [Fact]
    public void The_VAT_total_adds_the_rounded_tax_of_each_group()
    {
        // 7 % of 0.07 is 0.0049. The tax on both groups together would round to 0.01.
        var line = TestInvoices.Simple().Lines[0] with { Quantity = 1m, Price = new PriceDetails { NetPrice = 0.07m }, VatRate = 7m };

        var result = InvoiceCalculator.Calculate(TestInvoices.Simple() with
        {
            Lines = [line, line with { VatCategoryCode = VatCategoryCodes.CanaryIslands }],
            VatBreakdown = [],
        });

        Assert.Equal([0m, 0m], result.VatBreakdown.Select(entry => entry.TaxAmount));
        Assert.Equal(0m, result.Totals.VatTotal);
        Assert.Equal(0.14m, result.Totals.AmountDue);
    }

    [Fact]
    public void Price_base_quantity_divides_the_price()
    {
        var line = new InvoiceLine
        {
            Id = "1",
            Quantity = 250m,
            Price = new PriceDetails { NetPrice = 12.99m, BaseQuantity = 100m },
            VatCategoryCode = "S",
            VatRate = 19m,
            Item = new Item { Name = "Screws" },
        };

        Assert.Equal(32.48m, InvoiceCalculator.CalculateLineNetAmount(line));
    }

    [Fact]
    public void A_price_base_quantity_of_zero_is_rejected()
    {
        var line = new InvoiceLine
        {
            Id = "7",
            Quantity = 1m,
            Price = new PriceDetails { NetPrice = 1m, BaseQuantity = 0m },
            VatCategoryCode = "S",
            Item = new Item { Name = "X" },
        };

        var exception = Assert.Throws<ArgumentException>(() => InvoiceCalculator.CalculateLineNetAmount(line));
        Assert.Contains("'7'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exemption_reasons_of_the_input_are_kept()
    {
        var invoice = TestInvoices.ReverseCharge();

        var entry = Assert.Single(invoice.VatBreakdown);
        Assert.Equal("AE", entry.CategoryCode);
        Assert.Equal(1000.00m, entry.TaxableAmount);
        Assert.Equal(0.00m, entry.TaxAmount);
        Assert.Equal("Reverse charge", entry.ExemptionReason);
        Assert.Equal("VATEX-EU-AE", entry.ExemptionReasonCode);
    }

    [Fact]
    public void A_line_exemption_reason_outside_extended_does_not_reach_the_breakdown()
    {
        var invoice = TestInvoices.ReverseCharge();
        var line = invoice.Lines[0] with { VatExemptionReason = "Line reason", VatExemptionReasonCode = "VATEX-EU-IC" };
        var lines = invoice with { Lines = [line, line with { Id = "2", VatExemptionReason = "Another reason" }] };

        var kept = Assert.Single(InvoiceCalculator.Calculate(lines).VatBreakdown);
        Assert.Equal(("Reverse charge", "VATEX-EU-AE", 2000.00m), (kept.ExemptionReason, kept.ExemptionReasonCode, kept.TaxableAmount));

        var created = Assert.Single(InvoiceCalculator.Calculate(lines with { VatBreakdown = [] }).VatBreakdown);
        Assert.Equal((null, null, 2000.00m), (created.ExemptionReason, created.ExemptionReasonCode, created.TaxableAmount));

        // After a change from EXTENDED, entries split by reason become one. Neither reason explains all of it.
        var entry = invoice.VatBreakdown[0];
        var split = lines with { VatBreakdown = [entry, entry with { ExemptionReason = "Another reason" }] };
        var merged = Assert.Single(InvoiceCalculator.Calculate(split).VatBreakdown);
        Assert.Equal((null, null, 2000.00m), (merged.ExemptionReason, merged.ExemptionReasonCode, merged.TaxableAmount));
        var equal = Assert.Single(InvoiceCalculator.Calculate(lines with { VatBreakdown = [entry, entry] }).VatBreakdown);
        Assert.Equal("Reverse charge", equal.ExemptionReason);
    }

    [Fact]
    public void Categories_without_rate_split_have_one_breakdown_entry()
    {
        var invoice = InvoiceCalculator.Calculate(TestInvoices.Simple() with
        {
            Lines =
            [
                TestInvoices.Simple().Lines[0] with { VatCategoryCode = VatCategoryCodes.OutsideScope, VatRate = null },
                TestInvoices.Simple().Lines[0] with { Id = "2", VatCategoryCode = VatCategoryCodes.OutsideScope, VatRate = null },
            ],
        });

        var entry = Assert.Single(invoice.VatBreakdown);
        Assert.Equal(new VatBreakdown { TaxableAmount = 2000.00m, TaxAmount = 0.00m, CategoryCode = "O" }, entry);
    }

    [Fact]
    public void A_new_XRechnung_outside_scope_breakdown_has_zero_rate_only_at_the_header()
    {
        var invoice = XRechnungInvoices.Simple();
        var line = invoice.Lines[0] with { VatCategoryCode = VatCategoryCodes.OutsideScope, VatRate = null };
        foreach (var profile in new[]
        {
            XRechnungInvoice.Profile.SpecificationIdentifier,
            XRechnungInvoice.ExtensionSpecificationIdentifier,
            XRechnungInvoice.CvdSpecificationIdentifier,
        })
        {
            var calculated = InvoiceCalculator.Calculate(invoice with
            {
                SpecificationIdentifier = profile,
                Lines = [line, line with { Id = "2" }],
                VatBreakdown = [],
            });

            var entry = Assert.Single(calculated.VatBreakdown);
            Assert.Equal(VatCategoryCodes.OutsideScope, entry.CategoryCode);
            Assert.Equal(0m, entry.Rate);
            Assert.Equal(2000m, entry.TaxableAmount);
            Assert.Equal(0m, entry.TaxAmount);
            Assert.Equal(2000m, calculated.Totals.AmountDue);
            Assert.All(calculated.Lines, item => Assert.Null(item.VatRate));
            Assert.Equal(calculated, InvoiceCalculator.Calculate(calculated));
        }
    }

    [Fact]
    public void XRechnung_does_not_infer_zero_for_a_missing_standard_rate()
    {
        var invoice = XRechnungInvoices.Simple();
        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));

        var missing = invoice with { Lines = [invoice.Lines[0] with { VatRate = null }] };
        var calculated = InvoiceCalculator.Calculate(missing);

        Assert.Null(Assert.Single(calculated.VatBreakdown).Rate);
        Assert.Contains(XRechnungInvoice.Check(calculated), issue => issue.RuleId == "BR-DE-14");
    }

    [Fact]
    public void A_document_allowance_without_category_is_rejected()
    {
        var invoice = TestInvoices.Simple() with { Allowances = [new DocumentAllowanceCharge { Amount = 1m }] };

        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(invoice));
    }

    [Fact]
    public void The_full_fixture_is_consistent_with_the_calculator()
    {
        var full = TestInvoices.Full();

        Assert.Equal(full, InvoiceCalculator.Calculate(full));
    }

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Every_computed_amount_has_at_most_two_decimals(string name)
    {
        var invoice = TestInvoices.Generated[name]();
        var amounts = new List<decimal?>
        {
            invoice.Totals.LineNetTotal, invoice.Totals.AllowanceTotal, invoice.Totals.ChargeTotal,
            invoice.Totals.TaxExclusiveTotal, invoice.Totals.VatTotal, invoice.Totals.TaxInclusiveTotal,
            invoice.Totals.AmountDue,
        };
        amounts.AddRange(invoice.Lines.Select(line => (decimal?)line.NetAmount));
        amounts.AddRange(invoice.VatBreakdown.SelectMany(entry => new[] { entry.TaxableAmount, entry.TaxAmount }));
        amounts.AddRange(invoice.Allowances.Concat(invoice.Charges).Select(item => (decimal?)item.Amount));

        foreach (var amount in amounts.OfType<decimal>())
        {
            Assert.Equal(amount, Math.Round(amount, 2));
            Assert.False(amount == 0m && decimal.IsNegative(amount), "negative zero");
        }
    }

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Computed_invoices_satisfy_BR_CO_10_to_17(string name)
    {
        Assert.Empty(TotalsVerifier.Verify(TestInvoices.Generated[name]()));
    }
}
