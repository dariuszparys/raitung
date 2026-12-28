using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Pdf.Rendering.Tests;

public sealed class InvoiceDisplayProblemTests
{
    [Theory]
    [InlineData("urn:factur-x.eu:1p0:minimum")]
    [InlineData("  urn:example:custom:EN16931  ")]
    public void Unsupported_profile_reports_the_exact_supplied_identifier(string specification)
    {
        var invoice = TestInvoices.Simple() with { SpecificationIdentifier = specification };
        var error = Assert.Throws<InvoiceDisplayException>(() => InvoiceDisplayMapper.Map(invoice));

        Assert.Equal(new(DisplayProblemKind.UnsupportedProfile, "SpecificationIdentifier", specification), Assert.Single(error.Problems));
        Assert.Contains(specification, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_type_reports_the_supplied_code()
    {
        var invoice = TestInvoices.Simple() with { TypeCode = "384" };
        var error = Assert.Throws<InvoiceDisplayException>(() => InvoiceDisplayMapper.Map(invoice));
        Assert.Equal(new(DisplayProblemKind.UnsupportedDocumentType, "TypeCode", "384"), Assert.Single(error.Problems));
    }

    [Fact]
    public void XRechnung_financial_extensions_are_reported_on_their_own_groups()
    {
        var source = TestInvoices.Simple();
        var invoice = source with
        {
            ThirdPartyPayments = [new ThirdPartyPayment { Amount = 12.34m }],
            Lines = [source.Lines[0] with
            {
                SubLines = [new SubInvoiceLine { Id = "1.1", VatCategoryCode = "S", Item = new Item { Name = "Component" } }],
            }],
        };
        var error = Assert.Throws<InvoiceDisplayException>(() => InvoiceDisplayMapper.Map(invoice));
        Assert.Equal([new(DisplayProblemKind.UnsupportedFinancialTerm, "ThirdPartyPayments"),
            new(DisplayProblemKind.UnsupportedFinancialTerm, "Lines[0].SubLines")], error.Problems.ToArray());
    }

    [Fact]
    public void An_allowance_or_charge_without_an_amount_is_a_missing_value()
    {
        var source = TestInvoices.Simple();
        var document = new DocumentAllowanceCharge { Reason = "Discount", VatCategoryCode = "S", VatRate = 19m };
        var detail = new LineAllowanceCharge { Reason = "Discount" };
        AssertMissing(source with { Allowances = [document], Totals = source.Totals with { AllowanceTotal = 0m } }, "Allowances[0].Amount");
        AssertMissing(source with { Charges = [document], Totals = source.Totals with { ChargeTotal = 0m } }, "Charges[0].Amount");
        AssertMissing(source with { Lines = [source.Lines[0] with { Allowances = [detail], Charges = [detail] }] },
            "Lines[0].Allowances[0].Amount", "Lines[0].Charges[0].Amount");
    }

    [Fact]
    public void Missing_values_identify_the_affected_line_VAT_row_and_account()
    {
        var source = TestInvoices.Full();
        var invoice = source with
        {
            Buyer = source.Buyer with { Name = "  " },
            Lines = [source.Lines[0], source.Lines[1] with { UnitCode = null }, source.Lines[2]],
            VatBreakdown = [source.VatBreakdown[0], source.VatBreakdown[1] with { TaxableAmount = null }, source.VatBreakdown[2]],
            PaymentInstructions = source.PaymentInstructions! with
            {
                CreditTransfers = [source.PaymentInstructions.CreditTransfers[0], new CreditTransfer { AccountName = "Account without an ID" }],
            },
        };
        AssertMissing(invoice, "Buyer.Name", "Lines[1].UnitCode", "VatBreakdown[1].TaxableAmount", "PaymentInstructions.CreditTransfers[1].Iban");
    }

    [Fact]
    public void Intra_community_supply_identifies_its_destination_and_date_or_period()
    {
        var source = TestInvoices.Full();
        var invoice = source with
        {
            Delivery = null,
            InvoicingPeriod = null,
            VatBreakdown = [new VatBreakdown
            {
                CategoryCode = "K", Rate = 0m, TaxableAmount = 100m, TaxAmount = 0m, ExemptionReasonCode = "VATEX-EU-IC",
            }],
        };
        AssertMissing(invoice, "Delivery.Address", "Delivery.ActualDeliveryDate");
        AssertMissing(invoice with { InvoicingPeriod = source.InvoicingPeriod }, "Delivery.Address");
    }

    [Fact]
    public void Intra_community_lines_allowances_and_charges_each_require_party_VAT_identifiers()
    {
        var source = TestInvoices.Full();
        var invoice = source with
        {
            Seller = source.Seller with { VatIdentifier = null },
            Buyer = source.Buyer with { VatIdentifier = " " },
            TaxRepresentative = null,
        };
        const string category = VatCategoryCodes.IntraCommunitySupply;
        var line = invoice.Lines[1] with { VatCategoryCode = category, VatRate = 0m };
        var allowance = invoice.Allowances[0] with { VatCategoryCode = category, VatRate = 0m };
        var charge = invoice.Charges[0] with { VatCategoryCode = category, VatRate = 0m };

        AssertMissing(invoice with { Lines = [invoice.Lines[0], line] }, "Seller.VatIdentifier", "Buyer.VatIdentifier");
        AssertMissing(invoice with { Allowances = [allowance] }, "Seller.VatIdentifier", "Buyer.VatIdentifier");
        AssertMissing(invoice with { Charges = [charge] }, "Seller.VatIdentifier", "Buyer.VatIdentifier");
    }

    [Fact]
    public void Tax_representative_can_supply_the_VAT_identifier_for_the_seller_only()
    {
        var source = TestInvoices.Full();
        var invoice = source with
        {
            Lines = [source.Lines[0] with { VatCategoryCode = VatCategoryCodes.IntraCommunitySupply, VatRate = 0m }],
            Seller = source.Seller with { VatIdentifier = null },
        };
        InvoiceDisplayMapper.Map(invoice);
        InvoiceDisplayMapper.Map(invoice with { Seller = source.Seller, TaxRepresentative = null });

        AssertMissing(invoice with { Buyer = source.Buyer with { VatIdentifier = null } }, "Buyer.VatIdentifier");
        AssertMissing(invoice with { TaxRepresentative = source.TaxRepresentative! with { VatIdentifier = " " } }, "TaxRepresentative.VatIdentifier");
    }

    [Fact]
    public void Required_groups_and_totals_cannot_be_substituted_with_zero()
    {
        var source = TestInvoices.Simple();
        var invoice = source with
        {
            Number = "", CurrencyCode = "", Lines = [], VatBreakdown = [],
            Totals = source.Totals with { LineNetTotal = null, VatTotal = null },
        };
        AssertMissing(invoice, "Number", "CurrencyCode", "Lines", "VatBreakdown", "Totals.LineNetTotal", "Totals.VatTotal");
    }

    [Fact]
    public void Accounting_VAT_amount_and_its_currency_are_required_together()
    {
        var source = TestInvoices.Full();
        AssertMissing(source with { VatAccountingCurrencyCode = null }, "VatAccountingCurrencyCode");
        AssertMissing(source with { Totals = source.Totals with { VatTotalInAccountingCurrency = null } }, "Totals.VatTotalInAccountingCurrency");
    }

    [Fact]
    public void Price_discount_and_price_base_unit_require_their_corresponding_values()
    {
        var source = TestInvoices.Simple();
        var line = source.Lines[0];
        var price = line.Price with { PriceDiscount = 3.00m, BaseQuantityUnitCode = "HUR" };
        AssertMissing(source with { Lines = [line with { Price = price }] }, "Lines[0].Price.GrossPrice", "Lines[0].Price.BaseQuantity");
    }

    private static void AssertMissing(Invoice invoice, params string[] paths)
    {
        var error = Assert.Throws<InvoiceDisplayException>(() => InvoiceDisplayMapper.Map(invoice));
        Assert.Equal(paths.Order(StringComparer.Ordinal),
            error.Problems.Select(problem =>
            {
                Assert.Equal(DisplayProblemKind.MissingValue, problem.Kind);
                return problem.Source;
            }).Order(StringComparer.Ordinal));
    }
}
