using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Tests;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly string[] s_allComponentParts =
    [
        "/ID[1]", "/GlobalID[1]", "/GlobalID[1]/@schemeID", "/GlobalID[2]", "/SellerAssignedID[1]", "/BuyerAssignedID[1]",
        "/ManufacturerAssignedID[1]", "/IndustryAssignedID[1]", "/Name[1]", "/Description[1]", "/RelationshipTypeCode[1]", "/UnitQuantity[1]", "/UnitQuantity[1]/@unitCode",
    ];

    [Fact]
    public void Every_value_of_a_component_is_omitted_on_the_item_of_its_line()
    {
        var xml = TwoLines();
        var expected = ReadBoth(Bytes(xml));
        Assert.Empty(expected.Findings);
        Product(xml, 1).Add(Component(), Component());

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(expected.Invoice, report.Invoice);
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Omitted, new InvoiceField("Lines[1].Item", "BG-31")), (f.Effect, f.Field)));
        string[] paths = [.. Enumerable.Range(1, 2).SelectMany(i => s_allComponentParts.Select(p => FormattableString.Invariant($"/IncludedReferencedProduct[{i}]{p}")))];
        Assert.Equal(paths, report.Findings.Select(f => f.SourcePath.Split("/IncludedSupplyChainTradeLineItem[2]/SpecifiedTradeProduct[1]")[1]));
        Assert.Equal(report.Findings.Count, report.Findings.Select(f => f.LineNumber * 1000 + f.LinePosition).Distinct().Count());
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Serial_numbers_are_located_for_each_line_even_if_they_repeat()
    {
        var xml = TwoLines();
        Product(xml, 0).Add(Instance("hidden-1"), Instance("hidden-1"));
        var full = Instance("hidden-1", "hidden-batch");
        full.AddFirst(new XElement(s_ram + "GlobalSerialID", new XAttribute("schemeID", "0160"), "hidden-global"));
        full.Add(new XElement(s_ram + "SerialID", "hidden-serial"));
        Product(xml, 1).Add(full, new XElement(s_ram + "IndividualTradeProductInstance", new XElement(s_ram + "SupplierAssignedSerialID", " ")));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
            [
                (ImportEffect.Omitted, "Lines[0].Item", "IndividualTradeProductInstance[1]/SupplierAssignedSerialID[1]"),
                (ImportEffect.Omitted, "Lines[0].Item", "IndividualTradeProductInstance[2]/SupplierAssignedSerialID[1]"),
                (ImportEffect.Omitted, "Lines[1].Item", "IndividualTradeProductInstance[1]/GlobalSerialID[1]"),
                (ImportEffect.Omitted, "Lines[1].Item", "GlobalSerialID[1]/@schemeID"),
                (ImportEffect.Omitted, "Lines[1].Item", "IndividualTradeProductInstance[1]/BatchID[1]"),
                (ImportEffect.Omitted, "Lines[1].Item", "IndividualTradeProductInstance[1]/SupplierAssignedSerialID[1]"),
                (ImportEffect.Omitted, "Lines[1].Item", "IndividualTradeProductInstance[1]/SerialID[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Components_without_ids_and_unknown_children_stay_visible()
    {
        var xml = TwoLines();
        Product(xml, 0).Add(
            new XElement(s_ram + "IncludedReferencedProduct", new XElement(s_ram + "Name", "hidden"), new XElement(s_ram + "Unknown", "hidden")),
            new XElement(s_ram + "IndividualTradeProductInstance", new XElement(s_ram + "ExpiryDateTime", new XElement((XNamespace)CiiNamespaces.Udt + "DateTimeString", "hidden"))));

        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal(
            [
                (ImportEffect.Omitted, "IncludedReferencedProduct[1]/Name[1]"),
                (ImportEffect.Unassessed, "IncludedReferencedProduct[1]/Unknown[1]"),
                (ImportEffect.Unassessed, "IndividualTradeProductInstance[1]/ExpiryDateTime[1]"),
            ],
            report.Findings.Select(f => (f.Effect, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));
        Assert.All(report.Findings, f => Assert.Equal("Lines[0].Item", f.Field?.Path));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_line_status_is_omitted_and_the_line_subtype_is_kept()
    {
        var xml = TwoLines();
        var document = xml.Descendants(s_ram + "AssociatedDocumentLineDocument").First();
        document.Element(s_ram + "LineID")!.AddAfterSelf(new XElement(s_ram + "LineStatusCode", "39"), new XElement(s_ram + "LineStatusReasonCode", "DETAIL"));
        xml.Descendants(s_ram + "AssociatedDocumentLineDocument").Last().Add(new XElement(s_ram + "LineStatusCode"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("DETAIL", report.Invoice.Lines[0].SubtypeCode);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((ImportEffect.Omitted, "Lines[0]"), (finding.Effect, finding.Field?.Path));
        Assert.EndsWith("/AssociatedDocumentLineDocument[1]/LineStatusCode[1]", finding.SourcePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lost_component_is_a_change_in_the_conversion_even_if_the_export_is_blocked(bool blocked)
    {
        var xml = TwoLines();
        Product(xml, 0).Add(Component());
        if (blocked)
        {
            // The UBL writer has no place for a line hierarchy.
            xml.Descendants(s_ram + "AssociatedDocumentLineDocument").Last().Element(s_ram + "LineID")!.AddAfterSelf(new XElement(s_ram + "ParentLineID", "1"));
        }

        var report = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        Assert.Equal(blocked, report.Status == ConversionStatus.Blocked);
        Assert.True(report.HasChanges);
        Assert.Equal(s_allComponentParts.Length, report.Import!.Findings.Count);
        Assert.Empty(report.Differences);
    }

    [Fact]
    public void Empty_details_are_not_lost_and_a_misplaced_unit_stays_unassessed()
    {
        var xml = TwoLines();
        xml.Descendants(s_ram + "LineID").First().AddAfterSelf(new XElement(s_ram + "LineStatusCode", new XAttribute("listID", "1229")));
        Product(xml, 0).Add(new XElement(s_ram + "IncludedReferencedProduct",
            new XElement(s_ram + "RelationshipTypeCode", new XAttribute("listID", "x"))));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);

        Product(xml, 0).Element(s_ram + "IncludedReferencedProduct")!.Add(
            new XElement(s_ram + "Name", new XAttribute("unitCode", "H87"), new XAttribute("schemeID", "0088"), "hidden"),
            new XElement(s_ram + "UnitQuantity", new XAttribute("unitCode", "H87")));
        Assert.Equal([(ImportEffect.Omitted, "Name[1]"), (ImportEffect.Unassessed, "Name[1]/@unitCode"),
                (ImportEffect.Unassessed, "Name[1]/@schemeID"), (ImportEffect.Omitted, "UnitQuantity[1]/@unitCode")],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.SourcePath.Split("/IncludedReferencedProduct[1]/")[1])));
    }

    private static XElement Component() => new(s_ram + "IncludedReferencedProduct",
        new XElement(s_ram + "ID", "hidden-id"),
        new XElement(s_ram + "GlobalID", new XAttribute("schemeID", "0160"), "hidden-global"),
        new XElement(s_ram + "GlobalID", "hidden-global-2"),
        new XElement(s_ram + "SellerAssignedID", "hidden-seller"),
        new XElement(s_ram + "BuyerAssignedID", "hidden-buyer"),
        new XElement(s_ram + "ManufacturerAssignedID", "hidden-manufacturer"),
        new XElement(s_ram + "IndustryAssignedID", "hidden-industry"),
        new XElement(s_ram + "Name", "hidden-name"),
        new XElement(s_ram + "Description", "hidden-text"),
        new XElement(s_ram + "RelationshipTypeCode", "1"),
        new XElement(s_ram + "UnitQuantity", new XAttribute("unitCode", "H87"), "2"));

    private static XElement Instance(string serial, string? batch = null) => new(s_ram + "IndividualTradeProductInstance",
        batch is null ? null : new XElement(s_ram + "BatchID", batch), new XElement(s_ram + "SupplierAssignedSerialID", serial));

    private static XElement Product(XElement xml, int line) => xml.Descendants(s_ram + "SpecifiedTradeProduct").ElementAt(line);

    private static XElement TwoLines()
    {
        var model = TestInvoices.Extended();
        var line = model.Lines[0];
        return Parse(CiiWriter.ToBytes(model with { Lines = [line with { Id = "1" }, line with { Id = "2" }] }));
    }
}
