using System.Xml.Linq;
using Raitung.Tests;
using Raitung.Ubl;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    [Theory]
    [InlineData("380", "NA")]
    [InlineData("380", " NA ")]
    [InlineData("381", "NA")]
    public void The_placeholder_order_number_beside_a_sales_order_is_no_loss(string type, string placeholder)
    {
        var xml = WithSalesOrder(type);
        Assert.Equal("NA", OrderNumber(xml).Value);
        OrderNumber(xml).Value = placeholder;
        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.PurchaseOrderReference);
        Assert.Equal("SO-1", report.Invoice.SalesOrderReference);
        Assert.Empty(report.Findings);
        Assert.False(InvoiceReader.Open(Bytes(xml)).AssessConversion().HasChanges);
    }

    [Fact]
    public void Only_the_placeholder_beside_a_sales_order_means_no_purchase_order()
    {
        var other = WithSalesOrder("380");
        OrderNumber(other).Value = "n/a";
        var kept = ReadBoth(Bytes(other));
        Assert.Equal("n/a", kept.Invoice.PurchaseOrderReference);
        Assert.Empty(kept.Findings);

        var alone = WithSalesOrder("380");
        alone.Descendants(s_cbc + "SalesOrderID").Single().Remove();
        kept = ReadBoth(Bytes(alone));
        Assert.Equal("NA", kept.Invoice.PurchaseOrderReference);
        Assert.Empty(kept.Findings);

        // As on any kept order number, an attribute that the reader ignores needs a review.
        var scheme = WithSalesOrder("380");
        OrderNumber(scheme).SetAttributeValue("schemeID", "test");
        var attribute = Assert.Single(ReadBoth(Bytes(scheme)).Findings);
        Assert.Equal(ImportEffect.Unassessed, attribute.Effect);
        Assert.EndsWith("/OrderReference[1]/ID[1]/@schemeID", attribute.SourcePath, StringComparison.Ordinal);

        // An order number that the placeholder displaces is still a loss.
        var repeated = WithSalesOrder("380");
        OrderNumber(repeated).AddBeforeSelf(new XElement(s_cbc + "ID", "PO-1"));
        var finding = Assert.Single(ReadBoth(Bytes(repeated)).Findings);
        Assert.Equal((ImportEffect.Collapsed, "BT-13"), (finding.Effect, finding.Field?.Term));
        Assert.EndsWith("/OrderReference[1]/ID[1]", finding.SourcePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("380", "0.00")]
    [InlineData("380", "0")]
    [InlineData("381", "0.00")]
    public void A_zero_discount_beside_a_gross_price_is_no_loss(string type, string zero)
    {
        var xml = WithGrossPrice(type);
        Discount(xml).Value = zero;
        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.Lines[0].Price.PriceDiscount);
        Assert.NotNull(report.Invoice.Lines[0].Price.GrossPrice);
        Assert.Empty(report.Findings);
        Assert.False(InvoiceReader.Open(Bytes(xml)).AssessConversion().HasChanges);
    }

    [Fact]
    public void A_zero_discount_with_another_currency_or_without_a_gross_price_is_checked()
    {
        var foreign = WithGrossPrice("380");
        Discount(foreign).SetAttributeValue("currencyID", "USD");
        var finding = Assert.Single(ReadBoth(Bytes(foreign)).Findings);
        Assert.Equal((ImportEffect.Changed, "BT-147"), (finding.Effect, finding.Field?.Term));
        Assert.EndsWith("/Amount[1]/@currencyID", finding.SourcePath, StringComparison.Ordinal);

        var alone = WithGrossPrice("380");
        Discount(alone).Parent!.Element(s_cbc + "BaseAmount")!.Remove();
        var report = ReadBoth(Bytes(alone));
        Assert.Equal(0m, report.Invoice.Lines[0].Price.PriceDiscount);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void A_discount_that_a_zero_displaces_is_collapsed()
    {
        var xml = WithGrossPrice("380");
        var zero = Discount(xml);
        var discount = new XElement(zero) { Value = "5.00" };
        zero.AddBeforeSelf(discount);
        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.Lines[0].Price.PriceDiscount);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((ImportEffect.Collapsed, "BT-147"), (finding.Effect, finding.Field?.Term));
        Assert.EndsWith("/AllowanceCharge[1]/Amount[1]", finding.SourcePath, StringComparison.Ordinal);
    }

    [Fact]
    public void A_zero_discount_on_a_sub_line_is_no_loss()
    {
        var xml = SubLineInvoice();
        var price = Leaf(xml).Element(s_cac + "Price")!;
        XElement Amount(string name, string value) => new(s_cbc + name, new XAttribute("currencyID", "EUR"), value);
        price.Add(new XElement(s_cac + "AllowanceCharge", new XElement(s_cbc + "ChargeIndicator", "false"),
            Amount("Amount", "0.00"), Amount("BaseAmount", price.Element(s_cbc + "PriceAmount")!.Value)));
        var report = ReadBoth(Bytes(xml));
        Assert.NotNull(report.Invoice.Lines[0].SubLines[0].SubLines[1].Price!.GrossPrice);
        Assert.Empty(report.Findings);
    }

    private static XElement WithSalesOrder(string type) =>
        Parse(UblWriter.ToBytes(TestInvoices.Simple() with { TypeCode = type, PurchaseOrderReference = null, SalesOrderReference = "SO-1" }));

    private static XElement OrderNumber(XElement xml) => xml.Element(s_cac + "OrderReference")!.Elements(s_cbc + "ID").Last();

    private static XElement WithGrossPrice(string type)
    {
        var invoice = TestInvoices.Simple();
        var line = invoice.Lines[0];
        return Parse(UblWriter.ToBytes(invoice with
        {
            TypeCode = type,
            Lines = [line with { Price = line.Price with { GrossPrice = line.Price.NetPrice, PriceDiscount = null } }],
        }));
    }

    private static XElement Discount(XElement xml) =>
        xml.Descendants(s_cac + "Price").First().Element(s_cac + "AllowanceCharge")!.Element(s_cbc + "Amount")!;
}
