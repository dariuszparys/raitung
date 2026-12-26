using System.Globalization;
using Raitung.Cii;
using Raitung.Tests;

namespace Raitung.Pdf.Rendering.Tests;

public sealed class InvoiceDisplayTests
{
    [Theory]
    [InlineData("380", false, "Rechnung", "03.12.2026")]
    [InlineData("380", true, "Invoice", "3 December 2026")]
    [InlineData("381", false, "Gutschrift", "03.12.2026")]
    [InlineData("381", true, "Credit note", "3 December 2026")]
    public void Language_selects_the_heading_and_date_and_preserves_input_text(
        string typeCode, bool english, string heading, string date)
    {
        var source = TestInvoices.Full();
        const string description = "  Maßanfertigung\nfür Büro & Küche  ";
        var invoice = source with
        {
            TypeCode = typeCode,
            Lines = [source.Lines[0] with { Item = source.Lines[0].Item with { Description = description } }, .. source.Lines.Skip(1)],
        };
        var display = InvoiceDisplayMapper.Map(invoice, english ? InvoicePdfLanguage.English : InvoicePdfLanguage.German);

        Assert.Equal(heading, display.Label);
        Assert.Equal(date, Field(display, "IssueDate").Value);
        Assert.Equal("Muster Software GmbH", Field(display, "Seller.Name").Value);
        Assert.Equal("Musterstraße 1", Field(display, "Seller.Address.Line1").Value);
        Assert.Equal("Beispiel AG", Field(display, "Buyer.Name").Value);
        Assert.Equal("München", Field(display, "Buyer.Address.City").Value);
        Assert.Equal("Widget", Field(display, "Lines[0].Item.Name").Value);
        Assert.Equal(description, Field(display, "Lines[0].Item.Description").Value);
    }

    [Fact]
    public void Every_object_reference_is_shown_with_a_role_other_than_130()
    {
        var source = TestInvoices.Full();
        var line = source.Lines[0] with
        {
            ObjectIdentifier = new("LINE-1", "ABT"),
            AdditionalObjects = [new() { Identifier = new("LINE-2") }, new() { Identifier = new("LINE-3"), TypeCode = "916" }],
        };
        var display = InvoiceDisplayMapper.Map(source with { AdditionalInvoicedObjectIdentifiers = [new("A", "ABT"), new("B")], Lines = [line, .. source.Lines.Skip(1)] });
        Assert.Equal("A [ABT]", Field(display, "AdditionalInvoicedObjectIdentifiers[0]").Value);
        Assert.Equal("B", Field(display, "AdditionalInvoicedObjectIdentifiers[1]").Value);
        Assert.Equal("LINE-2", Field(display, "Lines[0].AdditionalObjects[0].Identifier").Value);
        Assert.Equal("LINE-3", Field(display, "Lines[0].AdditionalObjects[1].Identifier").Value);
        Assert.Equal(["Lines[0].AdditionalObjects[1].TypeCode"], Row(display, "Lines[0]").Fields.Select(f => f.Source).Where(p => p.EndsWith("TypeCode", StringComparison.Ordinal)));
    }

    [Fact]
    public void German_CII_invoice_keeps_its_totals_distinct_and_uses_the_accounting_currency_for_BT_111()
    {
        var invoice = CiiReader.Read(File.ReadAllBytes(TestInvoices.FixturePath("full-en16931.xml")));
        var display = InvoiceDisplayMapper.Map(invoice);
        var totals = Row(display, "Totals");

        Assert.Equal("Rechnung", display.Label);
        AssertField(totals, "Totals.TaxInclusiveTotal", "Bruttobetrag", "1.346,90 EUR");
        AssertField(totals, "Totals.PrepaidAmount", "Bereits gezahlt", "100,00 EUR");
        AssertField(totals, "Totals.RoundingAmount", "Rundungsbetrag", "0,10 EUR");
        AssertField(totals, "Totals.AmountDue", "Zahlbetrag", "1.247,00 EUR");
        AssertValues(totals,
            ("LineNetTotal", "1.155,00 EUR"), ("AllowanceTotal", "10,00 EUR"), ("ChargeTotal", "15,00 EUR"),
            ("TaxExclusiveTotal", "1.160,00 EUR"), ("VatTotal", "186,90 EUR"), ("VatTotalInAccountingCurrency", "201,85 USD"));
    }

