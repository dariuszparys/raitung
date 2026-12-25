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

        CiiObjects(objects, invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18");
        Supporting(supporting, SupportingFields);

        foreach (var name in new[] { "QuotationReferencedDocument", "DemandForecastReferencedDocument", "PromotionalDealReferencedDocument",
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
                DiscardedRole(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            }
        }

        CiiObjects(objects, line.ObjectIdentifier, field.Path, "BT-128");
        foreach (var name in new[] { "SellerOrderReferencedDocument", "QuotationReferencedDocument", "ContractReferencedDocument",
            "DemandForecastReferencedDocument", "PromotionalDealReferencedDocument", "RequisitionerReferencedDocument",
            "AdditionalReferencedDocument", "UltimateCustomerOrderReferencedDocument" })
        {
            DroppedReferences(agreement, name);
        }
    }

    private void CiiObjects(List<XElement> documents, Identifier? kept, string path, string term)
    {
        var field = new InvoiceField(path, term);
        var keptValue = NullIfBlank(kept?.Value);
        var keptScheme = NullIfBlank(kept?.SchemeId);
        foreach (var document in documents)
        {
            Group(document, field);
            Dropped(document, field, "URIID", "LineID", "Name", "AttachmentBinaryObject", "FormattedIssueDateTime");
            if (document == documents[^1])
            {
                Role(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field, expected: (keptValue ?? keptScheme) is not null);
                Value(document, s_ram + "IssuerAssignedID", kept?.Value, path + ".Value", term);
                Value(document, s_ram + "ReferenceTypeCode", kept?.SchemeId, path + ".SchemeId", term);
            }
            else
            {
                Discarded([.. document.Elements(s_ram + "IssuerAssignedID")], keptValue, new(path + ".Value", term));
                DiscardedRole(document, s_ram + "TypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
                Discarded([.. document.Elements(s_ram + "ReferenceTypeCode")], keptScheme, new(path + ".SchemeId", term));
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
            var id = LastValue(reference.Elements(s_cbc + "ID"), value.Reference, new(path + ".Reference", "BT-122"));
            Attribute(id, "schemeID", null, new(path + ".Reference", "BT-122"));
            Value(reference, s_cbc + "DocumentDescription", value.Description, path + ".Description", "BT-123", first: true);
            var attachments = Groups(reference, "Attachment");
            Attached(attachments.Elements(s_cbc + "EmbeddedDocumentBinaryObject"), value.Attachment, path);
            var external = attachments.SelectMany(a => Groups(a, "ExternalReference"));
            LastValue(external.Elements(s_cbc + "URI"), value.ExternalLocation, new(path + ".ExternalLocation", "BT-124"));
        });
    }

    // The reader takes the first ID of the line's document references and never looks at the type code.
    private void UblLineReferences(XElement element, InvoiceLineBase line, string path)
    {
        var field = new InvoiceField(path + ".ObjectIdentifier", "BT-128");
        var references = element.Elements(s_cac + "DocumentReference").ToArray();
        var kept = references.Elements(s_cbc + "ID").FirstOrDefault(id => !string.IsNullOrWhiteSpace(id.Value))?.Parent;
        foreach (var reference in references)
        {
            UblWithoutDocument(reference, field);
            if (reference == kept)
            {
                Role(reference, s_cbc + "DocumentTypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field, expected: true);
            }
            else
            {
                DiscardedRole(reference, s_cbc + "DocumentTypeCode", ReferencedDocumentTypeCodes.InvoicedObject, field);
            }
        }

        UblObject(references.Elements(s_cbc + "ID"), line.ObjectIdentifier, field.Path, "BT-128");
    }

    private void UblObject(IEnumerable<XElement> ids, Identifier? kept, string path, string term)
    {
        var sources = ids.ToArray();
        var scheme = new InvoiceField(path + ".SchemeId", term);
        foreach (var attribute in sources.Attributes("schemeID"))
        {
            _assessed[attribute] = new(scheme, string.IsNullOrWhiteSpace(attribute.Value) ? null : kept?.SchemeId is null ? ImportEffect.Omitted : ImportEffect.Collapsed);
        }

        var source = Values(sources, kept?.Value, new(path + ".Value", term), first: true);
        Attribute(source, "schemeID", kept?.SchemeId, scheme);
    }

    // The reader takes only the ID of such a reference, so a description or file on it is lost.
    private void UblWithoutDocument(XElement reference, InvoiceField field)
    {
        Group(reference, field);
        Discarded([.. reference.Elements(s_cbc + "DocumentDescription")], null, field);
        foreach (var attachment in reference.Elements(s_cac + "Attachment"))
        {
            var blank = attachment.DescendantsAndSelf().All(e => e.HasElements ? !e.Attributes().Any(a => !a.IsNamespaceDeclaration) : IsBlank(e));
            _assessed[attachment] = new(field, blank ? null : ImportEffect.Omitted);
            foreach (var part in blank ? attachment.Descendants() : [])
            {
                _assessed[part] = new(field);
            }
        }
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
            var known = string.IsNullOrWhiteSpace(code.Value) || code.Value.Trim() == role;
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
        XElement[] sources = [.. elements];
        Discarded([.. sources.SkipLast(1)], NullIfBlank(value), field);
        return Values(sources.TakeLast(1), value, field);
    }

    // The CII reader keeps an empty ID as an empty string. It does not represent the values that it displaced.
    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool IsBlank(XElement element) =>
        !element.HasElements && string.IsNullOrWhiteSpace(element.Value) && !element.Attributes().Any(a => !a.IsNamespaceDeclaration);

    private static XElement? Last(XElement parent, XName name) => parent.Elements(name).LastOrDefault();
}
