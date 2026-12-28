using System.Xml.Linq;
using Raitung.Cii;

namespace Raitung.Tests;

/// <summary>
/// The writer never writes an empty element (PEPPOL-EN16931-R008, which counts an element without child elements and
/// with only white space as empty), except the delivery container the schema requires.
/// </summary>
public sealed class CiiEmptyElementTests
{
    private const string RequiredDelivery = "ApplicableHeaderTradeDelivery";

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Generated_samples_have_no_empty_element(string name)
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Generated[name]());

        Assert.Empty(EmptyElements(xml));
    }

    [Fact]
    public void Without_delivery_information_only_the_required_delivery_container_is_empty()
    {
        var invoice = TestInvoices.Simple() with { Delivery = null };

        var xml = CiiWriter.ToBytes(invoice);

        Assert.Equal([RequiredDelivery], EmptyElements(xml));
        Assert.True(CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).IsValid);
    }

    [Fact]
    public void Empty_text_and_groups_without_content_are_left_out()
    {
        var simple = TestInvoices.Simple();
        var invoice = simple with
        {
            BuyerReference = "",
            PaymentTerms = "  ",
            Notes = [new Note { Text = "Thank you.", SubjectCode = " " }],
            InvoicingPeriod = new Period(),
            Delivery = new Delivery { Name = "" },
            Buyer = simple.Buyer with { Contact = new Contact { Name = "", Email = " " }, TradingName = "" },
            Lines =
            [
                simple.Lines[0] with
                {
                    Note = "\n",
                    Item = simple.Lines[0].Item with
                    {
                        Description = "",
                        Classifications = [new ItemClassification { ListId = "TST" }],
                    },
                },
            ],
        };

        var xml = CiiWriter.ToBytes(invoice);

        Assert.Equal([RequiredDelivery], EmptyElements(xml));
        var document = XDocument.Load(new MemoryStream(xml));
        string[] absent = ["BuyerReference", "SubjectCode", "BillingSpecifiedPeriod", "ShipToTradeParty", "SpecifiedLegalOrganization", "DesignatedProductClassification"];
        Assert.All(absent, x => Assert.Empty(document.Descendants(Ram(x))));
        Assert.Empty(document.Descendants(Ram("BuyerTradeParty")).Descendants(Ram("DefinedTradeContact")));
        Assert.Single(document.Descendants(Ram("SellerTradeParty")).Descendants(Ram("DefinedTradeContact")));
        Assert.Single(document.Descendants(Ram("SpecifiedTradePaymentTerms")));
        Assert.True(CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).IsValid, string.Join(Environment.NewLine, CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).Issues));
    }

    private static XName Ram(string name) => XName.Get(name, CiiNamespaces.Ram);

    private static List<string> EmptyElements(byte[] xml) => XDocument.Load(new MemoryStream(xml))
        .Descendants()
        .Where(x => !x.HasElements && string.IsNullOrWhiteSpace(x.Value))
        .Select(x => x.Name.LocalName)
        .ToList();
}
