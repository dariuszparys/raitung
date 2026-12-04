using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>Invoices used across the tests. All of them are fictitious.</summary>
internal static class TestInvoices
{
    public static Party Seller { get; } = new()
    {
        Name = "Muster Software GmbH",
        VatIdentifier = "DE123456789",
        ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
        Address = new PostalAddress { Line1 = "Musterstraße 1", City = "Berlin", PostCode = "10115", CountryCode = "DE" },
        Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
    };

    public static Party Buyer { get; } = new()
    {
        Name = "Beispiel AG",
        ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
        Address = new PostalAddress { Line1 = "Beispielweg 2", City = "München", PostCode = "80331", CountryCode = "DE" },
    };

    public static PaymentInstructions SepaTransfer { get; } = new()
    {
        TypeCode = PaymentMeansCodes.SepaCreditTransfer,
        CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
    };

    public static Invoice Minimum() => new()
    {
        Number = "MIN-1",
        IssueDate = new DateOnly(2026, 12, 1),
        CurrencyCode = "EUR",
        SpecificationIdentifier = InvoiceProfiles.Minimum.SpecificationIdentifier,
        Seller = new Party { Name = "Seller", VatIdentifier = "DE123456789", Address = new PostalAddress { CountryCode = "DE" } },
        Buyer = new Party { Name = "Buyer" },
        Totals = new DocumentTotals { TaxExclusiveTotal = 100m, VatTotal = 19m, TaxInclusiveTotal = 119m, AmountDue = 119m },
    };

    /// <summary>One line, 19 %: the invoice of the M0 PDF spike, computed by the calculator.</summary>
    public static Invoice Simple() => InvoiceCalculator.Calculate(new Invoice
    {
        Number = "RE-2026-0001",
        IssueDate = new DateOnly(2026, 12, 3),
        CurrencyCode = "EUR",
        PaymentDueDate = new DateOnly(2027, 1, 2),
        Seller = Seller,
        Buyer = Buyer,
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
        PaymentInstructions = SepaTransfer,
        Lines =
        [
            new InvoiceLine
            {
                Id = "1",
                Quantity = 10m,
                UnitCode = UnitCodes.Hour,
                Price = new PriceDetails { NetPrice = 100.00m },
                VatCategoryCode = VatCategoryCodes.StandardRate,
                VatRate = 19m,
                Item = new Item { Name = "Beratung Softwarearchitektur" },
            },
        ],
    });