    [Fact]
    public void German_invoice_keeps_each_line_with_its_own_price_basis_adjustments_and_tax()
    {
        var display = InvoiceDisplayMapper.Map(TestInvoices.Full());

        Assert.Collection(display.Children.Where(row => row.Property == "Lines"),
            first => AssertValues(first,
                ("Id", "1"), ("Item.Name", "Widget"), ("Item.Description", "A widget for testing"),
                ("Quantity", "10"), ("UnitCode", "C62"), ("Price.NetPrice", "100,00 EUR"),
                ("Price.BaseQuantity", "1"), ("Price.BaseQuantityUnitCode", "C62"), ("Price.GrossPrice", "120,00 EUR"),
                ("Price.PriceDiscount", "20,00 EUR"), ("VatCategoryCode", "S"), ("VatRate", "19 %"), ("NetAmount", "905,00 EUR")),
            second => AssertValues(second, ("Id", "2"), ("Item.Name", "Consulting"), ("Quantity", "2,5"),
                ("UnitCode", "HUR"), ("Price.NetPrice", "80,00 EUR"), ("VatCategoryCode", "S"), ("VatRate", "7 %"),
                ("NetAmount", "200,00 EUR")),
            third => AssertValues(third, ("Id", "3"), ("Item.Name", "Training course"), ("Quantity", "1"),
                ("UnitCode", "C62"), ("Price.NetPrice", "50,00 EUR"), ("VatCategoryCode", "E"), ("VatRate", "0 %"),
                ("NetAmount", "50,00 EUR")));
        AssertValues(Row(display, "Lines[0].Allowances[0]"), ("Amount", "100,00 EUR"), ("BaseAmount", "1.000,00 EUR"),
            ("Percentage", "10 %"), ("Reason", "Discount"), ("ReasonCode", "95"));
        AssertValues(Row(display, "Lines[0].Charges[0]"), ("Amount", "5,00 EUR"), ("BaseAmount", "1.000,00 EUR"),
            ("Percentage", "0,5 %"), ("Reason", "Packing"), ("ReasonCode", "PC"));
        AssertValues(Row(display, "Allowances[0]"), ("Amount", "10,00 EUR"), ("BaseAmount", "1.000,00 EUR"),
            ("Percentage", "1 %"), ("Reason", "Loyalty discount"), ("ReasonCode", "95"), ("VatCategoryCode", "S"), ("VatRate", "19 %"));
        AssertValues(Row(display, "Charges[0]"), ("Amount", "15,00 EUR"), ("Reason", "Freight"), ("ReasonCode", "FC"),
            ("VatCategoryCode", "S"), ("VatRate", "19 %"));
    }

    [Fact]
    public void German_invoice_shows_all_VAT_rows_and_each_payment_account_in_input_order()
    {
        var display = InvoiceDisplayMapper.Map(TestInvoices.Full());

        Assert.Collection(display.Children.Where(row => row.Property == "VatBreakdown"),
            first => AssertValues(first, ("CategoryCode", "S"), ("Rate", "19 %"), ("TaxableAmount", "910,00 EUR"), ("TaxAmount", "172,90 EUR")),
            second => AssertValues(second, ("CategoryCode", "S"), ("Rate", "7 %"), ("TaxableAmount", "200,00 EUR"), ("TaxAmount", "14,00 EUR")),
            exempt => AssertValues(exempt, ("CategoryCode", "E"), ("Rate", "0 %"), ("TaxableAmount", "50,00 EUR"),
                ("TaxAmount", "0,00 EUR"), ("ExemptionReason", "Exempt educational service"), ("ExemptionReasonCode", "VATEX-EU-132-1I")));
        var instructions = Row(display, "PaymentInstructions");
        AssertValues(instructions, ("TypeCode", "58"), ("RemittanceInformation", "RE-2026-0042"));
        Assert.Collection(instructions.Children.Where(row => row.Property == "CreditTransfers"),
            bank => AssertValues(bank, ("Iban", "DE02120300000000202051"), ("AccountName", "Muster Software GmbH"),
                ("ServiceProviderIdentifier", "BYLADEM1001")),
            proprietary => AssertValues(proprietary, ("ProprietaryId", "123456789")));
        Assert.Equal("Factoring Bank AG", Field(display, "Payee.Name").Value);
        Assert.Equal("Payable within 30 days without deduction.", Field(display, "PaymentTerms").Value);
        Assert.Equal("02.01.2027", Field(display, "PaymentDueDate").Value);
    }

