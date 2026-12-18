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

    /// <summary>The EXTENDED pricing samples for the two Factur-X release oracles.</summary>
    public static IReadOnlyDictionary<string, Func<Invoice>> Pricing { get; } = new Dictionary<string, Func<Invoice>>
    {
        ["price-decrease"] = PriceDecrease,
        ["price-adjustments"] = Adjustments,
        ["price-rounding"] = Rounding,
        ["price-optional"] = OptionalPrices,
        ["price-exemptions"] = ExemptionGroups,
        ["price-both-releases"] = BothReleases,
    };

    public static Invoice Extended() => Simple() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };

    public static Invoice PriceDecrease()
    {
        var invoice = Extended();
        var line = invoice.Lines[0];
        var oldGross = new GrossPriceVariation
        {
            TypeCode = PriceTypeCodes.OldPrice, Amount = 120.56780m, BaseQuantity = 2m, BaseQuantityUnitCode = line.UnitCode,
        };
        var newGross = oldGross with { TypeCode = PriceTypeCodes.NewPrice, Amount = 20.56780m };
        var oldNet = new NetPriceVariation
        {
            TypeCode = PriceTypeCodes.OldPrice, Amount = 120.56780m, BaseQuantity = 2m, BaseQuantityUnitCode = line.UnitCode,
        };
        var newNet = oldNet with { TypeCode = PriceTypeCodes.NewPrice, Amount = 20.56780m };
        var price = new PriceDetails
        {
            NetPrice = -100m,
            GrossPrice = -100m,
            BaseQuantity = 2m,
            BaseQuantityUnitCode = line.UnitCode,
            GrossPriceVariations = [oldGross, newGross],
            NetPriceVariations = [newNet, oldNet],
            EffectiveNetPrice = new EffectiveNetPrice { Amount = -100m, BaseQuantity = 2m, BaseQuantityUnitCode = line.UnitCode },
        };
        return InvoiceCalculator.Calculate(invoice with { Number = "FX-1", Lines = [line with { Price = price }] });
    }

    public static Invoice Adjustments()
    {
        var invoice = Extended();
        var line = invoice.Lines[0];
        var price = new PriceDetails
        {
            GrossPrice = 113m,
            GrossPriceIncludingVat = 134.47m,
            Adjustments =
            [
                new PriceAdjustment
                {
                    IsCharge = false, BaseAmount = 100m, Percentage = 10m, Amount = 10m, AmountIncludingVat = 11.90m,
                    Reason = "Discount", ReasonCode = "95",
                },
                new PriceAdjustment { IsCharge = true, Amount = 1m, AmountIncludingVat = 1.19m, ReasonCode = "PC" },
                new PriceAdjustment { IsCharge = false, Amount = 5m, AmountIncludingVat = 5.95m },
                new PriceAdjustment { IsCharge = true, Amount = 1m, AmountIncludingVat = 1.19m, NonVatTaxCode = "AAE" },
            ],
            NetPrice = 100m,
            NetPriceVat = new PriceVat { CategoryCode = "S", Rate = 19m, TaxAmount = 19m, PriceIncludingVat = 119m },
            BaseQuantity = 2m,
            BaseQuantityUnitCode = line.UnitCode,
            EffectiveNetPrice = new EffectiveNetPrice { Amount = 98.40m, BaseQuantity = 2m, BaseQuantityUnitCode = line.UnitCode },
        };
        var detail = line with
        {
            Price = price,
            Allowances = [new LineAllowanceCharge { Amount = 10m, AmountIncludingVat = 11.90m, ReasonCode = "95" }],
            Charges = [new LineAllowanceCharge { Amount = 2m, AmountIncludingVat = 2.38m, NonVatTaxCode = "AAE", Reason = "Duty" }],
            NetAmount = 492m,
            AmountIncludingVat = 585.48m,
        };
        var allowance = new DocumentAllowanceCharge
        {
            VatCategoryCode = "S", VatRate = 19m, Amount = 2m, AmountIncludingVat = 2.38m, ReasonCode = "95",
        };
        var charge = allowance with { Amount = 1m, AmountIncludingVat = 1.19m, ReasonCode = null, NonVatTaxCode = "AAE", Reason = "Duty" };
        var fee = new LogisticsServiceCharge
        {
            Description = "Dispatch", Amount = 3m,
            Taxes = [new LogisticsChargeVat { CategoryCode = "S", Rate = 19m, AmountIncludingVat = 3.57m }],
        };
        return invoice with
        {
            Number = "FX-2", Lines = [detail], Allowances = [allowance], Charges = [charge], LogisticsServiceCharges = [fee],
            VatBreakdown = [invoice.VatBreakdown[0] with { TaxableAmount = 494m, TaxAmount = 93.86m, TaxableAmountIncludingVat = 587.86m }],
            Totals = new DocumentTotals
            {
                LineNetTotal = 492m, AllowanceTotal = 2m, ChargeTotal = 4m,
                TaxExclusiveTotal = 494m, VatTotal = 93.86m, TaxInclusiveTotal = 587.86m, AmountDue = 587.86m,
            },
        };
    }

    public static Invoice Rounding()
    {
        var invoice = Extended();
        var price = new PriceDetails { NetPrice = 8.39495798m, NetPriceVat = new PriceVat { PriceIncludingVat = 9.99m } };
        return invoice with
        {
            Number = "FX-3",
            Lines = [invoice.Lines[0] with { Quantity = 1m, Price = price, AmountIncludingVat = 9.99m, NetAmount = 8.39m }],
            VatBreakdown = [invoice.VatBreakdown[0] with { TaxableAmount = 8.39m, TaxAmount = 1.60m, TaxableAmountIncludingVat = 9.99m }],
            Totals = new DocumentTotals
            {
                LineNetTotal = 8.39m, TaxExclusiveTotal = 8.39m, VatTotal = 1.60m, TaxInclusiveTotal = 9.99m, AmountDue = 9.99m,
            },
        };
    }

    public static Invoice OptionalPrices()
    {
        var invoice = Extended();
        var price = new PriceDetails
        {
            NetPrice = 100m,
            GrossPriceVariations = [new GrossPriceVariation { TypeCode = PriceTypeCodes.OldPrice, Amount = 110m }],
            NetPriceVariations = [new NetPriceVariation { TypeCode = PriceTypeCodes.NewPrice, Amount = 115.01234567890123456789012345m }],
        };
        return invoice with { Number = "FX-4", Lines = [invoice.Lines[0] with { Price = price }] };
    }

    public static Invoice BothReleases()
    {
        var invoice = Extended();
        var price = new PriceDetails
        {
            GrossPrice = 110m,
            Adjustments =
            [
                new PriceAdjustment { IsCharge = false, Amount = 4m, Reason = "Discount" },
                new PriceAdjustment { IsCharge = false, Amount = 6m },
            ],
            NetPrice = 100m,
            NetPriceVat = new PriceVat { TaxAmount = 19m, Rate = 19m, CategoryCode = "S" },
        };
        return invoice with { Number = "FX-5", Lines = [invoice.Lines[0] with { Price = price, AmountIncludingVat = 1190m }] };
    }

    public static Invoice ExemptionGroups()
    {
        var invoice = Extended();
        var first = new DocumentAllowanceCharge
        {
            Reason = "Discount", VatCategoryCode = "E", VatRate = 0m, VatExemptionReason = "Exemption A", Amount = 2m, AmountIncludingVat = 2m,
        };
        var second = first with { Reason = "Fee", VatExemptionReason = "Exemption B", Amount = 1m, AmountIncludingVat = 1m };
        return invoice with
        {
            Number = "FX-6",
            Lines = [Exempt("1", 20m, first), Exempt("2", 30m, second)],
            Allowances = [first],
            Charges = [second],
            VatBreakdown =
            [
                new VatBreakdown { CategoryCode = "E", Rate = 0m, ExemptionReason = "Exemption A", TaxAmount = 0m, TaxableAmount = 18m, TaxableAmountIncludingVat = 18m },
                new VatBreakdown { CategoryCode = "E", Rate = 0m, ExemptionReason = "Exemption B", TaxAmount = 0m, TaxableAmount = 31m, TaxableAmountIncludingVat = 31m },
            ],
            Totals = new DocumentTotals
            {
                LineNetTotal = 50m, AllowanceTotal = 2m, ChargeTotal = 1m, TaxExclusiveTotal = 49m, VatTotal = 0m, TaxInclusiveTotal = 49m, AmountDue = 49m,
            },
        };

        InvoiceLine Exempt(string id, decimal amount, DocumentAllowanceCharge adjustment) => invoice.Lines[0] with
        {
            Id = id, Quantity = 1m, NetAmount = amount, AmountIncludingVat = amount,
            Price = new PriceDetails { NetPrice = amount, NetPriceVat = new PriceVat { PriceIncludingVat = amount } },
            VatCategoryCode = "E", VatRate = 0m, VatExemptionReason = adjustment.VatExemptionReason,
        };
    }

    /// <summary>Generated EN 16931 samples checked with the XSD and with Mustang.</summary>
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
