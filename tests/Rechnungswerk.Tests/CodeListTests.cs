using Rechnungswerk.CodeLists;

namespace Rechnungswerk.Tests;

public sealed class CodeListTests
{
    [Fact]
    public void All_bundled_lists_load()
    {
        foreach (var list in CodeLists.CodeLists.All)
        {
            Assert.NotEmpty(list.Codes);
            Assert.Contains("Factur-X 1.09.2", list.Source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_vat_categories_are_the_nine_of_en16931()
    {
        Assert.Equal(["AE", "E", "G", "K", "L", "M", "O", "S", "Z"], CodeLists.CodeLists.VatCategories.Codes.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(InvoiceTypeCodes.CommercialInvoice)]
    [InlineData(InvoiceTypeCodes.CreditNote)]
    [InlineData(InvoiceTypeCodes.CorrectedInvoice)]
    [InlineData(InvoiceTypeCodes.PartialInvoice)]
    public void Document_type_constants_are_in_the_list(string code)
    {
        Assert.True(CodeLists.CodeLists.DocumentTypes.Contains(code));
    }

    [Fact]
    public void Constants_are_in_their_lists()
    {
        Assert.All(
            [PaymentMeansCodes.SepaCreditTransfer, PaymentMeansCodes.SepaDirectDebit, PaymentMeansCodes.CreditTransfer, PaymentMeansCodes.BankCard],
            code => Assert.True(CodeLists.CodeLists.PaymentMeans.Contains(code), code));
        Assert.All(
            [UnitCodes.One, UnitCodes.Hour, UnitCodes.Piece, UnitCodes.Day, UnitCodes.Kilogram, UnitCodes.LumpSum],
            code => Assert.True(CodeLists.CodeLists.Units.Contains(code), code));
        Assert.All(
            [VatPointDateCodes.InvoiceDate, VatPointDateCodes.DeliveryDate, VatPointDateCodes.PaidToDate],
            code => Assert.True(CodeLists.CodeLists.VatPointDateCodes.Contains(code), code));
    }

    [Fact]
    public void Codes_used_by_the_test_invoices_are_in_their_lists()
    {
        Assert.True(CodeLists.CodeLists.VatExemptionReasons.Contains("VATEX-EU-AE"));
        Assert.True(CodeLists.CodeLists.VatExemptionReasons.Contains("VATEX-EU-132-1I"));
        Assert.True(CodeLists.CodeLists.ElectronicAddressSchemes.Contains("EM"));
        Assert.True(CodeLists.CodeLists.IdentifierSchemes.Contains("0088"));
        Assert.True(CodeLists.CodeLists.AllowanceReasons.Contains("95"));
        Assert.True(CodeLists.CodeLists.ChargeReasons.Contains("FC"));
        Assert.True(CodeLists.CodeLists.MimeCodes.Contains("application/pdf"));
        Assert.False(CodeLists.CodeLists.Currencies.Contains("eur"));
        Assert.False(CodeLists.CodeLists.Currencies.Contains(null));
    }

    [Theory]
    [InlineData("urn:cen.eu:en16931:2017", "EN 16931")]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "BASIC")]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:zugferd.de:2p0:basic", "BASIC")]
    [InlineData("urn:factur-x.eu:1p0:minimum", "MINIMUM")]
    [InlineData("urn:factur-x.eu:1p0:basicwl", "BASIC WL")]
    [InlineData("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "EXTENDED")]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", "XRECHNUNG")]
    [InlineData(" urn:cen.eu:en16931:2017 ", "EN 16931")]
    public void Profiles_are_found_by_specification_identifier(string identifier, string name)
    {
        Assert.Equal(name, InvoiceProfiles.Find(identifier)?.Name);
    }

    [Fact]
    public void Unknown_identifiers_find_no_profile()
    {
        Assert.Null(InvoiceProfiles.Find("urn:example"));
        Assert.Null(InvoiceProfiles.Find(null));
    }

    [Fact]
    public void Every_profile_bundles_a_schema()
    {
        Assert.All(InvoiceProfiles.All, p => Assert.NotNull(p.CiiSchemaResource));
        Assert.EndsWith("CrossIndustryInvoice_100pD16B.xsd", InvoiceProfiles.XRechnung.CiiSchemaResource, StringComparison.Ordinal);
    }
}
