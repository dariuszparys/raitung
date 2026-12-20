using Raitung.Calculation;

namespace Raitung.Tests;

public sealed class VatConsistencyTests
{
    [Fact]
    public void The_breakdown_can_balance_and_still_reverse_a_tax_sign()
    {
        var original = TestInvoices.Simple();
        var invoice = original with
        {
            Lines = [original.Lines[0] with { Quantity = 1m, Price = new PriceDetails { NetPrice = 314.86m }, NetAmount = 314.86m, VatRate = 7m }],
            VatBreakdown = [new VatBreakdown { CategoryCode = "S", Rate = 7m, TaxableAmount = 314.86m, TaxAmount = -22.04m }],
            Totals = new DocumentTotals
            {
                LineNetTotal = 314.86m, TaxExclusiveTotal = 314.86m, VatTotal = -22.04m,
                TaxInclusiveTotal = 292.82m, AmountDue = 292.82m,
            },
        };

        Assert.Empty(TotalsVerifier.Verify(invoice));
        var finding = Assert.Single(VatConsistency.Check(invoice));

        Assert.Equal(VatConsistencyKind.OppositeTaxSign, finding.Kind);
        Assert.Equal(0, finding.BreakdownIndex);
        Assert.Equal(new InvoiceField("VatBreakdown[0].TaxAmount", "BT-117"), finding.Field);
        Assert.Equal(["BT-116", "BT-119"], finding.Inputs.Select(input => input.Term));
        Assert.Equal(-22.04m, invoice.VatBreakdown[0].TaxAmount);
        Assert.Equal(292.82m, invoice.Totals.AmountDue);
    }

    [Fact]
    public void Opposing_errors_survive_a_zero_VAT_total_and_retain_their_occurrences()
    {
        var invoice = TestInvoices.Simple() with
        {
            VatBreakdown =
            [
                new VatBreakdown { CategoryCode = "S", Rate = 7m, TaxableAmount = 19m, TaxAmount = -1.33m },
                new VatBreakdown { CategoryCode = "Z", Rate = 0m, TaxableAmount = -3m, TaxAmount = 0m },
                new VatBreakdown { CategoryCode = "S", Rate = 19m, TaxableAmount = -7m, TaxAmount = 1.33m },
            ],
            Totals = new DocumentTotals { TaxExclusiveTotal = 9m, VatTotal = 0m, TaxInclusiveTotal = 9m, AmountDue = 9m },
        };

        var findings = VatConsistency.Check(invoice);
        Assert.Equal([0, 2], findings.Select(item => item.BreakdownIndex));
        Assert.Equal("VatBreakdown[2].TaxableAmount", findings[1].Inputs[0].Path);
        Assert.Equal("VatBreakdown[2].Rate", findings[1].Inputs[1].Path);
    }

    [Fact]
    public void A_gross_total_equal_to_net_omits_declared_nonzero_VAT_even_on_a_credit()
    {
        foreach (var invoice in new[] { TestInvoices.Simple(), TestInvoices.CreditNote() })
        {
            Assert.Empty(VatConsistency.Check(invoice));
            var totals = invoice.Totals with { TaxInclusiveTotal = invoice.Totals.TaxExclusiveTotal };
            var finding = Assert.Single(VatConsistency.Check(invoice with { Totals = totals }));

            Assert.Equal(VatConsistencyKind.VatOmittedFromGross, finding.Kind);
            Assert.Null(finding.BreakdownIndex);
            Assert.Equal(new InvoiceField("Totals.TaxInclusiveTotal", "BT-112"), finding.Field);
            Assert.Equal(["BT-109", "BT-110"], finding.Inputs.Select(input => input.Term));
            Assert.Empty(VatConsistency.Check(invoice with { Totals = totals with { VatTotal = null } }));
            Assert.Empty(VatConsistency.Check(invoice with { Totals = totals with { VatTotal = 0m } }));
        }
    }

    [Fact]
    public void A_sign_check_requires_both_amounts_and_a_positive_rate()
    {
        var invoice = TestInvoices.Simple();
        var vat = invoice.VatBreakdown[0] with { TaxAmount = -190m };
        var incomplete = invoice with
        {
            VatBreakdown =
            [
                vat with { Rate = null }, vat with { TaxableAmount = null }, vat with { TaxAmount = null },
                vat with { TaxableAmount = 0m }, vat with { TaxAmount = 0m },
                vat with { CategoryCode = "E", Rate = 0m }, vat with { CategoryCode = "O", Rate = null },
            ],
        };

        Assert.Empty(VatConsistency.Check(incomplete));
        Assert.Empty(VatConsistency.Check(TestInvoices.MultiRate()));
        Assert.Empty(VatConsistency.Check(TestInvoices.Rounding()));
    }
}
