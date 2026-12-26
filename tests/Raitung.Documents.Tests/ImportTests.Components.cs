using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;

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
        var xml = Downgraded(TwoLines());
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
        var xml = Downgraded(TwoLines());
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
        var xml = Downgraded(TwoLines());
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
        if (!blocked)
        {
            // Outside EXTENDED the reader leaves the component out, so the export doesn't see it.
            Downgraded(xml);
        }

        var report = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        Assert.Equal(blocked, report.Status == ConversionStatus.Blocked);
        Assert.True(report.HasChanges);
        // EXTENDED keeps all but the two parts that Factur-X doesn't define. The UBL writer refuses the component.
        Assert.Equal(blocked ? 2 : s_allComponentParts.Length, report.Import!.Findings.Count);
        Assert.Empty(report.Differences);
    }

    [Fact]
    public void Empty_details_are_not_lost_and_a_misplaced_unit_stays_unassessed()
    {
        var xml = Downgraded(TwoLines());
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

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Extended_components_and_serial_numbers_survive_an_unrelated_edit(FacturXRelease release)
    {
        var xml = WithItemParts(release);
        var control = ReadBoth(CiiWriter.ToBytes(TwoLineModel(), release)).Invoice;
        foreach (var bytes in new[] { Bytes(xml), InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), Bytes(xml))).Xml.ToArray() })
        {
            var report = ReadBoth(bytes);
            Assert.Empty(report.Findings);
            var invoice = report.Invoice;
            Assert.Equal(["Frame", "Wheel", "Wheel"], invoice.Lines[0].Item.Components.Select(c => c.Name));
            Assert.Equal((2m, "H87"), (invoice.Lines[0].Item.Components[1].Quantity, invoice.Lines[0].Item.Components[1].UnitCode));
            Assert.Equal([new ItemInstance { BatchId = "B-1", SerialNumber = "SN-1" }, new ItemInstance { SerialNumber = "SN-1" }], invoice.Lines[0].Item.Instances);
            Assert.Equal([new ItemInstance { SerialNumber = "SN-2" }], invoice.Lines[1].Item.Instances);

            // They describe the item. No line, quantity, price or total depends on them.
            Assert.Equal(control, invoice with { Lines = [.. invoice.Lines.Select(l => l with { Item = l.Item with { Components = [], Instances = [] } })] });
            var calculated = Raitung.Calculation.InvoiceCalculator.Calculate(invoice);
            Assert.Equal((2, control.Totals), (calculated.Lines.Count, calculated.Totals));

            var edited = CiiWriter.ToBytes(invoice with { BuyerReference = "Edited" }, release);
            var expected = WithItemParts(release, "Edited");
            Assert.Equal(XmlCanonical.Lines(Bytes(expected)), XmlCanonical.Lines(edited));
            Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
            var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
            Assert.True(verdict.IsValid, verdict.ToString());

            // Changing one of two equal components leaves its twin.
            var item = invoice.Lines[0].Item;
            var changed = invoice with { Lines = [invoice.Lines[0] with { Item = item with { Components = [item.Components[0], item.Components[1] with { Quantity = 3m }, item.Components[2]] } }, invoice.Lines[1]] };
            var difference = Assert.Single(InvoiceComparer.Compare(invoice, ReadBoth(CiiWriter.ToBytes(changed, release)).Invoice));
            Assert.Equal(new InvoiceField("Lines[0].Item.Components[1].Quantity", "BT-X-20"), difference.After);
        }
    }

    [Fact]
    public void Components_and_serial_numbers_need_the_extended_profile()
    {
        var invoice = ReadBoth(Bytes(WithItemParts(FacturXRelease.V110))).Invoice;
        foreach (var profile in new[] { InvoiceProfiles.Basic, InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var target = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            foreach (var preview in new[] { CiiWriter.Preview(target), UblWriter.Preview(target) })
            {
                Assert.Equal(["BG-X-84", "BG-X-84", "BG-X-1", "BG-X-1", "BG-X-1", "BG-X-84"], preview.Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field.Term));
            }

            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(target));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(target));
        }
    }

    [Fact]
    public void Odd_components_never_stop_the_read_and_every_loss_is_reported()
    {
        var xml = TwoLines();
        Product(xml, 0).Add(
            new XElement(s_ram + "IndividualTradeProductInstance"),
            new XElement(s_ram + "IndividualTradeProductInstance", new XElement(s_ram + "BatchID", new XAttribute("schemeID", "X"), " B-1 ")),
            new XElement(s_ram + "IncludedReferencedProduct", new XElement(s_ram + "UnitQuantity", new XAttribute("unitCode", "H87"), "1e3")),
            new XElement(s_ram + "IncludedReferencedProduct", new XElement(s_ram + "GlobalID", "4012345678901"), new XElement(s_ram + "GlobalID"),
                new XElement(s_ram + "Name", "Frame"), new XElement(s_ram + "UnitQuantity", "1.50")));
        var report = ReadBoth(Bytes(xml));
        var item = report.Invoice.Lines[0].Item;
        Assert.Equal([new ItemInstance { BatchId = "B-1" }], item.Instances);
        Assert.Equal([new ItemComponent { StandardIdentifiers = [new("4012345678901")], Name = "Frame", Quantity = 1.50m }], item.Components);
        Assert.Equal(
            [
                (ImportEffect.Changed, "Lines[0].Item.Instances[0].BatchId", "IndividualTradeProductInstance[2]/BatchID[1]"),
                (ImportEffect.Omitted, "Lines[0].Item.Instances[0].BatchId", "BatchID[1]/@schemeID"),
                (ImportEffect.Omitted, "Lines[0].Item", "IncludedReferencedProduct[1]/UnitQuantity[1]"),
                (ImportEffect.Omitted, "Lines[0].Item", "UnitQuantity[1]/@unitCode"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field!.Path, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));

        var odd = report.Invoice with { Lines = [report.Invoice.Lines[0] with { Item = item with
        {
            Instances = [new() { BatchId = " " }, new() { SerialNumber = "S " }],
            Components = [new() { UnitCode = "H87" }, new() { Id = " C", StandardIdentifiers = [new("1", "0160"), new(""), new(" X")], Name = " ", UnitCode = "H87" }],
        } }] };
        Assert.Equal(
            [
                (ExportEffect.Omitted, "Lines[0].Item.Instances[0]"), (ExportEffect.Normalized, "Lines[0].Item.Instances[1].SerialNumber"),
                (ExportEffect.Omitted, "Lines[0].Item.Components[0]"), (ExportEffect.Normalized, "Lines[0].Item.Components[1].Id"),
                (ExportEffect.Omitted, "Lines[0].Item.Components[1].StandardIdentifiers[1]"), (ExportEffect.Normalized, "Lines[0].Item.Components[1].StandardIdentifiers[2].Value"),
                (ExportEffect.Omitted, "Lines[0].Item.Components[1].Name"), (ExportEffect.Omitted, "Lines[0].Item.Components[1].UnitCode"),
            ],
            CiiWriter.Preview(odd).Findings.Select(f => (f.Effect, f.Field.Path)));
        Assert.Contains("Lines[0].Item.Components[0].StandardIdentifiers[1].Value", CiiWriter.Preview(odd).Findings.Select(f => f.TargetField?.Path));
        var back = ReadBoth(CiiWriter.ToBytes(odd)).Invoice.Lines[0].Item;
        Assert.Equal([new ItemInstance { SerialNumber = "S" }], back.Instances);
        Assert.Equal([new ItemComponent { Id = "C", StandardIdentifiers = [new("1", "0160"), new("X")] }], back.Components);
    }

    // Two equal wheels, a serial number that appears twice and one on the second line.
    private static XElement WithItemParts(FacturXRelease release, string? reference = null)
    {
        var xml = Parse(CiiWriter.ToBytes(TwoLineModel() is var model && reference is null ? model : model with { BuyerReference = reference }, release));
        XElement Part(string name, string scheme, params object[] more) => new(s_ram + "IncludedReferencedProduct", new XElement(s_ram + "ID", "C-" + name),
            new XElement(s_ram + "GlobalID", new XAttribute("schemeID", scheme), "4012345678901"), new XElement(s_ram + "GlobalID", new XAttribute("schemeID", scheme), "4012345678918"),
            new XElement(s_ram + "SellerAssignedID", "S-1"), new XElement(s_ram + "BuyerAssignedID", "B-1"), new XElement(s_ram + "IndustryAssignedID", "I-1"),
            new XElement(s_ram + "Name", name), more);
        XElement Wheel() => Part("Wheel", "0160", new XElement(s_ram + "Description", "26 inch"), new XElement(s_ram + "UnitQuantity", new XAttribute("unitCode", "H87"), "2"));
        Product(xml, 0).Add(Instance("SN-1", "B-1"), Instance("SN-1"), Part("Frame", "0088"), Wheel(), Wheel());
        Product(xml, 1).Add(Instance("SN-2"));
        return xml;
    }

    private static Invoice TwoLineModel()
    {
        var model = XRechnungInvoices.Simple();
        var line = model.Lines[0];
        return Raitung.Calculation.InvoiceCalculator.Calculate(model with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier, Lines = [line with { Id = "1" }, line with { Id = "2" }],
        });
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
