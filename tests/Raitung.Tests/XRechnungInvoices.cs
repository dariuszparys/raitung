using Raitung.Calculation;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

/// <summary>
/// XRechnung 3.0 samples, written as CII and as UBL by the M4 tests. All of them are fictitious. They are kept apart
/// from <see cref="TestInvoices.Generated"/>, whose samples are Factur-X EN 16931 invoices.
/// </summary>
internal static class XRechnungInvoices
{
    /// <summary>The Leitweg-ID 04011000-12345-03: coarse address 04011000, fine address 12345.</summary>
    public static string LeitwegId { get; } = Raitung.XRechnung.LeitwegId.Create("04011000", "12345");

    /// <summary><see cref="TestInvoices.Simple"/> as an XRechnung.</summary>
    public static Invoice Simple() => XRechnungInvoice.Prepare(TestInvoices.Simple() with
    {
        Number = "XR-2026-0001",
        BuyerReference = LeitwegId,
    });

    /// <summary><see cref="TestInvoices.CreditNote"/> as an XRechnung: XRechnung demands payment instructions here too.</summary>
    public static Invoice CreditNote() => XRechnungInvoice.Prepare(TestInvoices.CreditNote() with
    {
        Number = "XR-GS-2026-0001",
        BuyerReference = LeitwegId,
        PaymentInstructions = TestInvoices.SepaTransfer,
    });

    /// <summary>
    /// A rich XRechnung: SEPA direct debit with a payee, a Leitweg-ID with letters, cash discount terms, notes with
    /// subject codes, two VAT rates, allowances and charges, an invoicing period, a delivery address and an attachment.
    /// </summary>
    public static Invoice Full() => XRechnungInvoice.Prepare(InvoiceCalculator.Calculate(new Invoice
    {
        Number = "XR-2026-0042",
        IssueDate = new DateOnly(2026, 12, 3),
        CurrencyCode = "EUR",
        PaymentDueDate = new DateOnly(2027, 1, 2),
        BuyerReference = Raitung.XRechnung.LeitwegId.Create("991", "33333TEST"),
        Project = new ProjectReference { Id = "PRJ-42" },
        ContractReference = "CONTRACT-7",
        PurchaseOrderReference = "PO-2026-99",
        TenderOrLotReference = "LOT-3",
        BuyerAccountingReference = "8400",
        PaymentTerms = "Zahlbar innerhalb von 30 Tagen.\n#SKONTO#TAGE=14#PROZENT=2.00#\n",
        Notes =
        [
            new Note { Text = "Thank you for your order." },
            new Note { Text = "Delivery free of charge.", SubjectCode = "AAI" },
        ],
        PrecedingInvoices = [new PrecedingInvoiceReference { Number = "XR-2026-0001", IssueDate = new DateOnly(2026, 10, 1) }],
        Seller = TestInvoices.Seller with
        {
            TradingName = "Muster Software",
            LegalRegistrationIdentifier = new Identifier("HRB 12345"),
            TaxRegistrationIdentifier = "30/123/45678",
            AdditionalLegalInformation = "Registered at Amtsgericht Berlin-Charlottenburg",
        },
        Buyer = TestInvoices.Buyer with
        {
            Contact = new Contact { Name = "Max Beispiel", Telephone = "+49 89 7654321", Email = "max@beispiel.example" },
        },
        Payee = new Payee { Name = "Factoring Bank AG", LegalRegistrationIdentifier = new Identifier("HRB 555") },
        Delivery = new Delivery
        {
            Name = "Beispiel AG Warehouse",
            Address = new PostalAddress { Line1 = "Lagerweg 5", City = "Garching", PostCode = "85748", CountryCode = "DE" },
        },
        InvoicingPeriod = new Period { Start = new DateOnly(2026, 11, 1), End = new DateOnly(2026, 11, 30) },
        PaymentInstructions = new PaymentInstructions
        {
            TypeCode = PaymentMeansCodes.SepaDirectDebit,
            RemittanceInformation = "XR-2026-0042",
            DirectDebit = new DirectDebit
            {
                MandateReference = "MANDATE-2026-1",
                CreditorIdentifier = "DE98ZZZ09999999999",
                DebitedAccountIdentifier = "DE75512108001245126199",
            },
        },
        Allowances =
        [
            new DocumentAllowanceCharge
            {
                BaseAmount = 1000.00m, Percentage = 1m, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 19m,
                Reason = "Loyalty discount", ReasonCode = "95",
            },
        ],
        Charges =
        [
            new DocumentAllowanceCharge
            {
                Amount = 15.00m, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 19m, Reason = "Freight", ReasonCode = "FC",
            },
        ],
        SupportingDocuments =
        [
            new SupportingDocument
            {
                Reference = "TIMESHEET-11",
                Description = "Timesheet November",
                Attachment = new Attachment
                {
                    MimeCode = "application/pdf",
                    FileName = "timesheet-11.pdf",
                    Content = "%PDF-1.7\n% Rechnungswerk test attachment\n"u8.ToArray(), // bytes fixed by the oracle corpora; predates the rename
                },
            },
            new SupportingDocument { Reference = "SPEC-1", ExternalLocation = "https://muster.example/specifications/1" },
        ],
        Lines =
        [
            new InvoiceLine
            {
                Id = "1",
                Note = "Licences for November",
                Quantity = 10m,
                UnitCode = UnitCodes.One,
                PurchaseOrderLineReference = "10",
                Period = new Period { Start = new DateOnly(2026, 11, 1), End = new DateOnly(2026, 11, 30) },
                Allowances = [new LineAllowanceCharge { BaseAmount = 1200.00m, Percentage = 10m, Reason = "Discount", ReasonCode = "95" }],
                Price = new PriceDetails { NetPrice = 100.00m, PriceDiscount = 20.00m, GrossPrice = 120.00m },
                VatCategoryCode = VatCategoryCodes.StandardRate,
                VatRate = 19m,
                Item = new Item
                {
                    Name = "Software licence",
                    Description = "Licence per seat and month",
                    SellerIdentifier = "LIC-1",
                    Classifications = [new ItemClassification { Code = "48218000", ListId = "STI" }],
                    Properties = [new ItemProperty("Edition", "Professional")],
                },
            },
            new InvoiceLine
            {
                Id = "2",
                Quantity = 2.5m,
                UnitCode = UnitCodes.Hour,
                Price = new PriceDetails { NetPrice = 80.00m },
                VatCategoryCode = VatCategoryCodes.StandardRate,
                VatRate = 7m,
                Item = new Item { Name = "Training" },
            },
        ],
    }));

    /// <summary>Every XRechnung sample, by name.</summary>
    public static IReadOnlyDictionary<string, Func<Invoice>> Generated { get; } = new Dictionary<string, Func<Invoice>>
    {
        ["xrechnung-simple"] = Simple,
        ["xrechnung-credit-note"] = CreditNote,
        ["xrechnung-full"] = Full,
    };

    public static TheoryData<string> GeneratedNames => new(Generated.Keys);
}
