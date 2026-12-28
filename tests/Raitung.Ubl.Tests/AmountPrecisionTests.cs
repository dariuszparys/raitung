using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

public sealed class AmountPrecisionTests
{
    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void The_extra_zero_in_a_balanced_prepayment_reaches_both_writers(string type)
    {
        var original = TestInvoices.Simple() with { TypeCode = type };
        Invoice Prepaid(decimal value) => InvoiceCalculator.Calculate(original with
        {
            Totals = original.Totals with { PrepaidAmount = value },
        });

        var control = Prepaid(10.00m);
        var invoice = Prepaid(10.000m);
        Assert.Empty(TotalsVerifier.Verify(invoice));
        Assert.Empty(InvoiceComparer.Compare(control, invoice));
        Assert.Empty(CiiWriter.Preview(invoice).Findings);
        Assert.Empty(UblWriter.Preview(invoice).Findings);
        Assert.Empty(AmountPrecision.CheckCii(control));
        Assert.Empty(AmountPrecision.CheckUbl(control));
        var cii = CiiWriter.ToBytes(invoice);
        var ubl = UblWriter.ToBytes(invoice);
        Assert.Equal("10.000", Text(cii, "TotalPrepaidAmount"));
        Assert.Equal("10.000", Text(ubl, "PrepaidAmount"));
        Assert.Equal("10.00", Text(CiiWriter.ToBytes(control), "TotalPrepaidAmount"));
        Assert.Equal("10.00", Text(UblWriter.ToBytes(control), "PrepaidAmount"));

        var c = Assert.Single(AmountPrecision.CheckCii(invoice));
        var u = Assert.Single(AmountPrecision.CheckUbl(invoice));
        Assert.Equal(["BR-DEC-16"], c.RuleIds);
        Assert.Equal(["BR-DEC-16", "UBL-DT-01"], u.RuleIds);
        foreach (var finding in new[] { c, u })
        {
            Assert.Equal(new InvoiceField("Totals.PrepaidAmount", "BT-113"), finding.Field);
            Assert.Equal(10.000m, finding.Value);
            Assert.Equal(3, finding.Value.Scale);
            Assert.Equal(3, finding.EmittedDecimalPlaces);
            Assert.Equal(2, finding.AllowedDecimalPlaces);
            Assert.DoesNotContain("10", finding.ToString(), StringComparison.Ordinal);
        }

        Assert.NotEqual(c, Assert.Single(AmountPrecision.CheckCii(Prepaid(10.0000m))));
        Assert.Equal(3, invoice.Totals.PrepaidAmount!.Value.Scale);
        Assert.Equal(cii, CiiWriter.ToBytes(invoice));
        Assert.Equal(ubl, UblWriter.ToBytes(invoice));
        Assert.Empty(TotalsVerifier.Verify(invoice));
        AssertRules(invoice);
        AssertValid(control);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Repeated_line_amounts_keep_their_occurrence_sign_and_scale(string type)
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0];
        var invoice = sample with
        {
            TypeCode = type,
            Lines =
            [
                line, line with { Id = "2", NetAmount = 1000.000m }, line with { Id = "3", NetAmount = 1000.001m },
                line with { Id = "4", NetAmount = -0.0010m }, line with { Id = "5", NetAmount = -0.000m },
            ],
        };

        foreach (var results in new[] { AmountPrecision.CheckCii(invoice), AmountPrecision.CheckUbl(invoice) })
        {
            Assert.Equal(4, results.Count);
            for (var index = 0; index < results.Count; index++)
            {
                var finding = results[index];
                var amount = invoice.Lines[index + 1].NetAmount!.Value;
                Assert.Equal(new InvoiceField(FormattableString.Invariant($"Lines[{index + 1}].NetAmount"), "BT-131"), finding.Field);
                Assert.Equal(amount, finding.Value);
                Assert.Equal(amount.Scale, finding.EmittedDecimalPlaces);
                Assert.Equal("BR-DEC-23", finding.RuleIds[0]);
            }
        }

