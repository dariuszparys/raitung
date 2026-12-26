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
    public void Extended_quotations_and_objects_survive_an_unrelated_edit(FacturXRelease release)
    {
        var xml = WithQuotations();
        foreach (var bytes in new[] { Bytes(xml), InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), Bytes(xml))).Xml.ToArray() })
        {
            var report = ReadBoth(bytes);
            Assert.Empty(report.Findings);
            var invoice = report.Invoice;
            Assert.Equal(new QuotationReference { Id = "QUOTE-1", IssueDate = new(2026, 1, 15) }, invoice.Quotation);
            Assert.Equal(new LineQuotationReference { Id = "QUOTE-1", LineId = "7", IssueDate = new(2026, 1, 15) }, invoice.Lines[0].Quotation);
            Assert.Equal([new Identifier("METER-1", "ABT"), new Identifier("METER-1", "ABT")], invoice.AdditionalInvoicedObjectIdentifiers);
            Assert.Equal(["130", "916"], invoice.Lines[0].AdditionalObjects.Select(o => o.TypeCode));

            var edited = CiiWriter.ToBytes(invoice with { BuyerReference = "Edited" }, release);
            var expected = Parse(CiiWriter.ToBytes(Parsed() with { BuyerReference = "Edited" }, release));
            AddQuotations(expected);
            Assert.Equal(XmlCanonical.Lines(Bytes(expected)), XmlCanonical.Lines(edited));
            Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
            var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
            Assert.True(verdict.IsValid, verdict.ToString());

            // Taking out one object leaves its twin and the quotations.
            var less = invoice with { AdditionalInvoicedObjectIdentifiers = [.. invoice.AdditionalInvoicedObjectIdentifiers.Skip(1)] };
            Assert.Empty(InvoiceComparer.Compare(less, ReadBoth(CiiWriter.ToBytes(less, release)).Invoice));
        }

        static Invoice Parsed() => XRechnungInvoices.Simple() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
    }

    [Fact]
    public void A_quotation_needs_the_extended_profile()
    {
        var invoice = ReadBoth(Bytes(WithQuotations())).Invoice;
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var target = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            foreach (var preview in new[] { CiiWriter.Preview(target), UblWriter.Preview(target) })
            {
                Assert.Equal(["BG-X-61", "BG-X-47"], preview.Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field.Term));
                Assert.Equal(5, preview.Findings.Count(f => f.Effect == ExportEffect.UnsupportedByProfile));
            }

            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(target));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(target));
        }

        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(Bytes(WithQuotations())).AssessConversion().Status);

        // In another profile the reader leaves the quotation out and names it.
        var report = ReadBoth(Bytes(Downgraded(WithQuotations())));
        Assert.Null(report.Invoice.Quotation);
        Assert.Null(report.Invoice.Lines[0].Quotation);
        Assert.True(report.IsComplete);
        Assert.All(report.Findings, f => Assert.Contains("/QuotationReferencedDocument[1]/", f.SourcePath, StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.SourcePath.EndsWith("/LineID[1]", StringComparison.Ordinal));
        Assert.DoesNotContain("QUOTE", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Quotations_and_objects_are_compared()
    {
        var invoice = ReadBoth(Bytes(WithQuotations())).Invoice;
        var line = invoice.Lines[0];
        var other = invoice with
        {
            Quotation = new() { Id = "QUOTE-2" },
            AdditionalInvoicedObjectIdentifiers = [new("METER-1", "ABT"), new("METER-2")],
            Lines = [line with { Quotation = new() { Id = "QUOTE-2", LineId = "8" }, ObjectTypeCode = "916", AdditionalObjects = [.. line.AdditionalObjects.Reverse()] }],
        };
        Assert.Equal(
            [
                "AdditionalInvoicedObjectIdentifiers[1].Value", "AdditionalInvoicedObjectIdentifiers[1].SchemeId", "Quotation.Id", "Quotation.IssueDate",
                "Lines[0].ObjectTypeCode",
                "Lines[0].AdditionalObjects[0].Identifier.Value", "Lines[0].AdditionalObjects[0].Identifier.SchemeId", "Lines[0].AdditionalObjects[0].TypeCode",
                "Lines[0].AdditionalObjects[1].Identifier.Value", "Lines[0].AdditionalObjects[1].Identifier.SchemeId", "Lines[0].AdditionalObjects[1].TypeCode",
                "Lines[0].Quotation.Id", "Lines[0].Quotation.LineId", "Lines[0].Quotation.IssueDate",
            ],
            InvoiceComparer.Compare(invoice, other).Select(d => (d.Before ?? d.After)!.Path));
        Assert.Equal(InvoiceDifferenceKind.Changed, Assert.Single(InvoiceComparer.Compare(invoice, other), d => d.Before?.Path == "Lines[0].ObjectTypeCode").Kind);
    }

    [Fact]
    public void Quotation_parts_without_a_place_are_reported()
    {
        XNamespace qdt = CiiNamespaces.Qdt;
        var xml = WithQuotations();
        foreach (var quotation in xml.Descendants(s_ram + "QuotationReferencedDocument"))
        {
            quotation.Element(s_ram + "LineID")?.Remove();
            quotation.Element(s_ram + "IssuerAssignedID")!.AddAfterSelf(new XElement(s_ram + "LineID", "9"), new XElement(s_ram + "TypeCode", "310"));
            quotation.Descendants(qdt + "DateTimeString").Single().Value = "2026";
        }

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(new QuotationReference { Id = "QUOTE-1" }, report.Invoice.Quotation);
        Assert.Equal(
            [
                ("Lines[0].Quotation", "TypeCode[1]"), ("Lines[0].Quotation.IssueDate", "DateTimeString[1]"),
                ("Quotation", "LineID[1]"), ("Quotation", "TypeCode[1]"), ("Quotation.IssueDate", "DateTimeString[1]"),
            ],
            report.Findings.Select(f => (f.Field!.Path, f.SourcePath.Split('/')[^1])));
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Omitted, f.Effect));
    }

    [Fact]
    public void Empty_or_padded_references_are_predicted()
    {
        var invoice = ReadBoth(Bytes(WithQuotations())).Invoice;
        var line = invoice.Lines[0];
        var odd = invoice with
        {
            Quotation = new() { Id = " QUOTE-1" },
            AdditionalInvoicedObjectIdentifiers = [new(" ", "ABT"), new("METER-1 ")],
            Lines = [line with { ObjectIdentifier = null, ObjectTypeCode = "916", AdditionalObjects = [new() { Identifier = new("A"), TypeCode = "" }], Quotation = new() { Id = "Q", LineId = " " } }],
        };
        Assert.Equal(
            [
                (ExportEffect.Omitted, "AdditionalInvoicedObjectIdentifiers[0]"), (ExportEffect.Normalized, "AdditionalInvoicedObjectIdentifiers[1].Value"),
                (ExportEffect.Normalized, "Quotation.Id"), (ExportEffect.Omitted, "Lines[0].ObjectTypeCode"),
                (ExportEffect.Normalized, "Lines[0].AdditionalObjects[0].TypeCode"), (ExportEffect.Normalized, "Lines[0].AdditionalObjects[0]"),
                (ExportEffect.Omitted, "Lines[0].Quotation.LineId"),
            ],
            CiiWriter.Preview(odd).Findings.Select(f => (f.Effect, f.Field.Path)));
        var back = ReadBoth(CiiWriter.ToBytes(odd)).Invoice;
        Assert.Equal([new Identifier("METER-1")], back.AdditionalInvoicedObjectIdentifiers);
        Assert.Equal(new QuotationReference { Id = "QUOTE-1" }, back.Quotation);
        Assert.Equal((new Identifier("A"), "130"), (back.Lines[0].ObjectIdentifier, back.Lines[0].ObjectTypeCode));
    }

    [Fact]
    public void Blank_single_references_and_empty_quotations_are_predicted()
    {
        var source = ReadBoth(Bytes(WithQuotations())).Invoice;
        var empty = source with { Quotation = new(), Lines = [source.Lines[0] with { Quotation = new() }] };
        Assert.Equal([(ExportEffect.Omitted, "Quotation"), (ExportEffect.Omitted, "Lines[0].Quotation")],
            CiiWriter.Preview(empty).Findings.Select(f => (f.Effect, f.Field.Path)));
        Assert.Null(ReadBoth(CiiWriter.ToBytes(empty)).Invoice.Quotation);

        var blank = XRechnungInvoices.Simple() with { InvoicedObjectIdentifier = new(" ", "ABT"), AdditionalInvoicedObjectIdentifiers = [new("A")] };
        blank = blank with { Lines = [blank.Lines[0] with { ObjectIdentifier = new(" "), ObjectTypeCode = "916", AdditionalObjects = [new() { Identifier = new("B"), TypeCode = " 130" }] }] };
        (ExportEffect, string)[] line =
        [
            (ExportEffect.Omitted, "Lines[0].ObjectIdentifier"), (ExportEffect.Omitted, "Lines[0].ObjectTypeCode"),
            (ExportEffect.UnsupportedByProfile, "Lines[0].AdditionalObjects[0].Identifier"), (ExportEffect.Normalized, "Lines[0].AdditionalObjects[0].TypeCode"),
            (ExportEffect.Normalized, "Lines[0].AdditionalObjects[0]"),
        ];
        (ExportEffect, string)[] all =
        [
            (ExportEffect.Omitted, "InvoicedObjectIdentifier"), (ExportEffect.UnsupportedByProfile, "AdditionalInvoicedObjectIdentifiers[0]"),
            (ExportEffect.Normalized, "AdditionalInvoicedObjectIdentifiers[0]"), .. line,
        ];
        Assert.Equal(all, UblWriter.Preview(blank).Findings.Select(f => (f.Effect, f.Field.Path)).Where(f => f.Path.Contains("Object", StringComparison.Ordinal)));
        Assert.Equal(all, CiiWriter.Preview(blank).Findings.Select(f => (f.Effect, f.Field.Path)).Where(f => f.Path.Contains("Object", StringComparison.Ordinal)));
        var back = ReadBoth(UblWriter.ToBytes(blank)).Invoice;
        Assert.Equal((new Identifier("A"), new Identifier("B"), "130"), (back.InvoicedObjectIdentifier, back.Lines[0].ObjectIdentifier, back.Lines[0].ObjectTypeCode));

        // BASIC has no object reference at all.
        var basic = blank with { SpecificationIdentifier = InvoiceProfiles.Basic.SpecificationIdentifier };
        Assert.All(CiiWriter.Preview(basic).Findings.Where(f => f.Effect == ExportEffect.UnsupportedByProfile), f => Assert.Contains("does not include", f.Reason, StringComparison.Ordinal));
    }

    [Fact]
    public void A_lost_part_of_a_further_ubl_object_names_that_object()
    {
        var xml = WithReferences(cii: false, "380");
        var single = xml.Elements(s_cac + "AdditionalDocumentReference").Single(d => (string?)d.Element(s_cbc + "DocumentTypeCode") == "130");
        single.AddAfterSelf(new XElement(single.Name, new XElement(s_cbc + "ID", "OTHER"), new XElement(s_cbc + "DocumentTypeCode", "130"),
            new XElement(s_cbc + "DocumentDescription", "hidden")));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Omitted, "AdditionalInvoicedObjectIdentifiers[0]"), (finding.Effect, finding.Field!.Path));
    }

    private static XElement WithQuotations()
    {
        var xml = Parse(CiiWriter.ToBytes(XRechnungInvoices.Simple() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier }));
        AddQuotations(xml);
        return xml;
    }

    // Two equal objects and a third on the header; two roles on the line; a quotation on both.
    private static void AddQuotations(XElement xml)
    {
        XNamespace qdt = CiiNamespaces.Qdt;
        XElement Quotation(string? line) => new(s_ram + "QuotationReferencedDocument", new XElement(s_ram + "IssuerAssignedID", "QUOTE-1"),
            line is null ? null : new XElement(s_ram + "LineID", line),
            new XElement(s_ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString", new XAttribute("format", "102"), "20260115")));
        xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Add(Quotation(null),
            CiiDocument("METER-1", "130", "ABT"), CiiDocument("METER-1", "130", "ABT"), CiiDocument("METER-9", "130", null));
        xml.Descendants(s_ram + "SpecifiedLineTradeAgreement").First().AddFirst(Quotation("7"));
        xml.Descendants(s_ram + "SpecifiedTradeSettlementLineMonetarySummation").First()
            .AddAfterSelf(CiiDocument("LINE-1", "130", "ABT"), CiiDocument("LINE-2", "916", null), CiiDocument("LINE-3", "130", null));
    }
}
