using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;

namespace Raitung.Validation.Pdf.Tests;

/// <summary>Keeps the hybrid PDF validation example in README.md honest: same code, asserted.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_pdf_validation_example_gives_the_report_of_the_embedded_xml()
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

        var validator = new InvoiceValidator();
        InvoiceValidationReport result = validator.Validate(xml);

        // The README example from here on.
        InvoiceValidationReport fromPdf = validator.ValidatePdf(hybrid);    // the embedded XML only

        Assert.Equal(result with { AttachmentName = "factur-x.xml" }, validator.ValidatePdf(hybrid));
        Assert.Equal("factur-x.xml", fromPdf.AttachmentName);
    }
}