        Assert.Equal(AmountPrecision.CheckCii(invoice), AmountPrecision.CheckCii(invoice));
        Assert.Equal(AmountPrecision.CheckUbl(invoice), AmountPrecision.CheckUbl(invoice));
        AssertRules(invoice);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Prices_quantities_and_price_discounts_can_use_more_than_two_places(string type)
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0] with
        {
            Quantity = 0.00001m,
            Price = new PriceDetails { NetPrice = 0.00005m, GrossPrice = 0.00008m, PriceDiscount = 0.00003m },
        };
        var invoice = InvoiceCalculator.Calculate(sample with { Lines = [line], TypeCode = type });
        Assert.Equal("0.00005", Text(UblWriter.ToBytes(invoice), "PriceAmount"));
        Assert.Equal("0.00001", Text(CiiWriter.ToBytes(invoice), "BilledQuantity"));
        Assert.Empty(AmountPrecision.CheckCii(invoice));
        Assert.Empty(AmountPrecision.CheckUbl(invoice));
        AssertValid(invoice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_covered_amount_maps_to_its_own_rule_in_the_emitted_XML(bool credit)
    {
        var sample = credit ? TestInvoices.FullCreditNote() : TestInvoices.Full();
        var line = sample.Lines[0];
        const decimal excess = 1.000m;
        var invoice = sample with
        {
            Totals = sample.Totals with
            {
                LineNetTotal = excess, AllowanceTotal = excess, ChargeTotal = excess, TaxExclusiveTotal = excess,
                VatTotal = excess, VatTotalInAccountingCurrency = excess, TaxInclusiveTotal = excess,
                PrepaidAmount = excess, RoundingAmount = excess, AmountDue = excess,
            },
            Allowances = [sample.Allowances[0] with { Amount = excess, BaseAmount = excess }],
            Charges = [sample.Charges[0] with { Amount = excess, BaseAmount = excess }],
            VatBreakdown = [sample.VatBreakdown[0] with { TaxableAmount = excess, TaxAmount = excess }],
            Lines =
            [
                line with
                {
                    NetAmount = excess,
                    Allowances = [line.Allowances[0] with { Amount = excess, BaseAmount = excess }],
                    Charges = [line.Charges[0] with { Amount = excess, BaseAmount = excess }],
                },
            ],
        };

        var cii = AmountPrecision.CheckCii(invoice);
        var ubl = AmountPrecision.CheckUbl(invoice);
        Assert.Equal(19, cii.Count);
        Assert.Equal(21, ubl.Count);
        Assert.All(ubl, f => Assert.Contains("UBL-DT-01", f.RuleIds));
        Assert.All(cii, f => Assert.Contains(ubl, other => other.Field == f.Field && other.RuleIds[0] == f.RuleIds[0]));
        Assert.Contains(cii, f => f.Field == new InvoiceField("Charges[0].Amount", "BT-99") && f.RuleIds[0] == "BR-DEC-05");
        Assert.Contains(cii, f => f.Field == new InvoiceField("Lines[0].Allowances[0].BaseAmount", "BT-137") && f.RuleIds[0] == "BR-DEC-25");
        Assert.Contains(cii, f => f.Field == new InvoiceField("VatBreakdown[0].TaxableAmount", "BT-116") && f.RuleIds[0] == "BR-DEC-19");
        AssertRules(invoice);
    }

    [Fact]
    public void Cii_VAT_totals_use_numeric_precision_but_UBL_counts_trailing_zeros()
    {
        var sample = TestInvoices.Simple();
        foreach (var accounting in new[] { false, true })
        {
            foreach (var value in new[] { 190.000m, 190.001m })
            {
                var invoice = accounting
                    ? sample with { VatAccountingCurrencyCode = "USD", Totals = sample.Totals with { VatTotalInAccountingCurrency = value } }
                    : sample with { Totals = sample.Totals with { VatTotal = value } };
                var ubl = Assert.Single(AmountPrecision.CheckUbl(invoice));
                Assert.Equal(["UBL-DT-01"], ubl.RuleIds);
                Assert.Equal(accounting ? "BT-111" : "BT-110", ubl.Field.Term);
                var cii = AmountPrecision.CheckCii(invoice);
                if (value == 190m)
                {
                    Assert.Empty(cii);
                }
                else
                {
                    Assert.Equal(accounting ? "BR-DEC-15" : "BR-DEC-13", Assert.Single(Assert.Single(cii).RuleIds));
                }

                AssertRules(invoice);
            }
        }
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Only_the_decimal_rules_for_the_selected_CII_profile_apply(FacturXRelease release)
    {
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
        foreach (var profile in new[] { InvoiceProfiles.Minimum, InvoiceProfiles.BasicWl, InvoiceProfiles.Basic, InvoiceProfiles.En16931, InvoiceProfiles.Extended })
        {
            var sample = profile == InvoiceProfiles.Minimum ? TestInvoices.Minimum() : TestInvoices.Simple();
            var invoice = sample with
            {
                SpecificationIdentifier = profile.SpecificationIdentifier,
                Seller = sample.Seller with { Contact = null },
                Lines = profile == InvoiceProfiles.BasicWl ? [] : sample.Lines,
                Totals = sample.Totals with
                {
                    LineNetTotal = 1000.000m, TaxExclusiveTotal = 1000.000m, VatTotal = 190.001m,
                    TaxInclusiveTotal = 1190.000m, AmountDue = 1190.000m,
                },
            };
            var results = AmountPrecision.CheckCii(invoice);
            Assert.Equal(profile == InvoiceProfiles.Minimum ? 4 : 5, results.Count);
            var xml = CiiWriter.ToBytes(invoice, release);
            AssertDecimalRules(results, validator.Validate(xml));
        }

        var line = TestInvoices.Simple().Lines[0] with { NetAmount = 1000.000m };
        var detailed = TestInvoices.Simple() with { Lines = [line], SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier };
        Assert.Empty(AmountPrecision.CheckCii(detailed));
        Assert.Contains(CiiWriter.Preview(detailed, release).Findings, f => f.Effect == ExportEffect.UnsupportedByProfile);
        Assert.Single(AmountPrecision.CheckUbl(detailed));
    }

    [Fact]
    public void Ubl_extension_amounts_use_the_data_type_rule_and_keep_their_nested_paths()
    {
        var sample = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        var line = sample.Lines[0];
        var child = new SubInvoiceLine
        {
            Id = "1.1", Item = line.Item, VatCategoryCode = line.VatCategoryCode, VatRate = line.VatRate, NetAmount = 1.000m,
            Allowances = [new LineAllowanceCharge { Amount = 1.001m, BaseAmount = 2.000m }],
        };
        var invoice = sample with
        {
            Lines = [line with { SubLines = [child] }],
            ThirdPartyPayments = [new ThirdPartyPayment { Type = "Fee", Amount = 1.000m, Description = "Test" }],
        };
        var findings = AmountPrecision.CheckUbl(invoice);
        Assert.Equal(4, findings.Count);
        Assert.All(findings, f => Assert.Equal("UBL-DT-01", Assert.Single(f.RuleIds)));
        Assert.Contains(findings, f => f.Field == new InvoiceField("Lines[0].SubLines[0].Allowances[0].BaseAmount", "BT-137"));
        Assert.Contains(findings, f => f.Field == new InvoiceField("ThirdPartyPayments[0].Amount", "BT-DEX-002"));
        Assert.Empty(AmountPrecision.CheckCii(invoice));
        Assert.True(CiiWriter.Preview(invoice).HasWriteBlocker);
        AssertDecimalRules(findings, WithCen().Validate(UblWriter.ToBytes(invoice)));
    }

    [Fact]
    public void The_CII_check_keeps_each_VAT_currency_independent()
    {
        var sample = TestInvoices.Simple();
        var invoice = sample with
        {
            VatAccountingCurrencyCode = "USD",
            Totals = sample.Totals with { VatTotal = 190.001m, VatTotalInAccountingCurrency = 210.00m },
        };

        // BR-DEC-13's XML predicate can succeed on the second currency. The supplied BT-110 still exceeds two places.
        var finding = Assert.Single(AmountPrecision.CheckCii(invoice));
        Assert.Equal("BT-110", finding.Field.Term);
        Assert.Equal("BR-DEC-13", Assert.Single(finding.RuleIds));
        var report = new InvoiceValidator().Validate(CiiWriter.ToBytes(invoice));
        Assert.Empty(report.FormatFindings);
        Assert.DoesNotContain(report.Findings, f => f.RuleId == "BR-DEC-13");
        Assert.Contains(report.Findings, f => f.RuleId == "BR-CO-14");
    }

    [Fact]
    public void Xrechnung_identifies_each_repeated_charge_and_VAT_occurrence()
    {
        var sample = XRechnungInvoice.Prepare(TestInvoices.MultiRate());
        var charge = sample.Charges[0] with { Amount = 1.234m };
        var invoice = sample with
        {
            Charges = [charge, charge],
            VatBreakdown = [sample.VatBreakdown[0], sample.VatBreakdown[1] with { TaxAmount = 1.234m }],
        };
        var fields = AmountPrecision.CheckCii(invoice).Select(f => f.Field);
        Assert.Equal([
            new InvoiceField("Charges[0].Amount", "BT-99"),
            new InvoiceField("Charges[1].Amount", "BT-99"),
            new InvoiceField("VatBreakdown[1].TaxAmount", "BT-117"),
        ], fields);
        AssertRules(invoice);
    }

    [Fact]
    public void Ubl_bounds_nested_sub_lines_even_when_their_amounts_have_no_excess_places()
    {
        var sample = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        var line = sample.Lines[0];
        var child = new SubInvoiceLine { Id = "1", Item = line.Item, VatCategoryCode = line.VatCategoryCode };
        for (var i = 0; i < 256; i++)
        {
            child = child with { SubLines = [child] };
        }

        var invoice = sample with { Lines = [line with { SubLines = [child] }] };
        Assert.Throws<InvalidOperationException>(() => AmountPrecision.CheckUbl(invoice));
        Assert.Empty(AmountPrecision.CheckCii(invoice));
    }

    [Fact]
    public void The_check_handles_extreme_scales_without_recalculating_or_rounding()
    {
        var invoice = TestInvoices.Simple() with
        {
            Totals = new DocumentTotals
            {
                LineNetTotal = decimal.MaxValue, TaxExclusiveTotal = decimal.MinValue,
                TaxInclusiveTotal = 1m, AmountDue = 0.0000000000000000000000000001m,
            },
        };

        Assert.Equal(28, Assert.Single(AmountPrecision.CheckUbl(invoice)).EmittedDecimalPlaces);
        Assert.Equal(28, Assert.Single(AmountPrecision.CheckCii(invoice)).EmittedDecimalPlaces);
        Assert.Throws<ArgumentNullException>(() => AmountPrecision.CheckCii(null!));
        Assert.Throws<ArgumentNullException>(() => AmountPrecision.CheckUbl(null!));
    }

    private static string Text(byte[] xml, string name) =>
        XElement.Load(new MemoryStream(xml)).Descendants().Single(element => element.Name.LocalName == name).Value;

    private static InvoiceValidator WithCen()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        return new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen });
    }

    private static void AssertValid(Invoice invoice)
    {
        var validator = WithCen();
        Assert.True(validator.Validate(CiiWriter.ToBytes(invoice)).IsValid);
        Assert.True(validator.Validate(UblWriter.ToBytes(invoice)).IsValid);
    }

    private static void AssertRules(Invoice invoice)
    {
        var validator = WithCen();
        var cii = CiiWriter.ToBytes(invoice);
        var ubl = UblWriter.ToBytes(invoice);
        var beforeCii = validator.Validate(cii);
        var beforeUbl = validator.Validate(ubl);
        AssertDecimalRules(AmountPrecision.CheckCii(invoice), beforeCii);
        AssertDecimalRules(AmountPrecision.CheckUbl(invoice), beforeUbl);
        Assert.Equal(beforeCii, validator.Validate(CiiWriter.ToBytes(invoice)));
        Assert.Equal(beforeUbl, validator.Validate(UblWriter.ToBytes(invoice)));
    }

    private static void AssertDecimalRules(ValueList<AmountPrecisionFinding> findings, InvoiceValidationReport report)
    {
        Assert.Empty(report.FormatFindings);
        Assert.Equal(findings.Count == 0 ? ValidationStatus.Valid : ValidationStatus.Invalid, report.Status);
        var ids = report.Findings.Select(f => f.RuleId).OfType<string>()
            .Where(id => id.StartsWith("BR-DEC-", StringComparison.Ordinal) || id == "UBL-DT-01");
        Assert.Equal(ids.Order(StringComparer.Ordinal), findings.SelectMany(f => f.RuleIds).Order(StringComparer.Ordinal));
    }
}
