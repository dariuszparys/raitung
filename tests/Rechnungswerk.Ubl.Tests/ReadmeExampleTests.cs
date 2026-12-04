using Rechnungswerk.Calculation;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;
using Rechnungswerk.Validation;
using Rechnungswerk.Validation.Tests;
using Rechnungswerk.XRechnung;

namespace Rechnungswerk.Ubl.Tests;

/// <summary>Keeps the UBL and XRechnung example in README.md honest: same code, asserted.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void Readme_ubl_and_xrechnung_example_gives_a_valid_xrechnung()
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

        // The README example from here on.
        var xrechnung = XRechnungInvoice.Prepare(invoice with          // BT-24 and BT-23 of XRechnung 3.0
        {
            BuyerReference = LeitwegId.Create("04011000", "12345"),    // the Leitweg-ID 04011000-12345-03
            Seller = invoice.Seller with
            {
                ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
                Address = new PostalAddress { City = "Berlin", PostCode = "10115", CountryCode = "DE" },
                Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
            },
            Buyer = invoice.Buyer with
            {
                ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
                Address = new PostalAddress { City = "München", PostCode = "80331", CountryCode = "DE" },
            },
            Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
            PaymentInstructions = new PaymentInstructions
            {
                TypeCode = PaymentMeansCodes.SepaCreditTransfer,
                CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
            },
        });
        ValueList<ValidationIssue> missing = XRechnungInvoice.Check(xrechnung); // BR-DE data; empty here

        byte[] ubl = UblWriter.ToBytes(xrechnung);                     // UBL 2.1 Invoice
        Invoice fromUbl = UblReader.Read(ubl);                          // fromUbl == xrechnung
        byte[] cii = CiiWriter.ToBytes(xrechnung);                      // the same XRechnung in CII

        Assert.Equal("04011000-12345-03", xrechnung.BuyerReference);
        Assert.Empty(missing);
        Assert.Equal(xrechnung, fromUbl);
        Assert.NotEmpty(XRechnungInvoice.Check(invoice));

        var withoutCen = new InvoiceValidator().Validate(ubl);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, withoutCen.NotCheckableReason);
        Assert.Empty(withoutCen.Errors);

        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen });
        foreach (var xml in new[] { ubl, cii })
        {
            var report = validator.Validate(xml);
            Assert.True(report.IsValid, report.ToString());
            Assert.Empty(report.Findings);
        }
    }
}
