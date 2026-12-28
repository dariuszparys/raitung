using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>Synthetic EXTENDED invoices with values that other targets have no place for.</summary>
internal static class RejectedValueSamples
{
    /// <summary>Every value that <c>WithoutRejectedValues</c> removes, on the valid invoice from <see cref="Plain"/>.</summary>
    public static Invoice Extended()
    {
        var plain = Plain();
        var line = plain.Lines[0];
        var heading = line with
        {
            Id = "H",
            SubtypeCode = LineSubtypeCodes.Group,
            Quantity = 0m,
            UnitCode = null,
            NetAmount = 0m,
            VatCategoryCode = "",
            VatRate = null,
            Item = new Item { Name = "Heading" },
            Price = new PriceDetails { NetPrice = 0m },
            OmittedValues = OmittedLineValues.Quantity | OmittedLineValues.NetPrice | OmittedLineValues.NetAmount | OmittedLineValues.VatCategory,
        };
        return plain with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Payer = new ExtendedParty { Name = "Muster Zentrale GmbH" },
            Invoicee = new ExtendedParty { Name = "Muster Rechnungsstelle GmbH" },
            InvoiceIssuerReference = "REF-1",
            Quotation = new QuotationReference { Id = "ANG-1" },
            CurrencyExchange = new CurrencyExchange { SourceCurrencyCode = "EUR", TargetCurrencyCode = "USD", Rate = 1.1m },
            Payee = plain.Payee! with { Details = new PayeeDetails { TradingName = "Factoring" } },
            Delivery = plain.Delivery! with { Details = new DeliveryPartyDetails { TradingName = "Lager" } },
            AdvancePayments = [new AdvancePayment { Amount = 10m }],
            Allowances = [.. plain.Allowances.Select(item => item with { AmountIncludingVat = 1m, VatExemptionReason = "Reason", VatExemptionReasonCode = "VATEX-EU-O" })],
            Charges = [.. plain.Charges.Select(item => item with { NonVatTaxCode = "ENV", AmountIncludingVat = 1m })],
            VatBreakdown = [.. plain.VatBreakdown.Select(item => item with { TaxableAmountIncludingVat = 119m })],
            Lines =
            [
                heading,
                line with
                {
                    ParentLineId = "H",
                    SubtypeCode = LineSubtypeCodes.Detail,
                    AmountIncludingVat = 119m,
                    VatExemptionReason = "Reason",
                    VatExemptionReasonCode = "VATEX-EU-O",
                    Quotation = new LineQuotationReference { Id = "ANG-1" },
                    Charges = [.. line.Charges.Select(item => item with { NonVatTaxCode = "ENV", AmountIncludingVat = 1m })],
                    Item = line.Item with
                    {
                        Properties =
                        [
                            .. line.Item.Properties.Select(item => item with { TypeCode = "A", TypeCodeListId = "7143", Measure = 1m, MeasureUnitCode = "KGM" }),
                            new ItemProperty("Weight", "") { Measure = 2m, MeasureUnitCode = "KGM" },
                        ],
                        Instances = [new ItemInstance { SerialNumber = "SN-1001" }],
                        Components = [new ItemComponent { Name = "Part" }],
                    },
                    Price = line.Price with
                    {
                        GrossPrice = 110m,
                        GrossPriceIncludingVat = 130.9m,
                        Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 10m, Reason = "Rabatt", AmountIncludingVat = 11.9m }],
                        NetPriceVat = new PriceVat { TaxAmount = 19m, CategoryCode = "S", Rate = 19m, PriceIncludingVat = 119m },
                        GrossPriceVariations = [new GrossPriceVariation { TypeCode = PriceTypeCodes.OldPrice, Amount = 120m }],
                        NetPriceVariations = [new NetPriceVariation { TypeCode = PriceTypeCodes.OldPrice, Amount = 105m }],
                        EffectiveNetPrice = new EffectiveNetPrice { Amount = 99m },
                    },
                },
            ],
        };
    }

    /// <summary>What is left of <see cref="Extended"/> in a target without the EXTENDED terms, apart from BT-24.</summary>
    public static Invoice Plain()
    {
        var sample = TestInvoices.Simple();
        return sample with
        {
            Payee = new Payee { Name = "Beispiel Factoring AG" },
            Delivery = new Delivery { Name = "Muster Lager" },
            Allowances = [new DocumentAllowanceCharge { Amount = 5m, VatCategoryCode = "S", VatRate = 19m, Reason = "Rabatt" }],
            Charges = [new DocumentAllowanceCharge { Amount = 5m, VatCategoryCode = "S", VatRate = 19m, Reason = "Umweltabgabe" }],
            Totals = sample.Totals with { PrepaidAmount = 10m, AllowanceTotal = 5m, ChargeTotal = 5m, AmountDue = sample.Totals.AmountDue - 10m },
            Lines =
            [
                sample.Lines[0] with
                {
                    Charges = [new LineAllowanceCharge { Amount = 0m, Reason = "Umweltabgabe" }],
                    Item = sample.Lines[0].Item with { Properties = [new ItemProperty("Farbe", "Blau")] },
                },
            ],
        };
    }
}