    [Fact]
    public void German_invoice_identifies_the_buyer_address_and_displays_supplied_identifiers_and_references()
    {
        var display = InvoiceDisplayMapper.Map(TestInvoices.Full());

        AssertValues(Row(display, "Buyer.Address"), ("Line1", "Beispielweg 2"), ("City", "München"),
            ("PostCode", "80331"), ("CountryCode", "DE"));
        AssertValues(Row(display, "Seller"), ("Identifiers[0]", "SELLER-1"), ("Identifiers[1]", "4000001000005 [0088]"),
            ("LegalRegistrationIdentifier", "HRB 12345 [0002]"), ("VatIdentifier", "DE123456789"),
            ("TaxRegistrationIdentifier", "30/123/45678"), ("ElectronicAddress", "rechnung@muster.example [EM]"));
        AssertValues(Row(display, "Buyer"), ("Identifiers[0]", "4000001000029 [0088]"),
            ("LegalRegistrationIdentifier", "HRB 67890 [0002]"), ("VatIdentifier", "DE987654321"));
        Assert.Equal("PO-2026-99", Field(display, "PurchaseOrderReference").Value);
        Assert.Equal("04011000-12345-34", Field(display, "BuyerReference").Value);
        Assert.Equal("30.11.2026", Field(display, "Delivery.ActualDeliveryDate").Value);
        AssertValues(Row(display, "InvoicingPeriod"), ("Start", "01.11.2026"), ("End", "30.11.2026"));
        Assert.Equal("Thank you for your order.", Field(display, "Notes[0].Text").Value);
        Assert.Equal("Delivery terms: free on board.", Field(display, "Notes[1].Text").Value);
    }

    [Fact]
    public void English_credit_note_keeps_every_signed_row_and_the_full_unit_price()
    {
        var invoice = TestInvoices.CreditNote() with { CurrencyCode = "GBP" };
        var display = InvoiceDisplayMapper.Map(invoice, InvoicePdfLanguage.English);

        Assert.Equal("Credit note", display.Label);
        AssertValues(Row(display, "PrecedingInvoices[0]"), ("Number", "RE-2026-0001"), ("IssueDate", "1 December 2026"));
        Assert.Collection(display.Children.Where(row => row.Property == "Lines"),
            first => AssertValues(first, ("Id", "1"), ("Item.Name", "Item 1"), ("Quantity", "-1"), ("UnitCode", "C62"),
                ("Price.NetPrice", "0.125 GBP"), ("NetAmount", "-0.13 GBP")),
            second => AssertValues(second, ("Id", "2"), ("Item.Name", "Item 2"), ("Quantity", "-2"), ("UnitCode", "C62"),
                ("Price.NetPrice", "100 GBP"), ("NetAmount", "-200.00 GBP")),
            third => AssertValues(third, ("Id", "3"), ("Item.Name", "Item 3"), ("Quantity", "-1"), ("UnitCode", "C62"),
                ("Price.NetPrice", "10 GBP"), ("NetAmount", "-10.00 GBP")));
        Assert.Collection(display.Children.Where(row => row.Property == "VatBreakdown"),
            standard => AssertValues(standard, ("CategoryCode", "S"), ("Rate", "19 %"), ("TaxableAmount", "-200.13 GBP"),
                ("TaxAmount", "-38.02 GBP")),
            zero => AssertValues(zero, ("CategoryCode", "Z"), ("Rate", "0 %"), ("TaxableAmount", "-10.00 GBP"), ("TaxAmount", "0.00 GBP")));
        AssertValues(Row(display, "Totals"), ("LineNetTotal", "-210.13 GBP"), ("TaxInclusiveTotal", "-248.15 GBP"),
            ("AmountDue", "-248.15 GBP"));
    }

