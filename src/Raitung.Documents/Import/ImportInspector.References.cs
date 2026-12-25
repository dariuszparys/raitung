using System.Xml.Linq;
using Raitung.CodeLists;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly InvoiceField s_tender = new("TenderOrLotReference", "BT-17");
    private static readonly InvoiceField s_project = new("Project.Id", "BT-11");

    private static readonly string[] s_referenceFields =
        ["IssuerAssignedID", "URIID", "LineID", "TypeCode", "Name", "AttachmentBinaryObject", "ReferenceTypeCode", "FormattedIssueDateTime"];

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
                Discarded([.. tender.Elements(s_ram + "IssuerAssignedID")], invoice.TenderOrLotReference, s_tender);
            }
        }

        CiiObjects(objects, invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18");
        Supporting(supporting, SupportingFields);

        foreach (var name in new[] { "QuotationReferencedDocument", "UltimateCustomerOrderReferencedDocument" })
        {
            DroppedReferences(agreement, name);
        }

        void SupportingFields(XElement document, SupportingDocument value, string path)
        {
            Value(document, s_ram + "IssuerAssignedID", value.Reference, path + ".Reference", "BT-122");
            Value(document, s_ram + "Name", value.Description, path + ".Description", "BT-123");
            Value(document, s_ram + "URIID", value.ExternalLocation, path + ".ExternalLocation", "BT-124");
            Attached(document.Elements(s_ram + "AttachmentBinaryObject"), value.Attachment, path);
            Dropped(document, new(path, "BG-24"), "LineID", "ReferenceTypeCode", "FormattedIssueDateTime");
        }
    }

    // The reader keeps the last referenced document with an ID on a line, whatever its type code.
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
            }
        }

        CiiObjects(objects, line.ObjectIdentifier, field.Path, "BT-128");
        foreach (var name in new[] { "SellerOrderReferencedDocument", "QuotationReferencedDocument", "ContractReferencedDocument",
            "AdditionalReferencedDocument", "UltimateCustomerOrderReferencedDocument" })
        {
            DroppedReferences(agreement, name);
        }
    }

    private void CiiObjects(List<XElement> documents, Identifier? kept, string path, string term)
    {
        var field = new InvoiceField(path, term);
        foreach (var document in documents)
        {
            Group(document, field);
            Role(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            Dropped(document, field, "URIID", "LineID", "Name", "AttachmentBinaryObject", "FormattedIssueDateTime");
            if (document == documents[^1])
            {
                Value(document, s_ram + "IssuerAssignedID", kept?.Value, path + ".Value", term);
                Value(document, s_ram + "ReferenceTypeCode", kept?.SchemeId, path + ".SchemeId", term);
            }
            else
            {
                Discarded([.. document.Elements(s_ram + "IssuerAssignedID")], kept, new(path + ".Value", term));
                Discarded([.. document.Elements(s_ram + "ReferenceTypeCode")], kept, new(path + ".SchemeId", term));
            }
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
                    var field = new InvoiceField("InvoicedObjectIdentifier", "BT-18");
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
        UblObject(objects, invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18");
        Supporting(supporting, (reference, value, path) =>
        {
            var id = Value(reference, s_cbc + "ID", value.Reference, path + ".Reference", "BT-122");
            Attribute(id, "schemeID", null, new(path + ".Reference", "BT-122"));
            Value(reference, s_cbc + "DocumentDescription", value.Description, path + ".Description", "BT-123", first: true);
            var attachments = Groups(reference, "Attachment");
            Attached(attachments.Elements(s_cbc + "EmbeddedDocumentBinaryObject"), value.Attachment, path);
            var external = attachments.SelectMany(a => Groups(a, "ExternalReference"));
            Values([.. external.Elements(s_cbc + "URI")], value.ExternalLocation, new(path + ".ExternalLocation", "BT-124"));
        });
    }

    // The reader takes the first ID of the line's document references and never looks at the type code.
    private void UblLineReferences(XElement element, InvoiceLineBase line, string path)
    {
        var field = new InvoiceField(path + ".ObjectIdentifier", "BT-128");
        var references = element.Elements(s_cac + "DocumentReference").ToArray();
        foreach (var reference in references)
        {
            Role(reference, s_cbc + "DocumentTypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            UblWithoutDocument(reference, field);
        }

        UblObject(references.Elements(s_cbc + "ID"), line.ObjectIdentifier, field.Path, "BT-128");
    }

    private void UblObject(IEnumerable<XElement> ids, Identifier? kept, string path, string term)
    {
        var sources = ids.ToArray();
        var scheme = new InvoiceField(path + ".SchemeId", term);
        foreach (var attribute in sources.Attributes("schemeID"))
        {
            _assessed[attribute] = new(scheme, ImportEffect.Collapsed);
        }

        var source = Values(sources, kept?.Value, new(path + ".Value", term), first: true);
        Attribute(source, "schemeID", kept?.SchemeId, scheme);
    }

    // The reader takes only the ID of such a reference, so a description or file on it is lost.
    private void UblWithoutDocument(XElement reference, InvoiceField field)
    {
        Group(reference, field);
        Omitted(reference, s_cbc + "DocumentDescription", field);
        Omitted(reference, s_cac + "Attachment", field);
    }

    private void Supporting(List<XElement> sources, Action<XElement, SupportingDocument, string> inspect) =>
        Repeated(sources, invoice.SupportingDocuments, "SupportingDocuments", "BG-24", (source, document, path) =>
        {
            Role(source, syntax == InvoiceXmlSyntax.Cii ? s_ram + "TypeCode" : s_cbc + "DocumentTypeCode",
                ReferencedDocumentTypeCodes.SupportingDocument, new(path, "BG-24"));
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
    private void Role(XElement reference, XName name, string role, InvoiceField field) =>
        Values(reference.Elements(name), role, field);

    private void DroppedReferences(XElement? parent, string name)
    {
        foreach (var reference in parent?.Elements(s_ram + name) ?? [])
        {
            Group(reference);
            Dropped(reference, null, s_referenceFields);
        }
    }

    private void Dropped(XElement reference, InvoiceField? field, params string[] names)
    {
        foreach (var name in names)
        {
            Omitted(reference, s_ram + name, field);
        }
    }

    private XElement[] Groups(XElement parent, string name)
    {
        var groups = parent.Elements(s_cac + name).ToArray();
        foreach (var group in groups)
        {
            Group(group);
        }

        return groups;
    }

    private static XElement? Last(XElement parent, XName name) => parent.Elements(name).LastOrDefault();
}
