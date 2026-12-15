using System.Globalization;
using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Pdf.Rendering.Tests;

// Linked into the packed JIT and Native AOT consumers so every gate exercises the same invented invoices.
internal static class RendererFixtures
{
    public static Invoice GermanInvoice(int lineCount = 1) => InvoiceCalculator.Calculate(new Invoice
    {
        Number = "RE-2026-1209",
        IssueDate = new DateOnly(2026, 12, 9),
        PaymentDueDate = new DateOnly(2027, 1, 8),
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 12, 7) },
        CurrencyCode = "EUR",
        Seller = new Party
        {
            Name = "Musterwerk GmbH",
            VatIdentifier = "DE123456789",
            Address = new PostalAddress { Line1 = "Musterstraße 4", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
        },
        Buyer = new Party
        {
            Name = "Beispielbüro AG",
            Address = new PostalAddress { Line1 = "Beispielweg 5", PostCode = "80331", City = "München", CountryCode = "DE" },
        },
        PaymentInstructions = new PaymentInstructions
        {
            TypeCode = PaymentMeansCodes.SepaCreditTransfer,
            CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
        },
        Totals = new DocumentTotals { PrepaidAmount = 100.00m },
        Lines =
        [
            .. Enumerable.Range(1, lineCount).Select(index => new InvoiceLine
            {
                Id = "A" + index.ToString(CultureInfo.InvariantCulture),
                Item = new Item { Name = "Büromöbel" }, Quantity = 10m, UnitCode = UnitCodes.One,
                Price = new PriceDetails { NetPrice = 120.00m }, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 19m,
            }),
        ],
    });

    public static Invoice LongGermanInvoice() => GermanInvoice(lineCount: 48);

    public static Invoice ShortEnglishCreditNote()
    {
        var credit = EnglishCreditNote();
        return InvoiceCalculator.Calculate(credit with
        {
            Lines = [credit.Lines[0]],
            Charges = [],
            PaymentInstructions = null,
            PaymentDueDate = null,
            Totals = new DocumentTotals(),
        });
    }

    public static Invoice EnglishCreditNote()
    {
        var source = GermanInvoice();
        var lines = Enumerable.Range(1, 36).Select(index =>
        {
            var id = index.ToString("00", CultureInfo.InvariantCulture);
            return new InvoiceLine
            {
                Id = "L" + id,
                Item = new Item
                {
                    Name = "Assembly " + id,
                    Description = index == 9 ? string.Join("\n", Enumerable.Range(1, 88).Select(part =>
                        FormattableString.Invariant($"Inspection record {part:000} for the returned component."))) : null,
                },
                Quantity = -2m,
                UnitCode = UnitCodes.One,
                Price = new PriceDetails { NetPrice = index + 10.125m },
                VatCategoryCode = VatCategoryCodes.StandardRate,
                VatRate = index % 2 == 0 ? 7m : 19m,
            };
        });
        return InvoiceCalculator.Calculate(source with
        {
            Number = "CN-2026-1209",
            TypeCode = InvoiceTypeCodes.CreditNote,
            CurrencyCode = "GBP",
            Lines = [.. lines],
            PrecedingInvoices = [new PrecedingInvoiceReference { Number = source.Number }],
            PaymentTerms = "Credit to the nominated account.",
            PaymentInstructions = new PaymentInstructions
            {
                TypeCode = PaymentMeansCodes.CreditTransfer,
                CreditTransfers =
                [
                    new CreditTransfer { Iban = "DE02120300000000202051", AccountName = "Northern receipts" },
                    new CreditTransfer { Iban = "DE75512108001245126199", AccountName = "Southern receipts" },
                ],
            },
            Charges = [new DocumentAllowanceCharge { Amount = 3.25m, Reason = "Packing", VatCategoryCode = "S", VatRate = 7m }],
            Totals = new DocumentTotals { PrepaidAmount = 20.00m, RoundingAmount = 0.01m },
        });
    }
}
