using Rechnungswerk.Calculation;
using Rechnungswerk.CodeLists;
using Rechnungswerk.Pdf.Tests.Carriers;

namespace Rechnungswerk.Pdf.Tests;

/// <summary>Keeps the hybrid PDF example in README.md honest: same code, asserted.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_hybrid_example_round_trips()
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

        byte[] carrier = CarrierFactory.Simple();                   // File.ReadAllBytes("invoice.pdf") in the README
        byte[] hybrid = HybridPdf.Create(carrier, invoice);

        EmbeddedInvoice? embedded = HybridPdf.Extract(hybrid);
        Invoice fromPdf = embedded!.ReadInvoice();

        Assert.Equal("factur-x.xml", embedded.FileName);
        Assert.Equal(invoice, fromPdf);
    }
}
