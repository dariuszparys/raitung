using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.XRechnung;

namespace Raitung.Documents.Tests;

/// <summary>
/// Checks the Raitung code in docs/migrate-from-zugferd-csharp.md. The fixture is the output of the guide's
/// ZUGFeRD-csharp code with version 18.0.1, so the tests don't need that package.
/// </summary>
public sealed class MigrationGuideTests
{
    [Fact]
    public void The_new_invoice_differs_from_the_old_output_only_as_the_guide_says()
    {
        var invoice = GuideInvoice();

        var before = InvoiceReader.Open(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "zugferd-csharp", "xrechnung-18.0.1.xml"))).ReadInvoice();
        var lines = new List<string>();
        foreach (var difference in InvoiceComparer.Compare(before, invoice))
        {
            var field = difference.After ?? difference.Before!;
            lines.Add($"{difference.Kind} {field.Term} {field.Path}");   // Console.WriteLine in the guide
        }

        Assert.Equal(
            [
                "Changed BT-20 PaymentTerms",
                "Removed BT-107 Totals.AllowanceTotal",
                "Removed BT-108 Totals.ChargeTotal",
                "Removed BT-113 Totals.PrepaidAmount",
            ],
            lines);
        Assert.Equal(invoice.PaymentTerms!.TrimEnd(), before.PaymentTerms!.TrimEnd());
        Assert.Equal([0m, 0m, 0m], [before.Totals.AllowanceTotal, before.Totals.ChargeTotal, before.Totals.PrepaidAmount]);
    }

    [Fact]
    public void The_new_invoice_is_complete_and_keeps_its_cash_discount_in_every_format()
    {
        var invoice = GuideInvoice();
        byte[] hybrid = HybridPdf.Create(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "carrier.pdf")), invoice);

        Assert.Empty(XRechnungInvoice.Check(invoice));
        foreach (byte[] file in new[] { CiiWriter.ToBytes(invoice), UblWriter.ToBytes(invoice), hybrid })
        {
            var read = InvoiceReader.Open(file).ReadWithReport();
            Assert.Empty(read.Findings);
            Assert.Equal(invoice, read.Invoice);
            Assert.Equal(10, Assert.Single(XRechnungSkonto.Parse(read.Invoice.PaymentTerms).Discounts).Days);
        }
    }

    [Fact]
    public void Calculate_keeps_the_exemption_reason_and_fills_in_the_amounts()
    {
        var invoice = GuideInvoice();

        var calculated = InvoiceCalculator.Calculate(invoice with
        {
            Lines = [invoice.Lines[0] with { VatCategoryCode = VatCategoryCodes.ReverseCharge, VatRate = 0m }],
            VatBreakdown =
            [
                new VatBreakdown
                {
                    CategoryCode = VatCategoryCodes.ReverseCharge,
                    Rate = 0m,
                    ExemptionReason = "Steuerschuldnerschaft des Leistungsempfängers",
                    ExemptionReasonCode = "VATEX-EU-AE",
                },
            ],
        });

        var entry = Assert.Single(calculated.VatBreakdown);
        Assert.Equal("VATEX-EU-AE", entry.ExemptionReasonCode);
        Assert.Equal("Steuerschuldnerschaft des Leistungsempfängers", entry.ExemptionReason);
        Assert.Equal(1140m, entry.TaxableAmount);
        Assert.Equal(1140m, calculated.Totals.AmountDue);
    }

    private static Invoice GuideInvoice() => InvoiceCalculator.Calculate(XRechnungInvoice.Prepare(new Invoice
    {
        Number = "RE-2026-1000",
        IssueDate = new DateOnly(2026, 12, 3),
        CurrencyCode = "EUR",
        BuyerReference = "04011000-12345-03",
        Seller = new Party
        {
            Name = "Muster Software GmbH",
            VatIdentifier = "DE123456789",
            ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
            Address = new PostalAddress { Line1 = "Hauptstr. 1", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
            Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
        },
        Buyer = new Party
        {
            Name = "Beispiel AG",
            ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
            Address = new PostalAddress { Line1 = "Marktplatz 2", PostCode = "80331", City = "München", CountryCode = "DE" },
        },
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
        PaymentDueDate = new DateOnly(2027, 1, 2),
        PaymentTerms = XRechnungSkonto.Format(
            [new() { Days = 10, Percentage = 2m }],
            "Zahlbar innerhalb von 30 Tagen ab Rechnungsdatum."),
        PaymentInstructions = new PaymentInstructions
        {
            TypeCode = PaymentMeansCodes.SepaCreditTransfer,
            CreditTransfers =
            [
                new CreditTransfer { Iban = "DE02120300000000202051", ServiceProviderIdentifier = "BYLADEM1001" },
            ],
        },
        Lines =
        [
            new InvoiceLine
            {
                Id = "1",
                Quantity = 12m,
                UnitCode = UnitCodes.Hour,
                Price = new PriceDetails { NetPrice = 95m },
                VatCategoryCode = VatCategoryCodes.StandardRate,
                VatRate = 19m,
                Item = new Item { Name = "Beratung" },
            },
        ],
    }));
}
