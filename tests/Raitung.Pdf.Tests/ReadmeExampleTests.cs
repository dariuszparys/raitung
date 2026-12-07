using Raitung.Calculation;
using Raitung.CodeLists;
using Raitung.Pdf.Tests.Carriers;

namespace Raitung.Pdf.Tests;

/// <summary>Keeps the hybrid PDF example in README.md honest: same code, asserted.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_hybrid_example_round_trips()
    {
        var invoice = ReadmeInvoice();

        byte[] carrier = CarrierFactory.Simple();                   // File.ReadAllBytes("invoice.pdf") in the README
        byte[] hybrid = HybridPdf.Create(carrier, invoice);

        EmbeddedInvoice? embedded = HybridPdf.Extract(hybrid);
        Invoice fromPdf = embedded!.ReadInvoice();

        Assert.Equal("factur-x.xml", embedded.FileName);
        Assert.Equal(invoice, fromPdf);
    }

    [Fact]
    public void Readme_consistency_example_reports_the_findings()
    {
        byte[] hybrid = HybridPdf.Create(CarrierFactory.Simple(), ReadmeInvoice());
        var lines = new List<string>();

        PdfConsistencyReport report = HybridPdf.CheckConsistency(hybrid);
        if (!report.IsConsistent)
        {
            lines.Add($"{report.Status} {report.NotCheckableReason}".TrimEnd());  // Console.WriteLine in the README
            foreach (PdfConsistencyCheck finding in report.Findings)
            {
                lines.Add($"{finding.Id} ({finding.Severity}): {finding.Message}");
            }
        }

        // The carrier prints RE-2026-1000, DE123456789 and 1.140,00, but not the dates, the VAT total or the gross total.
        Assert.Equal(
            [
                "Inconsistent",
                "PDF-BT-2-NOTFOUND (Information): BT-2: the PDF does not show the invoice issue date 2026-12-03 of the invoice XML.",
                "PDF-BT-9-NOTFOUND (Information): BT-9: the PDF does not show the payment due date 2027-01-02 of the invoice XML.",
                "PDF-BT-110-NOTFOUND (Information): BT-110: the PDF does not show the invoice total VAT amount 216.60 of the invoice XML.",
                "PDF-BT-112-NOTFOUND (Warning): BT-112: the PDF does not show the invoice total amount with VAT 1356.60 of the invoice XML.",
            ],
            lines);
    }

    private static Invoice ReadmeInvoice() => InvoiceCalculator.Calculate(new Invoice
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
}
