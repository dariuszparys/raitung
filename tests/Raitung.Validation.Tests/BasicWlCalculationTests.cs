using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Validation.Tests;

public sealed class BasicWlCalculationTests
{
    // The Einfach and Buchungshilfe examples differ in BT-3 (380 and 751).
    [Theory]
    [InlineData(FacturXRelease.V1092, InvoiceTypeCodes.CommercialInvoice)]
    [InlineData(FacturXRelease.V1092, "751")]
    [InlineData(FacturXRelease.V110, InvoiceTypeCodes.CommercialInvoice)]
    [InlineData(FacturXRelease.V110, "751")]
    public void Recalculation_preserves_the_header_and_produces_valid_CII(FacturXRelease release, string typeCode)
    {
        var invoice = BasicWl() with { TypeCode = typeCode };
        var read = CiiReader.Read(CiiWriter.ToBytes(invoice, release));

        var calculated = InvoiceCalculator.Calculate(read);

        Assert.Equal(invoice.Totals, calculated.Totals);
        Assert.Equal(invoice.VatBreakdown, calculated.VatBreakdown);
        Assert.Equal(read, calculated);
        Assert.Equal(calculated, InvoiceCalculator.Calculate(calculated));
        Assert.Empty(TotalsVerifier.Verify(calculated));

        var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
        var report = validator.Validate(CiiWriter.ToBytes(calculated, release));
        Assert.True(report.IsValid, string.Join(", ", report.Errors));
        Assert.Same(ValidationScenarios.FacturXBasicWl, report.Scenario);
        Assert.Equal(RuleSetState.Completed, Assert.Single(report.RuleSets).State);
    }

    [Fact]
    public void An_incorrect_payable_amount_survives_calculation_and_fails_BR_CO_16()
    {
        var invoice = BasicWl();
        invoice = invoice with { Totals = invoice.Totals with { AmountDue = 18.09m } };

        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
        Assert.Equal("BR-CO-16", Assert.Single(TotalsVerifier.Verify(invoice)).RuleId);
    }

    [Fact]
    public void BR_CO_13_uses_the_declared_line_total_with_header_allowances_and_charges()
    {
        var invoice = TestInvoices.MultiRate() with { SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier, Lines = [] };
        Assert.Empty(TotalsVerifier.Verify(invoice));

        var wrong = invoice with { Totals = invoice.Totals with { LineNetTotal = invoice.Totals.LineNetTotal + 0.01m } };
        Assert.Equal("BR-CO-13", Assert.Single(TotalsVerifier.Verify(wrong)).RuleId);
    }

    [Fact]
    public void Only_the_line_sum_check_is_inapplicable()
    {
        var invoice = BasicWl();
        var inconsistent = invoice with
        {
            Totals = invoice.Totals with { AllowanceTotal = 1m, ChargeTotal = 2m, TaxInclusiveTotal = 20m },
            VatBreakdown = [invoice.VatBreakdown[0] with { TaxAmount = 3m }],
        };

        Assert.Equal(
            ["BR-CO-11", "BR-CO-12", "BR-CO-13", "BR-CO-14", "BR-CO-15", "BR-CO-16", "BR-CO-17"],
            TotalsVerifier.Verify(inconsistent).Select(issue => issue.RuleId));
    }

    [Fact]
    public void The_legacy_BASIC_WL_identifier_also_selects_header_totals()
    {
        var invoice = BasicWl() with { SpecificationIdentifier = "urn:zugferd.de:2p0:basicwl" };

        Assert.Empty(TotalsVerifier.Verify(invoice));
        Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
    }

    [Fact]
    public void An_empty_line_list_does_not_make_an_EN_16931_invoice_header_only()
    {
        var invoice = TestInvoices.Simple() with { Lines = [] };

        Assert.Equal("BR-CO-10", Assert.Single(TotalsVerifier.Verify(invoice)).RuleId);
        Assert.Equal(0m, InvoiceCalculator.Calculate(invoice).Totals.LineNetTotal);
    }

    private static Invoice BasicWl() => TestInvoices.Simple() with
    {
        SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier,
        Seller = TestInvoices.Seller with { Contact = null, ElectronicAddress = null },
        Buyer = TestInvoices.Buyer with { ElectronicAddress = null },
        Lines = [],
        VatBreakdown = [new VatBreakdown { CategoryCode = VatCategoryCodes.StandardRate, Rate = 7m, TaxableAmount = 16.90m, TaxAmount = 1.18m }],
        Totals = new DocumentTotals
        {
            LineNetTotal = 16.90m, AllowanceTotal = 0m, ChargeTotal = 0m, TaxExclusiveTotal = 16.90m,
            VatTotal = 1.18m, TaxInclusiveTotal = 18.08m, AmountDue = 18.08m,
        },
    };
}
