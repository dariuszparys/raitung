using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>Checks the CII example in docs/writing-invoices.md.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_example_is_valid_and_round_trips()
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
        ValidationReport report = CiiSchemaValidator.Validate(xml, FacturXRelease.V1092);
        Invoice read = CiiReader.Read(xml);

        Assert.True(report.IsValid, string.Join("\n", report.Issues));
        Assert.Equal(invoice, read);
        Assert.Empty(TotalsVerifier.Verify(invoice));
        Assert.Equal(1356.60m, invoice.Totals.AmountDue);
    }
}
