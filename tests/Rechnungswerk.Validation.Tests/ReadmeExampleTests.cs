using Rechnungswerk.Calculation;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;
using Rechnungswerk.Pdf;
using Rechnungswerk.Pdf.Tests.Carriers;

namespace Rechnungswerk.Validation.Tests;

/// <summary>Keeps the validation example in README.md honest: same code, asserted.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_validation_example_is_valid()
    {
        var invoice = InvoiceCalculator.Calculate(new Invoice
        {
            Number = "RE-2026-1000",
            IssueDate = new DateOnly(2026, 12, 3),
            CurrencyCode = "EUR",
            PaymentDueDate = new DateOnly(2027, 1, 2),
            Seller = new Party
            {
                Name = "Muster Software GmbH",
                VatIdentifier = "DE123456789",
                Address = new PostalAddress { City = "Berlin", CountryCode = "DE" },
            },
            Buyer = new Party
            {
                Name = "Beispiel AG",
                Address = new PostalAddress { City = "München", CountryCode = "DE" },
            },
            Lines =
            [
                new InvoiceLine
                {
                    Id = "1",
                    Quantity = 12m,
                    UnitCode = UnitCodes.Hour,
                    Price = new PriceDetails { NetPrice = 95.00m },
                    VatCategoryCode = VatCategoryCodes.StandardRate,
                    VatRate = 19m,
                    Item = new Item { Name = "Consulting" },
                },
            ],
        });
        byte[] xml = CiiWriter.ToBytes(invoice);
        byte[] hybrid = HybridPdf.Create(CarrierFactory.Simple(), invoice);

        // The README example from here on.
        var validator = new InvoiceValidator();                         // the rules for Factur-X are embedded
        InvoiceValidationReport result = validator.Validate(xml);       // or ValidatePdf(hybrid)
        foreach (ValidationFinding finding in result.Findings)
        {
            Console.WriteLine(finding);                                 // kind, severity, rule ID, message
        }

        // Valid, with one warning: without delivery data the XSD-required delivery element is empty (R008).
        Assert.Equal(ValidationStatus.Valid, result.Status);
        Assert.Equal("PEPPOL-EN16931-R008", Assert.Single(result.Findings).RuleId);
        Assert.Equal(result with { AttachmentName = "factur-x.xml" }, validator.ValidatePdf(hybrid));

        if (TestInputs.Cen is not null)
        {
            var cen = CenRules.FromDirectory(TestInputs.CenDirectory);  // "rules/cen-1.3.16" in the README
            var kosit = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = cen, Scenarios = ValidationScenarios.KoSit });
            Assert.Equal(ValidationStatus.Valid, kosit.Validate(xml).Status);
        }
    }
}
