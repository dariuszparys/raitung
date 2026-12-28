using Raitung.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

public sealed class UblRejectedValueTests
{
    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Ubl_gets_an_invoice_without_the_extended_terms(string type)
    {
        var invoice = RejectedValueSamples.Extended() with { TypeCode = type };
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice));

        var result = UblWriter.WithoutRejectedValues(invoice);

        Assert.Equal(RejectedValueSamples.Plain() with { TypeCode = type, SpecificationIdentifier = invoice.SpecificationIdentifier }, result);
        Assert.False(UblWriter.Preview(result).HasWriteBlocker);
        Assert.Equal(result.Totals, UblReader.Read(UblWriter.ToBytes(result)).Totals);
    }

    [Theory]
    [InlineData("380", true)]
    [InlineData("81", true)]
    [InlineData("381", false)]
    public void Sub_lines_stay_where_the_xrechnung_extension_carries_them(string type, bool kept)
    {
        var sample = TestInvoices.Simple() with { TypeCode = type, SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier };
        var part = new SubInvoiceLine
        {
            Id = "1.1.1",
            NetAmount = 0m,
            VatCategoryCode = "S",
            Item = new Item { Name = "Part" },
            Price = new PriceDetails { NetPrice = 1m },
        };
        var parent = part with { Id = "1.1", Price = null, SubLines = [part] };
        var extended = part with
        {
            Item = part.Item with { Instances = [new ItemInstance { SerialNumber = "SN-1001" }] },
            Price = part.Price with { EffectiveNetPrice = new EffectiveNetPrice { Amount = 1m } },
        };
        Invoice With(params SubInvoiceLine[] lines) => sample with { Lines = [sample.Lines[0] with { SubLines = [.. lines] }] };

        var result = UblWriter.WithoutRejectedValues(With(parent with { SubLines = [extended] }));

        Assert.Equal(kept ? With(parent) : sample, result);
        Assert.NotEmpty(UblWriter.ToBytes(result));
    }

    [Fact]
    public void Ubl_keeps_a_discount_without_a_gross_price()
    {
        var sample = TestInvoices.Simple();
        var invoice = sample with { Lines = [sample.Lines[0] with { Price = sample.Lines[0].Price with { PriceDiscount = 5m } }] };
        Assert.Equal(invoice, UblWriter.WithoutRejectedValues(invoice));
        Assert.NotEmpty(UblWriter.ToBytes(invoice));
    }

    [Fact]
    public void A_third_party_payment_stays_and_is_refused()
    {
        var invoice = TestInvoices.Simple() with { ThirdPartyPayments = [new ThirdPartyPayment { Amount = 5m }] };
        Assert.Equal(invoice, UblWriter.WithoutRejectedValues(invoice));
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice));
    }
}
