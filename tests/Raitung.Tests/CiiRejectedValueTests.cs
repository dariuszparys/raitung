using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class CiiRejectedValueTests
{
    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Another_profile_gets_an_invoice_without_the_extended_terms(FacturXRelease release)
    {
        var profile = InvoiceProfiles.En16931.SpecificationIdentifier;
        var invoice = RejectedValueSamples.Extended() with { SpecificationIdentifier = profile };
        Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(invoice, release));

        var result = CiiWriter.WithoutRejectedValues(invoice, release);

        Assert.Equal(RejectedValueSamples.Plain() with { SpecificationIdentifier = profile }, result);
        Assert.False(CiiWriter.Preview(result, release).HasWriteBlocker);
        Assert.NotEmpty(CiiWriter.ToBytes(result, release));
        Assert.NotNull(invoice.Payer);
    }

    [Fact]
    public void Extended_1_10_keeps_everything_and_1_09_2_loses_only_what_1_10_added()
    {
        var invoice = RejectedValueSamples.Extended();
        Assert.Equal(invoice, CiiWriter.WithoutRejectedValues(invoice, FacturXRelease.V110));

        var result = CiiWriter.WithoutRejectedValues(invoice);

        Assert.Equal(CiiWriter.WithoutRejectedValues(invoice, FacturXRelease.V1092), result);
        Assert.DoesNotContain(CiiWriter.Preview(result).Findings, finding => finding.Effect == ExportEffect.RejectedByWriter);
        Assert.Equal(invoice.Payer, result.Payer);
        Assert.Equal(invoice.AdvancePayments, result.AdvancePayments);
        Assert.Equal(invoice.Lines[0], result.Lines[0]);
        var line = result.Lines[1];
        Assert.Equal(119m, line.AmountIncludingVat);
        Assert.Equal(invoice.Lines[1].Item.Instances, line.Item.Instances);
        Assert.Equal([new ItemProperty("Farbe", "Blau") { Measure = 1m, MeasureUnitCode = "KGM" }, invoice.Lines[1].Item.Properties[1]], line.Item.Properties);
        Assert.Equal(new PriceDetails
        {
            NetPrice = invoice.Lines[1].Price.NetPrice,
            GrossPrice = 110m,
            Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 10m, Reason = "Rabatt" }],
            NetPriceVat = new PriceVat { TaxAmount = 19m, CategoryCode = "S", Rate = 19m },
        }, line.Price);
    }

    [Fact]
    public void Price_vat_that_only_1_10_can_hold_goes_as_a_whole()
    {
        var sample = TestInvoices.Extended();
        var line = sample.Lines[0];
        var invoice = sample with { Lines = [line with { Price = line.Price with { NetPriceVat = new PriceVat { Rate = 19m } } }] };
        Assert.Equal(sample, CiiWriter.WithoutRejectedValues(invoice));
    }

    [Fact]
    public void XRechnung_keeps_the_exemption_reason_of_a_line_but_not_its_sub_lines()
    {
        var sample = TestInvoices.Simple() with { SpecificationIdentifier = InvoiceProfiles.XRechnung.SpecificationIdentifier };
        var line = sample.Lines[0] with { VatExemptionReason = "Reason" };
        var sub = new SubInvoiceLine { Id = "1.1", VatCategoryCode = "S", Item = new Item { Name = "Part" } };
        var result = CiiWriter.WithoutRejectedValues(sample with { Lines = [line with { SubLines = [sub] }] });
        Assert.Equal(line, Assert.Single(result.Lines));
    }

    [Fact]
    public void Values_that_decide_the_amount_due_stay_and_the_writer_still_refuses_them()
    {
        var sample = TestInvoices.Simple();
        Invoice[] invoices =
        [
            sample with { LogisticsServiceCharges = [new LogisticsServiceCharge { Description = "Fracht", Amount = 5m, Taxes = [new LogisticsChargeVat { CategoryCode = "S", Rate = 19m }] }] },
            sample with { AdvancePayments = [new AdvancePayment { Amount = 10m }] },
            sample with { AdvancePayments = [new AdvancePayment { Amount = 10m }], Totals = sample.Totals with { PrepaidAmount = 0m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = 6m }, new AdvancePayment { Amount = 6m }], Totals = sample.Totals with { PrepaidAmount = 10m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = -20m }], Totals = sample.Totals with { PrepaidAmount = 0m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = 120m }, new AdvancePayment { Amount = -20m }], Totals = sample.Totals with { PrepaidAmount = 50m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = 20m }, new AdvancePayment { Amount = -120m }], Totals = sample.Totals with { PrepaidAmount = 100m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = -20m }], Totals = sample.Totals with { PrepaidAmount = -10m } },
            sample with { AdvancePayments = [new AdvancePayment { Amount = decimal.MaxValue }, new AdvancePayment { Amount = decimal.MaxValue }], Totals = sample.Totals with { PrepaidAmount = decimal.MaxValue } },
            sample with { Lines = [sample.Lines[0] with { SubtypeCode = "OTHER" }] },
        ];
        Assert.All(invoices, invoice =>
        {
            var result = CiiWriter.WithoutRejectedValues(invoice);
            Assert.Equal(invoice, result);
            Assert.True(CiiWriter.Preview(result).HasWriteBlocker);
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(result));
        });
    }

    [Fact]
    public void A_discount_without_a_gross_price_goes_and_one_beside_adjustments_stays_refused()
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0];
        Invoice With(PriceDetails price) => sample with { Lines = [line with { Price = price }] };

        Assert.Equal(sample, CiiWriter.WithoutRejectedValues(With(line.Price with { PriceDiscount = 5m })));

        var both = With(line.Price with { GrossPrice = 110m, PriceDiscount = 5m, Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 5m }] });
        var result = CiiWriter.WithoutRejectedValues(both);
        Assert.Equal(both, result);
        Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(result));
    }

    [Fact]
    public void An_invoice_without_rejected_values_stays_equal() =>
        Assert.All(TestInvoices.Generated.Values, create => Assert.Equal(create(), CiiWriter.WithoutRejectedValues(create())));

    [Theory]
    [InlineData(-20, -15, -5)]
    [InlineData(100, 120, -20)]
    [InlineData(0, 100, -100)]
    [InlineData(null, 100, -100)]
    [InlineData(5, 5, 0)]
    public void Advance_payments_go_when_the_paid_amount_covers_their_sum(int? paid, int first, int second)
    {
        var sample = TestInvoices.Simple();
        var invoice = sample with { Totals = sample.Totals with { PrepaidAmount = paid } };
        AdvancePayment[] payments = [new() { Amount = first }, new() { Amount = second }];
        Assert.Equal(invoice, CiiWriter.WithoutRejectedValues(invoice with { AdvancePayments = [.. payments] }));
    }

    [Fact]
    public void An_unknown_release_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiWriter.WithoutRejectedValues(TestInvoices.Simple(), (FacturXRelease)9));
}
