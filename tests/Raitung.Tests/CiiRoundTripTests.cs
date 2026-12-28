using System.Text;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class CiiRoundTripTests
{
    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Model_to_xml_to_model_gives_an_equal_model(string name)
    {
        var invoice = TestInvoices.Generated[name]();

        var read = CiiReader.Read(CiiWriter.ToBytes(invoice));

        Assert.Equal(invoice, read);
    }

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Generated_xml_is_valid_against_the_xsd(string name)
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Generated[name]());

        // The default writer uses 1.09.2, and the checks use 1.10 by default. Both must accept the output.
        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            var report = CiiSchemaValidator.Validate(xml, release);

            Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Issues));
            Assert.Empty(report.Issues);
        }
    }

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Writing_the_same_model_twice_gives_identical_bytes(string name)
    {
        var first = CiiWriter.ToBytes(TestInvoices.Generated[name]());
        var second = CiiWriter.ToBytes(TestInvoices.Generated[name]());

        Assert.Equal(first, second);
    }

    [Fact]
    public void Output_is_utf8_without_bom_with_unix_line_ends()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());

        Assert.NotEqual(0xEF, xml[0]);
        var text = Encoding.UTF8.GetString(xml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<rsm:CrossIndustryInvoice", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.Contains("Musterstraße", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Written_xml_matches_a_checked_in_snapshot()
    {
        var expected = File.ReadAllBytes(TestInvoices.FixturePath("simple-expected.xml"));

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Simple())));
    }

    [Fact]
    public void Credit_note_xml_has_no_negative_zero()
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.CreditNote()));

        Assert.DoesNotContain(">-0.00<", text, StringComparison.Ordinal);
        Assert.DoesNotContain(">-0<", text, StringComparison.Ordinal);
        Assert.Contains("<ram:LineTotalAmount>-0.13</ram:LineTotalAmount>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_negative_zero_in_the_model_is_written_as_zero()
    {
        var invoice = TestInvoices.Simple();
        var negativeZero = decimal.Negate(0.00m);
        invoice = invoice with { Totals = invoice.Totals with { PrepaidAmount = negativeZero } };

        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(invoice));

        Assert.Contains("<ram:TotalPrepaidAmount>0.00</ram:TotalPrepaidAmount>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Vat_point_date_is_written_on_the_first_vat_breakdown_only()
    {
        // CII-SR-461 (fatal): at most one TaxPointDate among the header ApplicableTradeTax elements.
        var invoice = TestInvoices.MultiRate() with { VatPointDate = new DateOnly(2026, 11, 30) };

        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(invoice));

        Assert.Equal(1, CountOf(text, "<udt:DateString format=\"102\">20261130</udt:DateString>"));
        Assert.Equal(invoice, CiiReader.Read(Encoding.UTF8.GetBytes(text)));
        Assert.True(CiiSchemaValidator.Validate(Encoding.UTF8.GetBytes(text)).IsValid);
    }

    [Fact]
    public void Each_credit_transfer_is_a_payment_means_of_its_own()
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Full()));

        Assert.Equal(2, CountOf(text, "<ram:SpecifiedTradeSettlementPaymentMeans>"));
    }

    [Fact]
    public void A_price_discount_without_gross_price_cannot_be_written()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Lines = [invoice.Lines[0] with { Price = invoice.Lines[0].Price with { PriceDiscount = 1m } }] };

        Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(invoice));
    }

    [Fact]
    public void A_project_without_name_gets_the_default_name()
    {
        var invoice = TestInvoices.Simple() with { Project = new ProjectReference { Id = "P-1" } };

        var read = CiiReader.Read(CiiWriter.ToBytes(invoice));

        Assert.Equal(ProjectReference.DefaultName, read.Project!.Name);
        Assert.Equal(invoice, read);
    }

    [Fact]
    public void Other_profiles_are_written_with_their_identifier()
    {
        var invoice = TestInvoices.Simple() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };

        var read = CiiReader.Read(CiiWriter.ToBytes(invoice));

        Assert.Equal(InvoiceProfiles.Extended, InvoiceProfiles.Find(read.SpecificationIdentifier));
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
