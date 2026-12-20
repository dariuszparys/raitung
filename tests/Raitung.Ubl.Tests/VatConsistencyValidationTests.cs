using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Ubl.Tests;

public sealed class VatConsistencyValidationTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Supplementary_checks_are_independent_of_XRechnung_validation(bool reversed, bool ubl)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = Change(XRechnungInvoices.Simple(), reversed);
        var xml = ubl ? UblWriter.ToBytes(invoice) : CiiWriter.ToBytes(invoice);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        var report = validator.Validate(xml);
        var stored = ubl ? UblReader.Read(xml) : CiiReader.Read(xml);

        Check(stored, reversed);

        if (ubl && !reversed)
        {
            Assert.Equal("BR-CO-15", Assert.Single(report.Errors).RuleId);
        }
        else
        {
            Assert.True(report.IsValid, string.Join(", ", report.Errors));
        }
    }

    [Theory]
    [InlineData(FacturXRelease.V1092, true)]
    [InlineData(FacturXRelease.V1092, false)]
    [InlineData(FacturXRelease.V110, true)]
    [InlineData(FacturXRelease.V110, false)]
    public void Factur_X_profiles_give_different_verdicts_on_the_same_figures(FacturXRelease release, bool reversed)
    {
        var invoice = Change(TestInvoices.Simple(), reversed);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
        var xml = CiiWriter.ToBytes(invoice, release);
        var extended = CiiWriter.ToBytes(invoice with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier }, release);

        Check(CiiReader.Read(xml), reversed);
        Check(CiiReader.Read(extended), reversed);

        Assert.True(validator.Validate(xml).IsValid);
        var report = validator.Validate(extended);
        Assert.Contains(report.Errors, finding => finding.RuleId == (reversed ? "BR-FXEXT-S-09b" : "BR-FXEXT-CO-15"));
    }

    private static Invoice Change(Invoice source, bool reversed)
    {
        var invoice = InvoiceCalculator.Calculate(source with
        {
            Lines = [source.Lines[0] with { Quantity = 1m, Price = new PriceDetails { NetPrice = 314.86m }, VatRate = 7m }],
        });

        Assert.Equal(336.90m, invoice.Totals.AmountDue);
        var vat = reversed ? -22.04m : 22.04m;
        var due = reversed ? 292.82m : 314.86m;
        return invoice with
        {
            VatBreakdown = [invoice.VatBreakdown[0] with { TaxAmount = vat }],
            Totals = invoice.Totals with { VatTotal = vat, TaxInclusiveTotal = due, AmountDue = due },
        };
    }

    private static void Check(Invoice stored, bool reversed)
    {
        var finding = Assert.Single(VatConsistency.Check(stored));
        Assert.Equal(reversed ? VatConsistencyKind.OppositeTaxSign : VatConsistencyKind.VatOmittedFromGross, finding.Kind);
        Assert.Equal(reversed ? 292.82m : 314.86m, stored.Totals.AmountDue);
        Assert.Empty(TotalsVerifier.Verify(stored));
    }
}
