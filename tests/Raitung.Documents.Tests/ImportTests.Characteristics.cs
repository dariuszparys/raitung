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
    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Coded_and_measured_characteristics_survive_an_unrelated_edit(FacturXRelease release)
    {
        var listId = release == FacturXRelease.V110 ? "6313" : null;
        var xml = WithCharacteristics(release, listId);
        foreach (var bytes in new[] { Bytes(xml), InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), Bytes(xml))).Xml.ToArray() })
        {
            var report = ReadBoth(bytes);
            Assert.Empty(report.Findings);
            var invoice = report.Invoice;
            Assert.Equal(
                [
                    new("Colour", "Blue"),
                    new("", "Red") { TypeCode = "AAA" },
                    new("Weight", "") { Measure = 2m, MeasureUnitCode = "KGM" },
                    new("Weight", "") { Measure = 2.50m, MeasureUnitCode = "KGM" },
                    new("Finish", "Matt") { TypeCode = "AAA", TypeCodeListId = listId },
                    new("", "") { TypeCode = "AAB", Measure = 0m, MeasureUnitCode = "MTR" },
                ],
                invoice.Lines[0].Item.Properties);
            Assert.Equal([new("Colour", "Green")], invoice.Lines[1].Item.Properties);

            Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
            var edited = CiiWriter.ToBytes(invoice with { BuyerReference = "Edited" }, release);
            Assert.Equal(XmlCanonical.Lines(Bytes(WithCharacteristics(release, listId, "Edited"))), XmlCanonical.Lines(edited));
            var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
            Assert.True(verdict.IsValid, verdict.ToString());

            var item = invoice.Lines[0].Item;
            var changed = invoice with { Lines = [invoice.Lines[0] with { Item = item with { Properties = [.. item.Properties.Take(2), item.Properties[2] with { MeasureUnitCode = "GRM" }, .. item.Properties.Skip(3)] } }, invoice.Lines[1]] };
            var difference = Assert.Single(InvoiceComparer.Compare(invoice, ReadBoth(CiiWriter.ToBytes(changed, release)).Invoice));
            Assert.Equal(new InvoiceField("Lines[0].Item.Properties[2].MeasureUnitCode", "BT-X-12-0"), difference.After);
        }
    }

    [Fact]
    public void A_target_without_the_code_list_or_the_code_says_so_before_writing()
    {
        var invoice = ReadBoth(Bytes(WithCharacteristics(FacturXRelease.V110, "6313"))).Invoice;
        var finding = Assert.Single(CiiWriter.Preview(invoice).Findings, f => f.Effect == ExportEffect.RejectedByWriter);
        Assert.Equal(new InvoiceField("Lines[0].Item.Properties[4].TypeCodeListId", "BT-X-11-1"), finding.Field);
        Assert.Contains("BT-X-11-1", Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(invoice)).Message, StringComparison.Ordinal);

        // A code or measure that is cleared leaves nothing in its place.
        var cleared = invoice with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier, Lines = [invoice.Lines[0] with { Item = invoice.Lines[0].Item with { Properties = [new("", "Red"), new("Weight", ""), new("Colour", "Blue")] } }, invoice.Lines[1]] };
        foreach (var preview in new[] { CiiWriter.Preview(cleared), UblWriter.Preview(cleared) })
        {
            Assert.Equal(["Lines[0].Item.Properties[0]", "Lines[0].Item.Properties[1]"], preview.Findings.Where(f => f.Effect == ExportEffect.Omitted).Select(f => f.Field.Path));
        }

        var named = InvoiceComparer.Compare(cleared, cleared with { Lines = [cleared.Lines[0] with { Item = cleared.Lines[0].Item with { Properties = [new("Colour", "Red"), .. cleared.Lines[0].Item.Properties.Skip(1)] } }, cleared.Lines[1]] });
        Assert.Null(Assert.Single(named).Before);

        string[] terms = ["BT-X-11", "BT-X-12", "BT-X-12", "BT-X-11", "BT-X-11-1", "BT-X-11", "BT-X-12"];
        foreach (var profile in new[] { InvoiceProfiles.Basic, InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var target = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            Assert.Equal(terms, CiiWriter.Preview(target).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field.Term));
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(target));
            Assert.Equal(terms, UblWriter.Preview(target).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter && f.Field.Term != "BT-X-12-0").Select(f => f.Field.Term));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(target));
        }
    }

    [Fact]
    public void An_incomplete_characteristic_is_reported_or_stops_the_read()
    {
        var xml = WithCharacteristics(FacturXRelease.V110, "6313");
        var characteristics = xml.Descendants(s_ram + "ApplicableProductCharacteristic").ToArray();
        characteristics[0].AddFirst(new XElement(s_ram + "TypeCode", new XAttribute("listID", "6313")));
        characteristics[4].Element(s_ram + "TypeCode")!.Add(new XAttribute("listVersionID", "D25A"));
        characteristics[4].Element(s_ram + "Description")!.AddAfterSelf(new XElement(s_ram + "ValueMeasure", new XAttribute("unitCode", "KGM"), "1e3"));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
            [
                (ImportEffect.Omitted, "Lines[0].Item.Properties[0].TypeCodeListId", "TypeCode[1]/@listID"),
                (ImportEffect.Omitted, "Lines[0].Item.Properties[4].TypeCode", "TypeCode[1]/@listVersionID"),
                (ImportEffect.Omitted, "Lines[0].Item.Properties[4].Measure", "ApplicableProductCharacteristic[5]/ValueMeasure[1]"),
                (ImportEffect.Omitted, "Lines[0].Item.Properties[4].MeasureUnitCode", "ValueMeasure[1]/@unitCode"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field!.Path, string.Join('/', f.SourcePath.Split('/').TakeLast(2)))));

        // Outside EXTENDED the reader leaves the codes out and says so.
        var plain = Downgraded(TwoLines());
        Product(plain, 0).Elements(s_ram + "ApplicableProductCharacteristic").Remove();
        Product(plain, 0).Add(new XElement(s_ram + "ApplicableProductCharacteristic", new XElement(s_ram + "TypeCode", "AAA"),
            new XElement(s_ram + "Description", "Colour"), new XElement(s_ram + "Value", "Blue")));
        var lost = ReadBoth(Bytes(plain));
        Assert.Equal([new("Colour", "Blue")], lost.Invoice.Lines[0].Item.Properties);
        Assert.Equal((ImportEffect.Omitted, "BT-X-11"), (Assert.Single(lost.Findings).Effect, lost.Findings[0].Field!.Term));

        characteristics[2].Element(s_ram + "ValueMeasure")!.Value = "heavy";
        Assert.Contains("BT-X-12", Assert.Throws<InvoiceReadException>(InvoiceReader.Open(Bytes(xml)).ReadInvoice).Message, StringComparison.Ordinal);
        characteristics[2].Element(s_ram + "ValueMeasure")!.Remove();
        Assert.Contains("BT-161", Assert.Throws<InvoiceReadException>(InvoiceReader.Open(Bytes(xml)).ReadInvoice).Message, StringComparison.Ordinal);
        characteristics[2].Remove();
        characteristics[1].Element(s_ram + "TypeCode")!.Remove();
        Assert.Contains("BT-160", Assert.Throws<InvoiceReadException>(InvoiceReader.Open(Bytes(xml)).ReadInvoice).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Odd_codes_and_measures_are_previewed_as_they_are_read_again()
    {
        var model = TwoLineModel();
        var odd = model with
        {
            Lines = [model.Lines[0] with { Item = model.Lines[0].Item with { Properties =
            [
                new("A", "1") { TypeCode = " AAA ", TypeCodeListId = " " },
                new("B", "2") { TypeCode = " ", TypeCodeListId = "6313", MeasureUnitCode = "KGM" },
                new("C", "") { Measure = 1m, MeasureUnitCode = "KGM " },
            ] } }, model.Lines[1]],
        };
        Assert.Equal(
            [
                (ExportEffect.Normalized, "Properties[0].TypeCode"), (ExportEffect.Omitted, "Properties[0].TypeCodeListId"),
                (ExportEffect.Omitted, "Properties[1].TypeCode"), (ExportEffect.Omitted, "Properties[1].TypeCodeListId"),
                (ExportEffect.Omitted, "Properties[1].MeasureUnitCode"), (ExportEffect.Normalized, "Properties[2].MeasureUnitCode"),
            ],
            CiiWriter.Preview(odd).Findings.Select(f => (f.Effect, f.Field.Path.Split("Item.")[1])));
        Assert.Equal([new("A", "1") { TypeCode = "AAA" }, new("B", "2"), new("C", "") { Measure = 1m, MeasureUnitCode = "KGM" }],
            ReadBoth(CiiWriter.ToBytes(odd)).Invoice.Lines[0].Item.Properties);
    }

    private static XElement WithCharacteristics(FacturXRelease release, string? listId, string? reference = null)
    {
        var model = TwoLineModel();
        ItemProperty[] placeholders = [new("Colour", "Blue"), new("-", "-"), new("-", "-"), new("-", "-"), new("-", "-"), new("-", "-")];
        var xml = Parse(CiiWriter.ToBytes(model with
        {
            BuyerReference = reference ?? model.BuyerReference,
            Lines = [model.Lines[0] with { Item = model.Lines[0].Item with { Properties = [.. placeholders] } },
                model.Lines[1] with { Item = model.Lines[1].Item with { Properties = [new("Colour", "Green")] } }],
        }, release));
        var targets = xml.Descendants(s_ram + "ApplicableProductCharacteristic").ToArray();
        XElement Code(string code, string? list = null) => new(s_ram + "TypeCode", list is null ? null : new XAttribute("listID", list), code);
        XElement Measure(string value, string unit) => new(s_ram + "ValueMeasure", new XAttribute("unitCode", unit), value);
        targets[1].ReplaceNodes(Code("AAA"), new XElement(s_ram + "Value", "Red"));
        targets[2].ReplaceNodes(new XElement(s_ram + "Description", "Weight"), Measure("2", "KGM"));
        targets[3].ReplaceNodes(new XElement(s_ram + "Description", "Weight"), Measure("2.50", "KGM"));
        targets[4].ReplaceNodes(Code("AAA", listId), new XElement(s_ram + "Description", "Finish"), new XElement(s_ram + "Value", "Matt"));
        targets[5].ReplaceNodes(Code("AAB"), Measure("0", "MTR"));
        return xml;
    }
}
