using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Ubl;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly Attachment s_file = new() { MimeCode = "text/csv", FileName = "hours.csv", Content = "a;b"u8.ToArray() };

    [Theory]
    [InlineData(true, "380")]
    [InlineData(false, "380")]
    [InlineData(false, "381")]
    public void References_and_supporting_documents_are_lossless_in_any_order(bool cii, string type)
    {
        var xml = WithReferences(cii, type);
        var report = ReadBoth(Bytes(xml));
        Assert.Empty(report.Findings);
        Assert.Equal("hours.csv", report.Invoice.SupportingDocuments[0].Attachment!.FileName);
        Assert.Equal("P-1", report.Invoice.Project!.Id);

        var name = cii ? s_ram + "AdditionalReferencedDocument" : s_cac + "AdditionalDocumentReference";
        var documents = (cii ? xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single() : xml).Elements(name).ToArray();
        Assert.True(documents.Length >= 3);
        documents[0].AddBeforeSelf(documents.Reverse().Select(d => new XElement(d)));
        documents.Remove();
        var reordered = ReadBoth(Bytes(xml));
        Assert.Empty(reordered.Findings);
        Assert.Equal(report.Invoice.InvoicedObjectIdentifier, reordered.Invoice.InvoicedObjectIdentifier);
        Assert.Equal(report.Invoice.SupportingDocuments.Reverse(), reordered.Invoice.SupportingDocuments);
    }

    [Theory]
    [InlineData(true, "380", false, "OTHER", "AAB")]
    [InlineData(true, "380", false, "METER", "ABZ")]
    [InlineData(true, "380", true, "METER", "AAB")]
    [InlineData(false, "380", false, "OTHER", "AAB")]
    [InlineData(false, "381", false, "METER", "ABZ")]
    [InlineData(false, "380", true, "METER", "AAB")]
    [InlineData(false, "381", true, "OTHER", "AAB")]
    public void Several_invoiced_objects_keep_their_order_and_the_single_view(bool cii, string type, bool line, string id, string scheme)
    {
        var xml = WithReferences(cii, type);
        var parent = !line ? cii ? xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single() : xml
            : xml.Descendants().Single(e => e.Name.LocalName is "InvoiceLine" or "CreditNoteLine" or "SpecifiedLineTradeSettlement");
        var single = parent.Elements().Single(d => d.Elements().Any(e => e.Name.LocalName is "TypeCode" or "DocumentTypeCode" && e.Value == "130"));

        // The CII reader takes the last object as the single one, the UBL reader the first. The rest stay beside it.
        if (cii)
        {
            single.AddBeforeSelf(CiiDocument(id, "130", scheme), CiiDocument("THIRD", "130", null));
        }
        else
        {
            single.AddAfterSelf(new XElement(single.Name, new XElement(s_cbc + "ID", new XAttribute("schemeID", scheme), id), new XElement(s_cbc + "DocumentTypeCode", "130")),
                new XElement(single.Name, new XElement(s_cbc + "ID", "THIRD"), new XElement(s_cbc + "DocumentTypeCode", "130")));
        }

        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.Empty(report.Findings);
        var invoice = report.Invoice;
        var others = line ? invoice.Lines[0].AdditionalObjects.Select(o => o.Identifier) : invoice.AdditionalInvoicedObjectIdentifiers;
        Assert.Equal([new Identifier(id, scheme), new Identifier("THIRD")], others);
        Assert.Equal(new Identifier("METER", "AAB"), line ? invoice.Lines[0].ObjectIdentifier : invoice.InvoicedObjectIdentifier);

        // An unrelated edit, and one of the single view, leave the others alone.
        byte[] Write(Invoice value) => cii ? CiiWriter.ToBytes(value) : UblWriter.ToBytes(value);
        XElement[] Objects(byte[] written) => [.. Parse(written).Descendants(single.Name).Where(d => d.Parent!.Name == parent.Name
            && d.Elements().Any(e => e.Name.LocalName is "TypeCode" or "DocumentTypeCode" && e.Value == "130"))];
        var source = Objects(bytes).Select(o => o.ToString());
        Assert.Equal(source, Objects(Write(invoice with { BuyerAccountingReference = "Edited" })).Select(o => o.ToString()));
        Assert.Equal(source.Count(), Objects(Write(invoice)).Length);
        var changed = line ? invoice with { Lines = [invoice.Lines[0] with { ObjectIdentifier = new("NEW") }] } : invoice with { InvoicedObjectIdentifier = new("NEW") };
        Assert.Empty(InvoiceComparer.Compare(changed, ReadBoth(Write(changed)).Invoice));
        Assert.Equal(3, Objects(Write(changed)).Length);

        // EN 16931 defines one object. The preview says so, and the single view of a cleared object is predicted.
        var path = line ? "Lines[0].AdditionalObjects[{0}].Identifier" : "AdditionalInvoicedObjectIdentifiers[{0}]";
        var preview = cii ? CiiWriter.Preview(invoice) : UblWriter.Preview(invoice);
        Assert.Equal([path.Replace("{0}", "0", StringComparison.Ordinal), path.Replace("{0}", "1", StringComparison.Ordinal)],
            preview.Findings.Where(f => f.Effect == ExportEffect.UnsupportedByProfile).Select(f => f.Field.Path));
        var cleared = line ? invoice with { Lines = [invoice.Lines[0] with { ObjectIdentifier = null }] } : invoice with { InvoicedObjectIdentifier = null };
        var promoted = Assert.Single((cii ? CiiWriter.Preview(cleared) : UblWriter.Preview(cleared)).Findings, f => f.Effect == ExportEffect.Normalized);
        Assert.EndsWith(cii ? "[1]" : "[0]", promoted.Field.Path, StringComparison.Ordinal);
        var reread = ReadBoth(Write(cleared)).Invoice;
        Assert.Equal(cii ? new Identifier("THIRD") : new Identifier(id, scheme), line ? reread.Lines[0].ObjectIdentifier : reread.InvoicedObjectIdentifier);

        // The other syntax puts the single object where its reader looks for it, so the model stays the same.
        var converted = ReadBoth(cii ? UblWriter.ToBytes(invoice) : CiiWriter.ToBytes(invoice)).Invoice;
        Assert.Empty(InvoiceComparer.Compare(invoice, converted));
    }

    [Fact]
    public void Cii_document_roles_changed_by_the_reader_are_reported()
    {
        var xml = WithReferences(cii: true, "380");
        var agreement = xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single();
        var last = agreement.Elements(s_ram + "AdditionalReferencedDocument").Last();
        last.AddAfterSelf(CiiDocument("QUOTE", "310", null), CiiDocument(null, "130", "AAB"));
        xml.Descendants(s_ram + "SpecifiedLineTradeSettlement").Single().Element(s_ram + "AdditionalReferencedDocument")!.AddAfterSelf(
            CiiDocument(null, "130", "ZZZ"), CiiDocument("NOTE", "916", null));
        var report = ReadBoth(Bytes(xml));

        Assert.Equal(["HOURS", "LINK", "QUOTE", null], report.Invoice.SupportingDocuments.Select(d => d.Reference));
        var line = report.Invoice.Lines[0];
        Assert.Equal(("NOTE", "916"), (line.ObjectIdentifier!.Value, line.ObjectTypeCode));
        Assert.Equal([new LineObjectReference { Identifier = new("METER", "AAB") }], line.AdditionalObjects);
        Assert.Equal(
            [
                (ImportEffect.Omitted, "Lines[0].ObjectIdentifier", "AdditionalReferencedDocument[2]/ReferenceTypeCode[1]"),
                (ImportEffect.Changed, "SupportingDocuments[2]", "AdditionalReferencedDocument[5]/TypeCode[1]"),
                (ImportEffect.Changed, "SupportingDocuments[3]", "AdditionalReferencedDocument[6]/TypeCode[1]"),
                (ImportEffect.Omitted, "SupportingDocuments[3]", "AdditionalReferencedDocument[6]/ReferenceTypeCode[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, f.SourcePath[f.SourcePath.IndexOf("AdditionalReferencedDocument", StringComparison.Ordinal)..])));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(false, " ")]
    public void A_line_reference_without_a_type_code_is_not_silently_an_invoiced_object(bool cii, string? code)
    {
        var xml = WithReferences(cii, "380");
        var line = xml.Descendants().Single(e => e.Name.LocalName is "InvoiceLine" or "IncludedSupplyChainTradeLineItem");
        var reference = line.Descendants().Single(e => e.Name.LocalName is "DocumentReference" or "AdditionalReferencedDocument");
        var type = reference.Elements().Single(e => e.Name.LocalName is "DocumentTypeCode" or "TypeCode");
        type.ReplaceWith(code is null ? null : new XElement(type.Name, code));
        reference.Add(new XElement(type.Name.Namespace + "Unknown", "hidden"));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("METER", report.Invoice.Lines[0].ObjectIdentifier!.Value);
        Assert.Equal(
            [(ImportEffect.Changed, reference.Name.LocalName + "[1]"), (ImportEffect.Unassessed, "Unknown[1]")],
            report.Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
        Assert.All(report.Findings, f => Assert.Equal(new InvoiceField("Lines[0].ObjectIdentifier", "BT-128"), f.Field));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "")]
    [InlineData(false, "916")]
    public void A_supporting_document_without_a_special_role_is_lossless(bool cii, string? code)
    {
        var xml = WithReferences(cii, "380");
        if (cii)
        {
            xml.Descendants(s_ram + "TypeCode").First(e => e.Value == "916").Remove();
        }
        else
        {
            xml.Elements(s_cac + "AdditionalDocumentReference").First().Element(s_cbc + "ID")!.AddAfterSelf(new XElement(s_cbc + "DocumentTypeCode", code));
        }

        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
    }

    [Fact]
    public void Blank_references_and_padded_codes_lose_nothing()
    {
        var cii = WithReferences(cii: true, "380");
        cii.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Elements(s_ram + "AdditionalReferencedDocument").First()
            .AddBeforeSelf(CiiDocument(string.Empty, "130", string.Empty), CiiDocument(string.Empty, "50", null));
        cii.Descendants(s_ram + "SpecifiedLineTradeSettlement").Single().Element(s_ram + "AdditionalReferencedDocument")!
            .Element(s_ram + "ReferenceTypeCode")!.Value = "\n  ";
        foreach (var code in cii.Descendants(s_ram + "AdditionalReferencedDocument").Elements(s_ram + "TypeCode"))
        {
            code.Value = " " + code.Value + " ";
        }

        Assert.Empty(ReadBoth(Bytes(cii)).Findings);

        var ubl = WithReferences(cii: false, "380");
        var line = ubl.Element(s_cac + "InvoiceLine")!.Element(s_cac + "DocumentReference")!;
        line.Element(s_cbc + "DocumentTypeCode")!.Value = " 130 ";
        line.Element(s_cbc + "ID")!.SetAttributeValue("schemeID", "");
        line.Add(new XElement(s_cbc + "DocumentDescription", " "),
            new XElement(s_cac + "Attachment", new XElement(s_cac + "ExternalReference", new XElement(s_cbc + "URI"))));
        Assert.Empty(ReadBoth(Bytes(ubl)).Findings);
    }

    [Theory]
    [InlineData("50")]
    [InlineData("130")]
    public void A_blank_cii_reference_does_not_stand_for_the_one_it_displaces(string code)
    {
        var xml = WithReferences(cii: true, "380");
        xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Elements(s_ram + "AdditionalReferencedDocument").Last()
            .AddAfterSelf(CiiDocument(string.Empty, code, null));
        var report = ReadBoth(Bytes(xml));
        if (code == "130")
        {
            Assert.Empty(report.Findings);
            Assert.Equal(new Identifier("METER", "AAB"), report.Invoice.InvoicedObjectIdentifier);
            Assert.Empty(report.Invoice.AdditionalInvoicedObjectIdentifiers);
            return;
        }

        var finding = Assert.Single(report.Findings);
        Assert.Equal((ImportEffect.Omitted, "BT-17"), (finding.Effect, finding.Field?.Term));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Line_references_with_another_role_keep_it(bool cii)
    {
        var xml = WithReferences(cii, "380");
        var line = xml.Descendants().Single(e => e.Name.LocalName is "InvoiceLine" or "IncludedSupplyChainTradeLineItem");
        var reference = line.Descendants().Single(e => e.Name.LocalName is "DocumentReference" or "AdditionalReferencedDocument");
        if (cii)
        {
            reference.AddAfterSelf(CiiDocument("KEPT", "130", null));
            reference.Element(s_ram + "TypeCode")!.Value = "916";
        }
        else
        {
            reference.AddBeforeSelf(new XElement(reference.Name, new XElement(s_cbc + "ID", "KEPT"), new XElement(s_cbc + "DocumentTypeCode", "130")));
            reference.Element(s_cbc + "DocumentTypeCode")!.Value = "916";
        }

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(new Identifier("KEPT"), report.Invoice.Lines[0].ObjectIdentifier);
        Assert.Empty(report.Findings);
        Assert.Equal([new LineObjectReference { Identifier = new("METER", "AAB"), TypeCode = "916" }], report.Invoice.Lines[0].AdditionalObjects);
        Assert.Equal(report.Invoice, ReadBoth(cii ? CiiWriter.ToBytes(report.Invoice) : UblWriter.ToBytes(report.Invoice)).Invoice);
        var preview = cii ? CiiWriter.Preview(report.Invoice) : UblWriter.Preview(report.Invoice);
        Assert.Equal(["Lines[0].AdditionalObjects[0].Identifier", "Lines[0].AdditionalObjects[0].TypeCode"],
            preview.Findings.Where(f => f.Effect == ExportEffect.UnsupportedByProfile).Select(f => f.Field.Path));
    }

    [Fact]
    public void Cii_quotations_advice_dates_and_a_repeated_tender_are_reported()
    {
        XNamespace qdt = CiiNamespaces.Qdt;
        var xml = WithReferences(cii: true, "380");
        XElement Quotation() => new(s_ram + "QuotationReferencedDocument", new XElement(s_ram + "IssuerAssignedID", "Q-1"), new XElement(s_ram + "LineID", "7"));
        xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Elements(s_ram + "AdditionalReferencedDocument").First()
            .AddBeforeSelf(Quotation(), CiiDocument("OLD-LOT", "50", null));
        xml.Descendants(s_ram + "SpecifiedLineTradeAgreement").Single().AddFirst(Quotation());
        xml.Descendants(s_ram + "DespatchAdviceReferencedDocument").Single().Add(
            new XElement(s_ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString", new XAttribute("format", "102"), "20261101")));
        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal("LOT", report.Invoice.TenderOrLotReference);
        Assert.Equal(
            [
                (ImportEffect.Omitted, "Lines[0]", "/SpecifiedLineTradeAgreement[1]/QuotationReferencedDocument[1]/IssuerAssignedID[1]"),
                (ImportEffect.Omitted, "Lines[0]", "/SpecifiedLineTradeAgreement[1]/QuotationReferencedDocument[1]/LineID[1]"),
                (ImportEffect.Omitted, null, "/ApplicableHeaderTradeAgreement[1]/QuotationReferencedDocument[1]/IssuerAssignedID[1]"),
                (ImportEffect.Omitted, null, "/ApplicableHeaderTradeAgreement[1]/QuotationReferencedDocument[1]/LineID[1]"),
                (ImportEffect.Collapsed, "TenderOrLotReference", "/ApplicableHeaderTradeAgreement[1]/AdditionalReferencedDocument[1]/IssuerAssignedID[1]"),
                (ImportEffect.Omitted, "DespatchAdviceReference", "/ApplicableHeaderTradeDelivery[1]/DespatchAdviceReferencedDocument[1]/FormattedIssueDateTime[1]"),
            ],
            report.Findings.Select(f => (f.Effect, f.Field?.Path, string.Concat(f.SourcePath.Split('/').TakeLast(3).Select(p => "/" + p)))));

        // An empty date loses nothing, although its value has another namespace than the reference.
        foreach (var quotation in xml.Descendants(s_ram + "QuotationReferencedDocument"))
        {
            quotation.ReplaceNodes(new XElement(s_ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString")));
        }

        report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.DoesNotContain(report.Findings, f => f.SourcePath.Contains("Quotation", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Ubl_repeated_references_and_dropped_details_are_reported(string type)
    {
        var xml = WithReferences(cii: false, type);
        foreach (var name in new[] { "DespatchDocumentReference", "ReceiptDocumentReference", "OriginatorDocumentReference" })
        {
            var reference = xml.Element(s_cac + name)!;
            reference.AddAfterSelf(new XElement(reference.Name, new XElement(s_cbc + "ID", "LATER")));
        }

        // Type code 50 is read as the project. The first project in the document wins.
        var documents = xml.Elements(s_cac + "AdditionalDocumentReference").ToArray();
        documents[0].AddBeforeSelf(new XElement(s_cac + "AdditionalDocumentReference",
            new XElement(s_cbc + "ID", new XAttribute("schemeID", "X"), "P-0"), new XElement(s_cbc + "DocumentTypeCode", "50"), new XElement(s_cbc + "DocumentDescription", "hidden")));
        documents[0].Element(s_cbc + "ID")!.AddAfterSelf(new XElement(s_cbc + "IssueDate", "2026-01-01"), new XElement(s_cbc + "DocumentTypeCode", "220"));
        documents[0].Element(s_cbc + "DocumentDescription")!.AddAfterSelf(new XElement(s_cbc + "DocumentDescription", "Second"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("P-0", report.Invoice.Project!.Id);
        Assert.Equal("Timesheet", report.Invoice.SupportingDocuments[0].Description);
        var findings = report.Findings.Select(f => (f.Effect, f.Field?.Term, f.Field?.Path)).ToArray();
        Assert.Contains((ImportEffect.Collapsed, "BT-16", "DespatchAdviceReference"), findings);
        Assert.Contains((ImportEffect.Collapsed, "BT-15", "ReceivingAdviceReference"), findings);
        Assert.Contains((ImportEffect.Collapsed, "BT-17", "TenderOrLotReference"), findings);
        Assert.Contains((ImportEffect.Collapsed, "BT-11", "Project.Id"), findings);
        Assert.Contains((ImportEffect.Omitted, "BG-24", "SupportingDocuments[0]"), findings);
        Assert.Contains((ImportEffect.Collapsed, "BT-123", "SupportingDocuments[0].Description"), findings);
        Assert.Equal(2, findings.Count(f => f is (ImportEffect.Omitted, "BT-11", "Project.Id")));
        var unknown = Assert.Single(report.Findings, f => f.Effect == ImportEffect.Unassessed);
        Assert.EndsWith("/AdditionalDocumentReference[2]/IssueDate[1]", unknown.SourcePath, StringComparison.Ordinal);
        Assert.Equal(9, findings.Length);
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_empty_file_is_an_export_effect_and_a_trimmed_media_type_an_import_effect(bool cii)
    {
        var xml = WithReferences(cii, "380");
        var file = xml.Descendants().Single(e => e.Name.LocalName is "AttachmentBinaryObject" or "EmbeddedDocumentBinaryObject");
        file.Value = " YTti ";
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        file.Value = string.Empty;
        var empty = ReadBoth(Bytes(xml));
        Assert.Empty(empty.Findings);
        Assert.True(empty.Invoice.SupportingDocuments[0].Attachment!.Content.IsEmpty);
        var conversion = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        Assert.Empty(conversion.Import!.Findings);
        Assert.Contains(conversion.Export!.Findings, f => f.Field.Term == "BT-125");

        file.SetAttributeValue("mimeCode", " text/csv ");
        file.SetAttributeValue("format", "x");
        var findings = ReadBoth(Bytes(xml)).Findings;
        Assert.Equal([(ImportEffect.Changed, "SupportingDocuments[0].Attachment.MimeCode"), (ImportEffect.Unassessed, "SupportingDocuments[0].Attachment.Content")],
            findings.Select(f => (f.Effect, f.Field?.Path)));
    }

    [Fact]
    public void Blank_references_and_repeated_blank_details_are_not_losses()
    {
        var xml = WithReferences(cii: true, "380");
        var document = xml.Descendants(s_ram + "AdditionalReferencedDocument").Single(d => d.Element(s_ram + "Name") is not null);
        var name = document.Element(s_ram + "Name")!;
        name.AddBeforeSelf(new XElement(s_ram + "Name", " "));
        var settlement = xml.Descendants(s_ram + "SpecifiedLineTradeSettlement").Single();
        settlement.Elements(s_ram + "AdditionalReferencedDocument").Remove();
        settlement.Add(new XElement(s_ram + "AdditionalReferencedDocument", new XElement(s_ram + "IssuerAssignedID")));
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);

        // A scheme alone still becomes the object identifier of the line.
        var scheme = new XElement(s_ram + "ReferenceTypeCode", "AAB");
        settlement.Element(s_ram + "AdditionalReferencedDocument")!.Add(scheme);
        Assert.Equal((ImportEffect.Changed, "BT-128"), ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.Field?.Term)).Single());
        scheme.Remove();

        name.AddAfterSelf(new XElement(s_ram + "Name", " "));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal((ImportEffect.Omitted, "BT-123"), (finding.Effect, finding.Field?.Term));
        Assert.EndsWith("/Name[2]", finding.SourcePath, StringComparison.Ordinal);

        var ubl = Bytes(WithReferences(cii: false, "380"));
        var text = System.Text.Encoding.UTF8.GetString(ubl);
        var line = Parse(ubl).Descendants(s_cac + "InvoiceLine").Single().Element(s_cac + "DocumentReference")!;
        var end = text.IndexOf("</cac:DocumentReference>", StringComparison.Ordinal);
        Assert.True(line is not null && end > 0);
        text = text.Insert(end, $"<cac:Attachment xmlns:cac=\"{s_cac}\"><cac:ExternalReference xmlns:cac=\"{s_cac}\"><cbc:URI/></cac:ExternalReference></cac:Attachment>");
        Assert.Empty(ReadBoth(System.Text.Encoding.UTF8.GetBytes(text)).Findings);
    }

    [Theory]
    [InlineData(true, "IssuerAssignedID", "BT-122")]
    [InlineData(true, "URIID", "BT-124")]
    [InlineData(false, "ID", "BT-122")]
    [InlineData(false, "URI", "BT-124")]
    public void A_blank_repetition_in_a_supporting_document_is_only_a_loss_if_it_comes_last(bool cii, string name, string term)
    {
        var xml = WithReferences(cii, "380");
        var value = xml.Descendants().Last(e => e.Name.LocalName == name
            && e.Ancestors().Any(a => a.Parent == (cii ? xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single() : xml)
                && a.Name.LocalName is "AdditionalReferencedDocument" or "AdditionalDocumentReference" && a.Value.Contains("LINK", StringComparison.Ordinal)));
        var blank = new XElement(value.Name, " ");
        value.AddBeforeSelf(blank);
        Assert.Empty(ReadBoth(Bytes(xml)).Findings);
        blank.Remove();
        value.AddAfterSelf(blank);
        Assert.Equal([(ImportEffect.Omitted, term)], ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.Field?.Term)));
    }

    [Fact]
    public void An_empty_payment_term_is_not_mistaken_for_a_later_term_without_a_description()
    {
        var model = TestInvoices.Extended();
        var xml = Parse(CiiWriter.ToBytes(model));
        foreach (var terms in xml.Descendants(s_ram + "SpecifiedTradePaymentTerms").ToArray())
        {
            terms.Remove();
        }

        XElement Due() => new(s_ram + "DueDateDateTime", new XElement(XName.Get("DateTimeString", CiiNamespaces.Udt), new XAttribute("format", "102"), "20261231"));
        xml.Descendants(s_ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single().AddBeforeSelf(
            new XElement(s_ram + "SpecifiedTradePaymentTerms", new XElement(s_ram + "Description"), Due()),
            new XElement(s_ram + "SpecifiedTradePaymentTerms", Due(),
                new XElement(s_ram + "ApplicableTradePaymentDiscountTerms", new XElement(s_ram + "CalculationPercent", "2"))));

        var report = ReadBoth(Bytes(xml));
        Assert.DoesNotContain(report.Findings, f => f.SourcePath.Contains("/SpecifiedTradePaymentTerms[1]/", StringComparison.Ordinal));
    }

    private static XElement CiiDocument(string? id, string type, string? scheme) => new(s_ram + "AdditionalReferencedDocument",
        id is null ? null : new XElement(s_ram + "IssuerAssignedID", id),
        new XElement(s_ram + "TypeCode", type),
        scheme is null ? null : new XElement(s_ram + "ReferenceTypeCode", scheme));

    private static XElement WithReferences(bool cii, string type)
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        model = model with
        {
            SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier,
            TypeCode = type,
            Project = new ProjectReference { Id = "P-1" },
            TenderOrLotReference = "LOT",
            DespatchAdviceReference = "DESPATCH",
            ReceivingAdviceReference = "RECEIPT",
            ContractReference = "CONTRACT",
            InvoicedObjectIdentifier = new Identifier("METER", "AAB"),
            SupportingDocuments =
            [
                new SupportingDocument { Reference = "HOURS", Description = "Timesheet", Attachment = s_file },
                new SupportingDocument { Reference = "LINK", ExternalLocation = "https://example.com/plan" },
            ],
            Lines = [model.Lines[0] with { ObjectIdentifier = new Identifier("METER", "AAB") }],
        };
        return Parse(cii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
    }
}
