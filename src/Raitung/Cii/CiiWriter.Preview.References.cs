using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private bool RestrictsObjects => _profile is not null && _profile != InvoiceProfiles.Extended;

        private void Objects()
        {
            var others = invoice.AdditionalInvoicedObjectIdentifiers;
            for (var i = 0; i < others.Count; i++)
            {
                AdditionalObject(others[i], At("AdditionalInvoicedObjectIdentifiers", i), "BT-18");
            }

            if (!Populated(invoice.InvoicedObjectIdentifier))
            {
                Promoted([.. others], "AdditionalInvoicedObjectIdentifiers", "InvoicedObjectIdentifier", "BT-18");
            }

            if (invoice.Quotation is { } quotation)
            {
                const string path = "Quotation";
                Extended(quotation, path, "BG-X-61");
                Trimmed(quotation.Id, path, path, ".Id", "BT-X-403");
            }
        }

        private void Objects(InvoiceLine line, string path)
        {
            if (line.ObjectIdentifier is not null)
            {
                Role(line.ObjectTypeCode, path + ".ObjectTypeCode");
            }
            else if (line.ObjectTypeCode != ReferencedDocumentTypeCodes.InvoicedObject)
            {
                Omit(path + ".ObjectTypeCode", "BT-128", "The type code is omitted without an object identifier.");
            }

            for (var i = 0; i < line.AdditionalObjects.Count; i++)
            {
                var other = line.AdditionalObjects[i];
                var place = At(path + ".AdditionalObjects", i);
                AdditionalObject(other.Identifier, place + ".Identifier", "BT-128");
                if (Populated(other.Identifier))
                {
                    Role(other.TypeCode, place + ".TypeCode");
                }
            }

            if (!Populated(line.ObjectIdentifier))
            {
                Promoted([.. line.AdditionalObjects.Select(o => o.Identifier)], path + ".AdditionalObjects", path + ".ObjectIdentifier", "BT-128");
            }

            if (line.Quotation is { } quotation)
            {
                var place = path + ".Quotation";
                Extended(quotation, place, "BG-X-47");
                Trimmed(quotation.Id, place, place, ".Id", "BT-X-310");
                Trimmed(quotation.LineId, place, place, ".LineId", "BT-X-311");
            }
        }

        private void AdditionalObject(Identifier id, string path, string term)
        {
            Trimmed(id, path, path, term);
            if (RestrictsObjects && Populated(id))
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, term), "The selected CII profile defines one object reference here. The writer still writes this one."));
            }
        }

        private void Role(string code, string path)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                Normalize(path, "BT-128", path, "Reading takes a reference without a type code as an invoiced object (130).");
            }
            else if (code != code.Trim())
            {
                Normalize(path, "BT-128", path, "Reading trims the value.");
            }

            if (RestrictsObjects && !string.IsNullOrWhiteSpace(code) && code.Trim() != ReferencedDocumentTypeCodes.InvoicedObject)
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, "BT-128"), "The selected CII profile defines only the type code 130 here. The writer still writes this one."));
            }
        }

        // Without a single reference of its own, the last object is what the reader finds in its place.
        private void Promoted(List<Identifier> others, string path, string target, string term)
        {
            var last = others.FindLastIndex(id => Populated(id));
            if (last >= 0)
            {
                Normalize(At(path, last), term, target, "Reading takes the last object as the single reference.");
            }
        }
    }
}
