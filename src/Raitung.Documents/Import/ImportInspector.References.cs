using System.Xml.Linq;
using Raitung.CodeLists;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly InvoiceField s_tender = new("TenderOrLotReference", "BT-17");
    private static readonly InvoiceField s_project = new("Project.Id", "BT-11");

    private static readonly string[] s_referenceFields =
        ["IssuerAssignedID", "URIID", "LineID", "Name", "AttachmentBinaryObject", "ReferenceTypeCode", "FormattedIssueDateTime"];

    // The reader decides the role of a document by its last type code: 50 is the tender or lot, 130 with an ID the
    // invoiced object, anything else a supporting document. For the first two it keeps the last document.
    private void CiiReferences(XElement? agreement)
    {
        List<XElement> tenders = [];
        List<XElement> objects = [];
        List<XElement> supporting = [];
        foreach (var document in agreement?.Elements(s_ram + "AdditionalReferencedDocument") ?? [])
        {
            var type = Last(document, s_ram + "TypeCode")?.Value.Trim();
            var id = Last(document, s_ram + "IssuerAssignedID")?.Value.Trim();
            (type == ReferencedDocumentTypeCodes.TenderOrLot ? tenders
                : SupportingDocumentReader.IsSupporting(type, id, cii: true) ? supporting : objects).Add(document);
        }

        foreach (var tender in tenders)
        {
            Group(tender, s_tender);
            Role(tender, s_ram + "TypeCode", ReferencedDocumentTypeCodes.TenderOrLot, s_tender);
            Dropped(tender, s_tender, "URIID", "LineID", "Name", "AttachmentBinaryObject", "ReferenceTypeCode", "FormattedIssueDateTime");
            if (tender == tenders[^1])
            {
                Value(tender, s_ram + "IssuerAssignedID", invoice.TenderOrLotReference, s_tender.Path, s_tender.Term);
            }
            else
            {
                Discarded([.. tender.Elements(s_ram + "IssuerAssignedID")], NullIfBlank(invoice.TenderOrLotReference), s_tender);
            }
        }

        CiiObjects(objects, invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18", ReferencedDocumentTypeCodes.InvoicedObject,
            [.. invoice.AdditionalInvoicedObjectIdentifiers.Select((id, i) =>
                (id, At("AdditionalInvoicedObjectIdentifiers", i), ReferencedDocumentTypeCodes.InvoicedObject))]);
        Supporting(supporting, SupportingFields);
        CiiQuotation(agreement, invoice.Quotation is not { } quotation ? null
            : new() { Id = quotation.Id, IssueDate = quotation.IssueDate }, "Quotation", "BG-X-61", ["BT-X-403", null, "BT-X-404"]);

        foreach (var name in new[] { "DemandForecastReferencedDocument", "PromotionalDealReferencedDocument",
            "RequisitionerReferencedDocument", "UltimateCustomerOrderReferencedDocument" })
        {
            DroppedReferences(agreement, name);
        }

        void SupportingFields(XElement document, SupportingDocument value, string path)
        {
            LastValue(document.Elements(s_ram + "IssuerAssignedID"), value.Reference, new(path + ".Reference", "BT-122"));
            LastValue(document.Elements(s_ram + "Name"), value.Description, new(path + ".Description", "BT-123"));
            LastValue(document.Elements(s_ram + "URIID"), value.ExternalLocation, new(path + ".ExternalLocation", "BT-124"));
            Attached(document.Elements(s_ram + "AttachmentBinaryObject"), value.Attachment, path);
            Dropped(document, new(path, "BG-24"), "LineID", "ReferenceTypeCode", "FormattedIssueDateTime");
        }
    }

    // Without a quotation in the model, the whole reference is lost.
    private void CiiQuotation(XElement? agreement, LineQuotationReference? quotation, string path, string group, string?[] terms)
    {
        const string name = "QuotationReferencedDocument";
        if (quotation is null)
        {
            DroppedReferences(agreement, name);
            return;
        }

        var field = new InvoiceField(path, group);
        var document = One(agreement, s_ram + name, field);
        if (document is null)
        {
            return;
        }

        Value(document, s_ram + "IssuerAssignedID", quotation.Id, path + ".Id", terms[0]);
        FormattedDate(document, "FormattedIssueDateTime", quotation.IssueDate, path + ".IssueDate", terms[2]!);
        if (terms[1] is { } line)
        {
            Value(document, s_ram + "LineID", quotation.LineId, path + ".LineId", line);
        }
        else
        {
            Dropped(document, field, "LineID");
        }

        Dropped(document, field, "URIID", "TypeCode", "Name", "AttachmentBinaryObject", "ReferenceTypeCode");
    }

    // The reader keeps every referenced document with an ID on a line. The last one is the line object.
    private void CiiLineReferences(XElement? agreement, XElement? settlement, InvoiceLine line, string path)
    {
        var field = new InvoiceField(path + ".ObjectIdentifier", "BT-128");
        List<XElement> objects = [];
        foreach (var document in settlement?.Elements(s_ram + "AdditionalReferencedDocument") ?? [])
        {
            if (document.Element(s_ram + "IssuerAssignedID") is not null)
            {
                objects.Add(document);
            }
            else
            {
                Group(document, field);
                Dropped(document, field, s_referenceFields);
                DiscardedRole(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            }
        }

        CiiObjects(objects, line.ObjectIdentifier, field.Path, "BT-128", line.ObjectTypeCode,
            [.. line.AdditionalObjects.Select((o, i) => (o.Identifier, At(path + ".AdditionalObjects", i) + ".Identifier", o.TypeCode))]);
        CiiQuotation(agreement, line.Quotation, path + ".Quotation", "BG-X-47", ["BT-X-310", "BT-X-311", "BT-X-312"]);
        foreach (var name in new[] { "SellerOrderReferencedDocument", "ContractReferencedDocument",
            "DemandForecastReferencedDocument", "PromotionalDealReferencedDocument", "RequisitionerReferencedDocument",
            "AdditionalReferencedDocument", "UltimateCustomerOrderReferencedDocument" })
        {
            DroppedReferences(agreement, name);
        }
    }

    private void CiiObjects(List<XElement> documents, Identifier? single, string path, string term, string role,
        (Identifier Id, string Path, string Role)[] others)
    {
        var next = 0;
        var last = documents.FindLast(Filled) ?? documents.LastOrDefault();
        foreach (var document in documents)
        {
            if (document == last)
            {
                Kept(document, single, path, role);
            }
            else if (Filled(document) && next < others.Length)
            {
                var other = others[next++];
                Kept(document, other.Id, other.Path, other.Role);
            }
            else
            {
                // A reference with a blank ID refers to nothing, but it may have a scheme or another part.
                var field = new InvoiceField(path, term);
                Group(document, field);
                Dropped(document, field, s_referenceFields);
                DiscardedRole(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            }
        }

        static bool Filled(XElement document) => !string.IsNullOrWhiteSpace(Last(document, s_ram + "IssuerAssignedID")?.Value);

        void Kept(XElement document, Identifier? id, string path, string role)
        {
            var field = new InvoiceField(path, term);
            Group(document, field);
            Dropped(document, field, "URIID", "LineID", "Name", "AttachmentBinaryObject", "FormattedIssueDateTime");
            Role(document, s_ram + "TypeCode", role, field, expected: (NullIfBlank(id?.Value) ?? NullIfBlank(id?.SchemeId)) is not null);
            Value(document, s_ram + "IssuerAssignedID", id?.Value, path + ".Value", term);
            Value(document, s_ram + "ReferenceTypeCode", id?.SchemeId, path + ".SchemeId", term);
        }
    }

    private void UblReferences(XElement root)
    {
        FirstValue(root, "DespatchDocumentReference", "ID", invoice.DespatchAdviceReference, new("DespatchAdviceReference", "BT-16"));
        FirstValue(root, "ReceiptDocumentReference", "ID", invoice.ReceivingAdviceReference, new("ReceivingAdviceReference", "BT-15"));
        FirstValue(root, "OriginatorDocumentReference", "ID", invoice.TenderOrLotReference, s_tender);
        FirstValue(root, "ContractDocumentReference", "ID", invoice.ContractReference, new("ContractReference", "BT-12"));

        // The project is the first ID of a project reference or of an additional document with type code 50, which a
        // credit note uses because it has no project reference.
        List<XElement> projects = [];
        List<XElement> objects = [];
        List<XElement> supporting = [];
        foreach (var reference in root.Elements())
        {
            if (reference.Name == s_cac + "ProjectReference")
            {
                Group(reference, s_project);
                projects.AddRange(reference.Elements(s_cbc + "ID"));
            }
            else if (reference.Name == s_cac + "AdditionalDocumentReference")
            {
                var type = Last(reference, s_cbc + "DocumentTypeCode")?.Value.Trim();
                var id = Last(reference, s_cbc + "ID");
                if (type == ReferencedDocumentTypeCodes.TenderOrLot)
                {
                    Role(reference, s_cbc + "DocumentTypeCode", type, s_project);
                    UblWithoutDocument(reference, s_project);
                    Attribute(id, "schemeID", null, s_project);
                    projects.AddRange(id is null ? [] : [id]);
                }
                else if (type == ReferencedDocumentTypeCodes.InvoicedObject)
                {
                    // Without an ID it says nothing new, and the first with one is the single object.
                    var earlier = objects.Count(o => !string.IsNullOrWhiteSpace(o.Value));
                    var further = earlier > 0 && !string.IsNullOrWhiteSpace(id?.Value);
                    var field = new InvoiceField(further ? At("AdditionalInvoicedObjectIdentifiers", earlier - 1) : "InvoicedObjectIdentifier", "BT-18");
                    Role(reference, s_cbc + "DocumentTypeCode", type, field);
                    UblWithoutDocument(reference, field);
                    objects.AddRange(id is null ? [] : [id]);
                }
                else
                {
                    supporting.Add(reference);
                }
            }
        }

        Values(projects, invoice.Project?.Id, s_project, first: true);
        UblObjects(objects, invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18",
            [.. invoice.AdditionalInvoicedObjectIdentifiers.Select((id, i) => (id, At("AdditionalInvoicedObjectIdentifiers", i)))]);
        Supporting(supporting, (reference, value, path) =>
        {
            var id = LastValue(reference.Elements(s_cbc + "ID"), value.Reference, new(path + ".Reference", "BT-122"));
            Attribute(id, "schemeID", null, new(path + ".Reference", "BT-122"));
            Value(reference, s_cbc + "DocumentDescription", value.Description, path + ".Description", "BT-123", first: true);
            var attachments = Groups(reference, "Attachment");
            Attached(attachments.Elements(s_cbc + "EmbeddedDocumentBinaryObject"), value.Attachment, path);
            var external = attachments.SelectMany(a => Groups(a, "ExternalReference"));
            LastValue(external.Elements(s_cbc + "URI"), value.ExternalLocation, new(path + ".ExternalLocation", "BT-124"));
        });
    }

    // Blank IDs come from references that the reader ignores. The others are in the order of the model.
    private void UblObjects(IEnumerable<XElement> ids, Identifier? single, string path, string term, (Identifier Id, string Path)[] others)
    {
        XElement[] sources = [.. ids];
        XElement[] filled = [.. sources.Where(id => !string.IsNullOrWhiteSpace(id.Value))];
        FirstIdentifier(sources.Except(filled.Skip(1)), single, path, term);
        for (var i = 1; i < filled.Length && i <= others.Length; i++)
        {
            FirstIdentifier([filled[i]], others[i - 1].Id, others[i - 1].Path, term);
        }
    }

    // The reader takes the first ID of each document reference of a line, with its type code.
    private void UblLineReferences(XElement element, InvoiceLineBase line, string path)
    {
        var field = new InvoiceField(path + ".ObjectIdentifier", "BT-128");
        var references = element.Elements(s_cac + "DocumentReference").ToArray();
        List<XElement> ids = [];
        var kept = 0;
        foreach (var reference in references)
        {
            XElement[] own = [.. reference.Elements(s_cbc + "ID")];
            var id = own.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id.Value));
            if (id is null)
            {
                UblWithoutDocument(reference, field);
                DiscardedRole(reference, s_cbc + "DocumentTypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
                ids.AddRange(own);
                continue;
            }

            var other = kept++ == 0 ? null : line.AdditionalObjects[kept - 2];
            var place = other is null ? field : new InvoiceField(At(path + ".AdditionalObjects", kept - 2) + ".Identifier", "BT-128");
            UblWithoutDocument(reference, place);
            Role(reference, s_cbc + "DocumentTypeCode", other?.TypeCode ?? line.ObjectTypeCode, place, expected: true);
            Discarded([.. own.Where(o => o != id)], id, new(place.Path + ".Value", "BT-128"));
            ids.Add(id);
        }

        UblObjects(ids, line.ObjectIdentifier, field.Path, "BT-128",
            [.. line.AdditionalObjects.Select((o, i) => (o.Identifier, At(path + ".AdditionalObjects", i) + ".Identifier"))]);
    }

    // The reader takes only the ID of such a reference, so a description or file on it is lost.
    private void UblWithoutDocument(XElement reference, InvoiceField field)
    {
        Group(reference, field);
        Discarded([.. reference.Elements(s_cbc + "DocumentDescription")], null, field);
        Discarded([.. reference.Elements(s_cac + "Attachment")], null, field);
    }

    private void Supporting(List<XElement> sources, Action<XElement, SupportingDocument, string> inspect) =>
        Repeated(sources, invoice.SupportingDocuments, "SupportingDocuments", "BG-24", (source, document, path) =>
        {
            var group = new InvoiceField(path, "BG-24");
            if (syntax == InvoiceXmlSyntax.Cii)
            {
                Role(source, s_ram + "TypeCode", ReferencedDocumentTypeCodes.SupportingDocument, group);
            }
            else
            {
                // UBL gives a supporting document no code, so any other code is gone rather than replaced.
                DiscardedRole(source, s_cbc + "DocumentTypeCode", ReferencedDocumentTypeCodes.SupportingDocument, group);
            }

            inspect(source, document, path);
        });

    private void Attached(IEnumerable<XElement> elements, Attachment? attachment, string path)
    {
        var source = Select(elements, new(path + ".Attachment", "BT-125"), first: false);
        if (source is null)
        {
            return;
        }

        var content = new InvoiceField(path + ".Attachment.Content", "BT-125");
        var same = attachment is not null && Convert.FromBase64String(source.Value).AsSpan().SequenceEqual(attachment.Content.Span);
        _assessed[source] = new(content, same ? null : attachment is null ? ImportEffect.Omitted : ImportEffect.Changed);
        Attribute(source, "mimeCode", attachment?.MimeCode, new(path + ".Attachment.MimeCode", "BT-125"));
        Attribute(source, "filename", attachment?.FileName, new(path + ".Attachment.FileName", "BT-125"));
    }

    // The model has no type code. A document that arrives with another one takes the role of the property it is read into.
    // Where a code is expected, the reference itself is reported if it has none, because a rewrite adds the code.
    private void Role(XElement reference, XName name, string role, InvoiceField field, bool expected = false)
    {
        var codes = reference.Elements(name).ToArray();
        if (codes.All(code => string.IsNullOrWhiteSpace(code.Value)))
        {
            foreach (var code in codes)
            {
                _assessed[code] = new(field);
            }

            if (expected)
            {
                _assessed[reference] = new(field, ImportEffect.Changed, Group: true);
            }

            return;
        }

        // The readers trim the code before they compare it.
        Values(codes, codes[^1].Value.Trim() == role ? codes[^1].Value : role, field);
    }

    // A type code that nothing replaces. It is a loss only if it differs from the role that the finding's field implies.
    private void DiscardedRole(XElement reference, XName name, string role, InvoiceField field)
    {
        foreach (var code in reference.Elements(name))
        {
            var known = string.IsNullOrWhiteSpace(code.Value) || string.Equals(code.Value.Trim(), role, StringComparison.OrdinalIgnoreCase);
            _assessed[code] = new(field, known ? null : ImportEffect.Omitted);
        }
    }

    private void DroppedReferences(XElement? parent, string name)
    {
        foreach (var reference in parent?.Elements(s_ram + name) ?? [])
        {
            Group(reference);
            Dropped(reference, null, [.. s_referenceFields, "TypeCode"]);
        }
    }

    private void Dropped(XElement reference, InvoiceField? field, params string[] names)
    {
        foreach (var name in names)
        {
            Discarded([.. reference.Elements(s_ram + name)], null, field);
        }
    }

    private XElement[] Groups(XElement? parent, string name)
    {
        XElement[] groups = [.. parent?.Elements(s_cac + name) ?? []];
        foreach (var group in groups)
        {
            Group(group);
        }

        return groups;
    }

    // The reader keeps the last value even if it is blank. A blank value neither is a loss nor represents a displaced one.
    private XElement? LastValue(IEnumerable<XElement> elements, string? value, InvoiceField field)
    {
        var source = LastOf(elements, NullIfBlank(value), field);
        return source is null ? null : Values([source], value, field);
    }

    private XElement? LastOf(IEnumerable<XElement> elements, object? kept, InvoiceField field)
    {
        XElement[] sources = [.. elements];
        Discarded([.. sources.SkipLast(1)], kept, field);
        return sources.LastOrDefault();
    }

    // The CII reader keeps an empty ID as an empty string. It does not represent the values that it displaced.
    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    // A language, format or currency says nothing without a value. A name, scheme or unit does.
    private static bool IsBlank(XElement element) =>
        string.IsNullOrWhiteSpace(element.Value) && element.DescendantsAndSelf().Attributes().All(a => a.IsNamespaceDeclaration
            || (IsQualifier(a) && (string.IsNullOrWhiteSpace(a.Value) || a.Name.LocalName is "languageID" or "languageLocaleID" or "format" or "currencyID")));

    private static XElement? Last(XElement parent, XName name) => parent.Elements(name).LastOrDefault();
}