    /// <summary>Several VAT rates, line and document level allowances and charges, prepaid and rounding amounts.</summary>
    public static Invoice MultiRate() => InvoiceCalculator.Calculate(new Invoice
    {
        Number = "RE-2026-0002",
        IssueDate = new DateOnly(2026, 12, 3),
        CurrencyCode = "EUR",
        PaymentTerms = "Payable within 14 days.",
        Seller = Seller,
        Buyer = Buyer,
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 12, 1) },
        PaymentInstructions = SepaTransfer,
        Lines =
        [
            Line("1", 3m, 19.99m, VatCategoryCodes.StandardRate, 19m) with
            {
                Allowances = [new LineAllowanceCharge { BaseAmount = 59.97m, Percentage = 5m, ReasonCode = "95", Reason = "Discount" }],
            },
            Line("2", 1.5m, 33.33m, VatCategoryCodes.StandardRate, 7m) with
            {
                Charges = [new LineAllowanceCharge { Amount = 2.50m, ReasonCode = "PC", Reason = "Packing" }],
            },
            Line("3", 2m, 12.345m, VatCategoryCodes.StandardRate, 19m),
            Line("4", 1m, 80m, VatCategoryCodes.ZeroRated, 0m),
        ],
        Allowances =
        [
            new DocumentAllowanceCharge
            {
                BaseAmount = 100m, Percentage = 2.5m, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 19m,
                ReasonCode = "95", Reason = "Loyalty discount",
            },
        ],
        Charges =
        [
            new DocumentAllowanceCharge
            {
                Amount = 4.90m, VatCategoryCode = VatCategoryCodes.StandardRate, VatRate = 7m, ReasonCode = "FC", Reason = "Freight",
            },
        ],
        Totals = new DocumentTotals { PrepaidAmount = 50m, RoundingAmount = -0.01m },
    });

    /// <summary>
    /// A credit note (381) with negative quantities, a negative midpoint (−0.005 → −0.01) and a zero rated line whose
    /// tax would be a negative zero.
    /// </summary>
    public static Invoice CreditNote() => InvoiceCalculator.Calculate(new Invoice
    {
        Number = "GS-2026-0001",
        IssueDate = new DateOnly(2026, 12, 3),
        TypeCode = InvoiceTypeCodes.CreditNote,
        CurrencyCode = "EUR",
        PaymentTerms = "Credited to your account.",
        Seller = Seller,
        Buyer = Buyer,
        PrecedingInvoices = [new PrecedingInvoiceReference { Number = "RE-2026-0001", IssueDate = new DateOnly(2026, 12, 1) }],
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
        Lines =
        [
            Line("1", -1m, 0.125m, VatCategoryCodes.StandardRate, 19m),
            Line("2", -2m, 100m, VatCategoryCodes.StandardRate, 19m),
            Line("3", -1m, 10m, VatCategoryCodes.ZeroRated, 0m),
        ],
    });

    /// <summary>Reverse charge and exempt categories with exemption reasons, and an invoice outside the scope of VAT.</summary>
    public static Invoice ReverseCharge() => InvoiceCalculator.Calculate(new Invoice
    {
        Number = "RE-2026-0003",
        IssueDate = new DateOnly(2026, 12, 3),
        CurrencyCode = "EUR",
        PaymentDueDate = new DateOnly(2027, 1, 2),
        Seller = Seller,
        Buyer = Buyer with { VatIdentifier = "ATU12345678", Address = Buyer.Address! with { CountryCode = "AT", City = "Wien", PostCode = "1010" } },
        Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
        PaymentInstructions = SepaTransfer,
        Lines = [Line("1", 4m, 250m, VatCategoryCodes.ReverseCharge, 0m)],
        VatBreakdown =
        [
            new VatBreakdown
            {
                CategoryCode = VatCategoryCodes.ReverseCharge,
                ExemptionReason = "Reverse charge",
                ExemptionReasonCode = "VATEX-EU-AE",
            },
        ],
    });

    /// <summary>The C# twin of <c>Fixtures/full-en16931.xml</c>.</summary>
    public static Invoice Full() => new()
    {
        Number = "RE-2026-0042",
        IssueDate = new DateOnly(2026, 12, 3),
        TypeCode = "380",
        CurrencyCode = "EUR",
        VatAccountingCurrencyCode = "USD",
        VatPointDateCode = VatPointDateCodes.InvoiceDate,
        PaymentDueDate = new DateOnly(2027, 1, 2),
        BuyerReference = "04011000-12345-34",
        Project = new ProjectReference { Id = "PRJ-42", Name = "Project Apollo" },
        ContractReference = "CONTRACT-7",
        PurchaseOrderReference = "PO-2026-99",
        SalesOrderReference = "SO-2026-17",
        ReceivingAdviceReference = "RA-6",
        DespatchAdviceReference = "DA-5",
        TenderOrLotReference = "LOT-3",
        InvoicedObjectIdentifier = new Identifier("METER-0815", "AAB"),
        BuyerAccountingReference = "8400",
        PaymentTerms = "Payable within 30 days without deduction.",
        Notes =
        [
            new Note { Text = "Thank you for your order." },
            new Note { Text = "Delivery terms: free on board.", SubjectCode = "AAI" },
        ],
        BusinessProcessType = "urn:example:process:billing",
        SpecificationIdentifier = "urn:cen.eu:en16931:2017",
        PrecedingInvoices = [new PrecedingInvoiceReference { Number = "RE-2026-0001", IssueDate = new DateOnly(2026, 10, 1) }],
        Seller = new Party
        {
            Name = "Muster Software GmbH",
            TradingName = "Muster Software",
            Identifiers = [new Identifier("SELLER-1"), new Identifier("4000001000005", "0088")],
            LegalRegistrationIdentifier = new Identifier("HRB 12345", "0002"),
            VatIdentifier = "DE123456789",
            TaxRegistrationIdentifier = "30/123/45678",
            AdditionalLegalInformation = "Registered at Amtsgericht Berlin-Charlottenburg",
            ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
            Address = new PostalAddress
            {
                Line1 = "Musterstraße 1", Line2 = "Building B", Line3 = "Third floor", City = "Berlin", PostCode = "10115",
                CountrySubdivision = "Berlin", CountryCode = "DE",
            },
            Contact = new Contact
            {
                Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example",
            },
        },
        Buyer = new Party
        {
            Name = "Beispiel AG",
            TradingName = "Beispiel",
            Identifiers = [new Identifier("4000001000029", "0088")],
            LegalRegistrationIdentifier = new Identifier("HRB 67890", "0002"),
            VatIdentifier = "DE987654321",
            ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
            Address = new PostalAddress { Line1 = "Beispielweg 2", City = "München", PostCode = "80331", CountryCode = "DE" },
            Contact = new Contact { DepartmentName = "Purchasing", Telephone = "+49 89 7654321", Email = "max@beispiel.example" },
        },
        Payee = new Payee
        {
            Name = "Factoring Bank AG",
            Identifier = new Identifier("4000001000043", "0088"),
            LegalRegistrationIdentifier = new Identifier("HRB 555", "0002"),
        },
        TaxRepresentative = new TaxRepresentative
        {
            Name = "Steuer Vertretung GmbH",
            VatIdentifier = "DE111222333",
            Address = new PostalAddress { Line1 = "Hafenstraße 3", City = "Hamburg", PostCode = "20095", CountryCode = "DE" },
        },
        Delivery = new Delivery
        {
            Name = "Beispiel AG Warehouse",
            LocationIdentifier = new Identifier("4000001000036", "0088"),
            ActualDeliveryDate = new DateOnly(2026, 11, 30),
            Address = new PostalAddress { Line1 = "Lagerweg 5", City = "Garching", PostCode = "85748", CountryCode = "DE" },
        },
        InvoicingPeriod = new Period { Start = new DateOnly(2026, 11, 1), End = new DateOnly(2026, 11, 30) },
        PaymentInstructions = new PaymentInstructions
        {
            TypeCode = "58",
            TypeText = "SEPA credit transfer",
            RemittanceInformation = "RE-2026-0042",
            CreditTransfers =
            [
                new CreditTransfer { Iban = "DE02120300000000202051", AccountName = "Muster Software GmbH", ServiceProviderIdentifier = "BYLADEM1001" },
                new CreditTransfer { ProprietaryId = "123456789" },
            ],
            Card = new PaymentCard { PrimaryAccountNumber = "5678", HolderName = "Max Beispiel" },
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
                Amount = 10.00m, BaseAmount = 1000.00m, Percentage = 1m, VatCategoryCode = "S", VatRate = 19m, Reason = "Loyalty discount", ReasonCode = "95",
            },
        ],
        Charges =
        [
            new DocumentAllowanceCharge { Amount = 15.00m, VatCategoryCode = "S", VatRate = 19m, Reason = "Freight", ReasonCode = "FC" },
        ],
        Totals = new DocumentTotals
        {
            LineNetTotal = 1155.00m,
            AllowanceTotal = 10.00m,
            ChargeTotal = 15.00m,
            TaxExclusiveTotal = 1160.00m,
            VatTotal = 186.90m,
            VatTotalInAccountingCurrency = 201.85m,
            TaxInclusiveTotal = 1346.90m,
            PrepaidAmount = 100.00m,
            RoundingAmount = 0.10m,
            AmountDue = 1247.00m,
        },
        VatBreakdown =
        [
            new VatBreakdown { TaxableAmount = 910.00m, TaxAmount = 172.90m, CategoryCode = "S", Rate = 19m },
            new VatBreakdown { TaxableAmount = 200.00m, TaxAmount = 14.00m, CategoryCode = "S", Rate = 7m },
            new VatBreakdown
            {
                TaxableAmount = 50.00m, TaxAmount = 0.00m, CategoryCode = "E", Rate = 0m,
                ExemptionReason = "Exempt educational service", ExemptionReasonCode = "VATEX-EU-132-1I",
            },
        ],
        SupportingDocuments =
        [
            new SupportingDocument
            {
                Reference = "TIMESHEET-11",
                Description = "Timesheet November",
                ExternalLocation = "https://muster.example/timesheets/11",
                Attachment = new Attachment
                {
                    MimeCode = "application/pdf",
                    FileName = "timesheet-11.pdf",
                    Content = "%PDF-1.7\n% Rechnungswerk test attachment\n"u8.ToArray(), // bytes fixed by the oracle corpora; predates the rename
                },
            },
        ],
        Lines =
        [
            new InvoiceLine
            {
                Id = "1",
                Note = "First line note",
                ObjectIdentifier = new Identifier("OBJ-LINE-1", "ABZ"),
                Quantity = 10m,
                UnitCode = "C62",
                NetAmount = 905.00m,
                PurchaseOrderLineReference = "10",
                BuyerAccountingReference = "4711",
                Period = new Period { Start = new DateOnly(2026, 11, 1), End = new DateOnly(2026, 11, 15) },
                Allowances = [new LineAllowanceCharge { Amount = 100.00m, BaseAmount = 1000.00m, Percentage = 10m, Reason = "Discount", ReasonCode = "95" }],
                Charges = [new LineAllowanceCharge { Amount = 5.00m, BaseAmount = 1000.00m, Percentage = 0.5m, Reason = "Packing", ReasonCode = "PC" }],
                Price = new PriceDetails
                {
                    NetPrice = 100.00m, PriceDiscount = 20.00m, GrossPrice = 120.00m, BaseQuantity = 1m, BaseQuantityUnitCode = "C62",
                },
                VatCategoryCode = "S",
                VatRate = 19m,
                Item = new Item
                {
                    Name = "Widget",
                    Description = "A widget for testing",
                    SellerIdentifier = "ART-1",
                    BuyerIdentifier = "B-ART-1",
                    StandardIdentifier = new Identifier("4012345000016", "0160"),
                    Classifications = [new ItemClassification { Code = "27-05-01", ListId = "TST", ListVersionId = "19.05.01" }],
                    OriginCountryCode = "DE",
                    Properties = [new ItemProperty("Colour", "Blue")],
                },
            },
            new InvoiceLine
            {
                Id = "2",
                Quantity = 2.5m,
                UnitCode = "HUR",
                NetAmount = 200.00m,
                Price = new PriceDetails { NetPrice = 80.00m },
                VatCategoryCode = "S",
                VatRate = 7m,
                Item = new Item { Name = "Consulting" },
            },
            new InvoiceLine
            {
                Id = "3",
                Quantity = 1m,
                UnitCode = "C62",
                NetAmount = 50.00m,
                Price = new PriceDetails { NetPrice = 50.00m },
                VatCategoryCode = "E",
                VatRate = 0m,
                Item = new Item { Name = "Training course" },
            },
        ],
    };

    /// <summary>
    /// <see cref="Full"/> as a credit note (381) with a VAT point date (BT-7) instead of its code: in UBL a credit note
    /// carries the due date (BT-9), the project reference (BT-11) and the tax point date elsewhere than an invoice.
    /// </summary>
    public static Invoice FullCreditNote() => Full() with
    {
        Number = "GS-2026-0042",
        TypeCode = InvoiceTypeCodes.CreditNote,
        VatPointDate = new DateOnly(2026, 11, 30),
        VatPointDateCode = null,
    };

    /// <summary>Every generated sample, by name. These are the invoices checked with the XSD and with Mustang.</summary>
    public static IReadOnlyDictionary<string, Func<Invoice>> Generated { get; } = new Dictionary<string, Func<Invoice>>
    {
        ["simple"] = Simple,
        ["multi-rate"] = MultiRate,
        ["credit-note"] = CreditNote,
        ["reverse-charge"] = ReverseCharge,
        ["full"] = Full,
    };

    public static TheoryData<string> GeneratedNames => new(Generated.Keys);

    public static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static InvoiceLine Line(string id, decimal quantity, decimal price, string category, decimal rate) => new()
    {
        Id = id,
        Quantity = quantity,
        UnitCode = UnitCodes.One,
        Price = new PriceDetails { NetPrice = price },
        VatCategoryCode = category,
        VatRate = rate,
        Item = new Item { Name = $"Item {id}" },
    };
}