    [Fact]
    public void Positive_credit_note_keeps_the_stored_values_and_distinguishes_zero_from_absence()
    {
        var source = TestInvoices.Simple();
        var invoice = source with
        {
            TypeCode = "381",
            Lines = [source.Lines[0] with { Quantity = 10.00m, NetAmount = 999.01m }],
            VatBreakdown = [source.VatBreakdown[0] with { TaxAmount = 188.76m }],
            Totals = source.Totals with { PrepaidAmount = 0m, RoundingAmount = null, AmountDue = 0m },
        };
        var display = InvoiceDisplayMapper.Map(invoice, InvoicePdfLanguage.English);
        var totals = Row(display, "Totals");

        AssertValues(Row(display, "Lines[0]"), ("Quantity", "10.00"), ("Price.NetPrice", "100.00 EUR"), ("NetAmount", "999.01 EUR"));
        AssertValues(Row(display, "VatBreakdown[0]"), ("TaxAmount", "188.76 EUR"));
        AssertValues(totals, ("TaxInclusiveTotal", "1,190.00 EUR"), ("PrepaidAmount", "0.00 EUR"), ("AmountDue", "0.00 EUR"));
        Assert.DoesNotContain(totals.Fields, field => field.Source == "Totals.RoundingAmount");
    }

    [Fact]
    public void Optional_payment_date_and_terms_can_both_be_absent()
    {
        var invoice = TestInvoices.Simple() with { PaymentDueDate = null, PaymentTerms = null };
        var display = InvoiceDisplayMapper.Map(invoice);
        Assert.DoesNotContain(display.Fields, field => field.Property is "PaymentDueDate" or "PaymentTerms");
        Assert.Equal("1.190,00 EUR", Field(display, "Totals.AmountDue").Value);
    }

    [Fact]
    public void Language_formatting_is_independent_of_host_culture_and_preserves_decimal_scale()
    {
        var source = TestInvoices.Simple();
        var invoice = source with
        {
            Lines = [source.Lines[0] with { Price = new PriceDetails { NetPrice = 0.0000000000000000000000000100m } }],
        };
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var german = InvoiceDisplayMapper.Map(invoice);
            var english = InvoiceDisplayMapper.Map(invoice, InvoicePdfLanguage.English);

            Assert.Equal("0,0000000000000000000000000100 EUR", Field(german, "Lines[0].Price.NetPrice").Value);
            Assert.Equal("0.0000000000000000000000000100 EUR", Field(english, "Lines[0].Price.NetPrice").Value);
            Assert.Equal("3 December 2026", Field(english, "IssueDate").Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void AssertField(DisplayRow row, string source, string label, string value)
    {
        var field = Field(row, source);
        Assert.Equal(label, field.Label);
        Assert.Equal(value, field.Value);
    }

    private static void AssertValues(DisplayRow row, params (string Member, string Value)[] expected)
    {
        foreach (var (member, value) in expected)
        {
            var field = Assert.Single(row.Fields, candidate => candidate.Property == member);
            Assert.Equal($"{row.Source}.{member}", field.Source);
            Assert.Equal(value, field.Value);
        }
    }

    private static DisplayRow Row(DisplayRow parent, string source) =>
        Assert.Single(Rows(parent), candidate => candidate.Source == source);

    private static DisplayField Field(DisplayRow parent, string source) =>
        Assert.Single(Rows(parent).SelectMany(row => row.Fields), field => field.Source == source);

    private static IEnumerable<DisplayRow> Rows(DisplayRow parent) =>
        parent.Children.SelectMany(Rows).Prepend(parent);
}
