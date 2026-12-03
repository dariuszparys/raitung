using Rechnungswerk;
using Rechnungswerk.Calculation;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;

// Usage: Rechnungswerk.Samples.Aot [output.xml]
var path = args.Length > 0 ? args[0] : "invoice.xml";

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
        ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
        Address = new PostalAddress { Line1 = "Musterstraße 1", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
        Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
    },
    Buyer = new Party
    {
        Name = "Beispiel AG",
        ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
        Address = new PostalAddress { Line1 = "Beispielweg 2", PostCode = "80331", City = "München", CountryCode = "DE" },
    },
    Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
    PaymentInstructions = new PaymentInstructions
    {
        TypeCode = PaymentMeansCodes.SepaCreditTransfer,
        CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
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
            Item = new Item { Name = "Software architecture consulting" },
        },
        new InvoiceLine
        {
            Id = "2",
            Quantity = 1m,
            UnitCode = UnitCodes.One,
            Price = new PriceDetails { NetPrice = 39.90m },
            VatCategoryCode = VatCategoryCodes.StandardRate,
            VatRate = 7m,
            Item = new Item { Name = "Reference book" },
        },
    ],
});

var xml = CiiWriter.ToBytes(invoice);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
File.WriteAllBytes(path, xml);

var report = CiiSchemaValidator.Validate(xml);
var totals = TotalsVerifier.Verify(invoice);
var roundTrip = CiiReader.Read(xml) == invoice;

Console.WriteLine($"wrote {path} ({xml.Length} bytes), amount due {invoice.Totals.AmountDue} {invoice.CurrencyCode}");
Console.WriteLine($"XSD: {(report.IsValid ? "valid" : "INVALID")}, totals: {(totals.Count == 0 ? "consistent" : "INCONSISTENT")}, round trip: {(roundTrip ? "equal" : "DIFFERENT")}");
foreach (var issue in report.Issues.Concat(totals))
{
    Console.WriteLine($"  {issue}");
}

return report.IsValid && totals.Count == 0 && roundTrip ? 0 : 1;
