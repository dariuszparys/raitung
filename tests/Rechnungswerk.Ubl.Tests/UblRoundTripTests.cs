using System.Text;
using Rechnungswerk.Cii;
using Rechnungswerk.Tests;

namespace Rechnungswerk.Ubl.Tests;

public sealed class UblRoundTripTests
{
    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Model_to_ubl_to_model_gives_the_normalized_model(string name)
    {
        var invoice = UblSamples.All[name]();

        var read = UblReader.Read(UblWriter.ToBytes(invoice));

        Assert.Equal(UblSamples.Normalize(invoice), read);
    }

    [Theory]
    [InlineData("simple")]
    [InlineData("multi-rate")]
    [InlineData("credit-note")]
    [InlineData("reverse-charge")]
    [InlineData("xrechnung-simple")]
    [InlineData("xrechnung-credit-note")]
    [InlineData("xrechnung-full")]
    public void Samples_without_cii_only_data_round_trip_unchanged(string name)
    {
        var invoice = UblSamples.All[name]();

        Assert.Equal(invoice, UblSamples.Normalize(invoice));
        Assert.Equal(invoice, UblReader.Read(UblWriter.ToBytes(invoice)));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Model_to_cii_to_model_to_ubl_to_model_gives_the_normalized_model(string name)
    {
        var invoice = UblSamples.All[name]();

        var fromCii = CiiReader.Read(CiiWriter.ToBytes(invoice));
        var read = UblReader.Read(UblWriter.ToBytes(fromCii));

        Assert.Equal(invoice, fromCii);
        Assert.Equal(UblSamples.Normalize(invoice), read);
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Ubl_to_model_to_cii_to_model_keeps_the_model(string name)
    {
        var fromUbl = UblReader.Read(UblWriter.ToBytes(UblSamples.All[name]()));

        Assert.Equal(fromUbl, CiiReader.Read(CiiWriter.ToBytes(fromUbl)));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Writing_the_same_model_twice_gives_identical_bytes(string name)
    {
        Assert.Equal(UblWriter.ToBytes(UblSamples.All[name]()), UblWriter.ToBytes(UblSamples.All[name]()));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_is_written_back_byte_for_byte(string name)
    {
        var xml = UblWriter.ToBytes(UblSamples.All[name]());

        Assert.Equal(Encoding.UTF8.GetString(xml), Encoding.UTF8.GetString(UblWriter.ToBytes(UblReader.Read(xml))));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_has_no_empty_elements(string name)
    {
        var text = Encoding.UTF8.GetString(UblWriter.ToBytes(UblSamples.All[name]()));

        Assert.DoesNotMatch("<[^>/]+/>", text);
        Assert.DoesNotMatch("<([A-Za-z:]+)[^>]*></\\1>", text);
    }

    [Fact]
    public void Output_is_utf8_without_bom_with_unix_line_ends()
    {
        var xml = UblWriter.ToBytes(TestInvoices.Simple());

        Assert.NotEqual(0xEF, xml[0]);
        var text = Encoding.UTF8.GetString(xml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.Contains("Musterstraße", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("credit-note", true)]
    [InlineData("full-credit-note", true)]
    [InlineData("xrechnung-credit-note", true)]
    [InlineData("simple", false)]
    [InlineData("full", false)]
    public void Credit_notes_are_written_as_ubl_credit_notes(string name, bool creditNote)
    {
        var text = Encoding.UTF8.GetString(UblWriter.ToBytes(UblSamples.All[name]()));

        Assert.Equal(creditNote, text.Contains("<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\"", StringComparison.Ordinal));
        Assert.Equal(creditNote, text.Contains("<cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode>", StringComparison.Ordinal));
    }
}
