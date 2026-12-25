using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly InvoiceField s_payee = new("Payee", "BG-10");
    private static readonly InvoiceField s_representative = new("TaxRepresentative", "BG-11");
    private static readonly InvoiceField s_delivery = new("Delivery", "BG-13");

    // The values that Factur-X and D16B allow in a CII party. Notes, files, contact persons and the registers behind a
    // legal or tax registration stay unassessed.
    private static readonly string[] s_partyParts =
        ["ID", "GlobalID", "Name", "RoleCode", "Description", "SpecifiedLegalOrganization", "DefinedTradeContact",
            "PostalTradeAddress", "URIUniversalCommunication", "SpecifiedTaxRegistration", "EndPointURIUniversalCommunication"];

    private static readonly string[] s_communicationParts = ["URIID", "ChannelCode", "CompleteNumber"];

    private static readonly Dictionary<string, string[]> s_partyGroups = new(StringComparer.Ordinal)
    {
        ["SpecifiedLegalOrganization"] = ["LegalClassificationCode", "Name", "ID", "TradingBusinessName", "PostalTradeAddress"],
        ["DefinedTradeContact"] = ["ID", "PersonName", "DepartmentName", "TypeCode", "JobTitle", "Responsibility", "PersonID",
            "TelephoneUniversalCommunication", "DirectTelephoneUniversalCommunication", "MobileTelephoneUniversalCommunication",
            "FaxUniversalCommunication", "EmailURIUniversalCommunication", "TelexUniversalCommunication",
            "VOIPUniversalCommunication", "InstantMessagingUniversalCommunication"],
        ["PostalTradeAddress"] = ["ID", "PostcodeCode", "PostOfficeBox", "BuildingName", "LineOne", "LineTwo", "LineThree", "LineFour",
            "LineFive", "StreetName", "CityName", "CitySubDivisionName", "CountryID", "CountryName", "CountrySubDivisionID",
            "CountrySubDivisionName", "AttentionOf", "CareOf", "BuildingNumber", "DepartmentName", "AdditionalStreetName"],
        ["URIUniversalCommunication"] = s_communicationParts,
        ["EndPointURIUniversalCommunication"] = s_communicationParts,
        ["TelephoneUniversalCommunication"] = s_communicationParts,
        ["DirectTelephoneUniversalCommunication"] = s_communicationParts,
        ["MobileTelephoneUniversalCommunication"] = s_communicationParts,
        ["FaxUniversalCommunication"] = s_communicationParts,
        ["EmailURIUniversalCommunication"] = s_communicationParts,
        ["TelexUniversalCommunication"] = s_communicationParts,
        ["VOIPUniversalCommunication"] = s_communicationParts,
        ["InstantMessagingUniversalCommunication"] = s_communicationParts,
        ["SpecifiedTaxRegistration"] = ["ID"],
    };

    private void CiiPayee(XElement? settlement)
    {
        var payee = One(settlement, s_ram + "PayeeTradeParty", s_payee);
        Value(payee, s_ram + "Name", invoice.Payee?.Name, "Payee.Name", "BT-59");
        FirstIdentifier(Identifiers(payee), invoice.Payee?.Identifier, "Payee.Identifier", "BT-60");
        IdentifierValue(One(payee, s_ram + "SpecifiedLegalOrganization"), s_ram + "ID", invoice.Payee?.LegalRegistrationIdentifier,
            "Payee.LegalRegistrationIdentifier", "BT-61");
        LostParts(payee, s_partyParts, s_payee);
    }

    private void CiiTaxRepresentative(XElement? agreement)
    {
        var party = One(agreement, s_ram + "SellerTaxRepresentativeTradeParty", s_representative);
        var representative = invoice.TaxRepresentative;
        Value(party, s_ram + "Name", representative?.Name, "TaxRepresentative.Name", "BT-62");
        var vat = new InvoiceField("TaxRepresentative.VatIdentifier", "BT-63");
        var ids = (party?.Elements(s_ram + "SpecifiedTaxRegistration") ?? []).Select(r => Last(r, s_ram + "ID")).OfType<XElement>()
            .Where(id => id.Attribute("schemeID")?.Value.Trim() == "VA");
        Attribute(LastValue(ids, representative?.VatIdentifier, vat), "schemeID", "VA", vat);
        Address(One(party, s_ram + "PostalTradeAddress"), representative?.Address, "TaxRepresentative.Address", 64, "BT-164");
        LostParts(party, s_partyParts, s_representative);
    }

    private void CiiShipTo(XElement? delivery)
    {
        var party = One(delivery, s_ram + "ShipToTradeParty", s_delivery);
        Value(party, s_ram + "Name", invoice.Delivery?.Name, "Delivery.Name", "BT-70");
        FirstIdentifier(Identifiers(party), invoice.Delivery?.LocationIdentifier, "Delivery.LocationIdentifier", "BT-71");
        Address(One(party, s_ram + "PostalTradeAddress"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        LostParts(party, s_partyParts, s_delivery);
    }

    // The model has no property for these parties, not even within a group such as Delivery. The source path tells their role.
    private void LostParties(XElement? parent, params string[] names)
    {
        foreach (var party in names.SelectMany(name => parent?.Elements(s_ram + name) ?? []))
        {
            _assessed[party] = new(null, Group: true, Unmapped: true);
            LostParts(party, s_partyParts, null);
        }
    }

    // Reports each known part that the caller has not bound to the model. One finding per value shows what is lost
    // even if the party kept its name or ID.
    private void LostParts(XElement? parent, string[] parts, InvoiceField? field)
    {
        foreach (var part in (parent?.Elements() ?? []).Where(e => e.Name.Namespace == s_ram && parts.Contains(e.Name.LocalName)))
        {
            var group = s_partyGroups.TryGetValue(part.Name.LocalName, out var children);
            if (!_assessed.TryGetValue(part, out var assessment))
            {
                assessment = group ? new(field, Group: true) : new(field, HasValue(part) ? ImportEffect.Omitted : null);
                _assessed[part] = assessment;
                if (assessment.Effect is null)
                {
                    CoverAttributes(part);
                }

                Attribute(part, "schemeID", null, field);
            }

            if (group && assessment.Effect is null)
            {
                LostParts(part, children!, field);
            }
        }
    }

    // The CII reader puts every ID before the global IDs.
    private static IEnumerable<XElement> Identifiers(XElement? party) =>
        (party?.Elements(s_ram + "ID") ?? []).Concat(party?.Elements(s_ram + "GlobalID") ?? []);

    // Binds the first ID, in UBL the first populated one, and reports the value and the scheme of each other ID.
    private void FirstIdentifier(IEnumerable<XElement> ids, Identifier? kept, string path, string term)
    {
        var sources = ids.ToArray();
        var value = new InvoiceField(path + ".Value", term);
        var scheme = new InvoiceField(path + ".SchemeId", term);
        var source = sources.FirstOrDefault(id => syntax == InvoiceXmlSyntax.Cii || !string.IsNullOrWhiteSpace(id.Value));
        foreach (var other in sources.Where(id => id != source))
        {
            _assessed[other] = new(value, Displaced(other.Value, kept?.Value));
            if (other.Attribute("schemeID") is { } attribute)
            {
                _assessed[attribute] = new(scheme, Displaced(attribute.Value, kept?.SchemeId));
            }
        }

        if (source is not null)
        {
            Attribute(Values([source], kept?.Value, value), "schemeID", kept?.SchemeId, scheme);
        }

        static ImportEffect? Displaced(string text, string? kept) => string.IsNullOrWhiteSpace(text) ? null
            : string.IsNullOrWhiteSpace(kept) ? ImportEffect.Omitted : ImportEffect.Collapsed;
    }

    private void UblPayee(XElement root)
    {
        var payee = One(root, s_cac + "PayeeParty", s_payee);
        // An ID with the SEPA scheme is the creditor of a direct debit, not the payee.
        var ids = Groups(payee, "PartyIdentification").Elements(s_cbc + "ID")
            .Where(id => !string.Equals(id.Attribute("schemeID")?.Value.Trim(), "SEPA", StringComparison.OrdinalIgnoreCase));
        FirstIdentifier(ids, invoice.Payee?.Identifier, "Payee.Identifier", "BT-60");
        FirstValue(payee, "PartyName", "Name", invoice.Payee?.Name, new("Payee.Name", "BT-59"));
        FirstIdentifier(Groups(payee, "PartyLegalEntity").Elements(s_cbc + "CompanyID"), invoice.Payee?.LegalRegistrationIdentifier,
            "Payee.LegalRegistrationIdentifier", "BT-61");
    }

    private void UblTaxRepresentative(XElement root)
    {
        var party = One(root, s_cac + "TaxRepresentativeParty", s_representative);
        var representative = invoice.TaxRepresentative;
        FirstValue(party, "PartyName", "Name", representative?.Name, new("TaxRepresentative.Name", "BT-62"));
        Address(One(party, s_cac + "PostalAddress"), representative?.Address, "TaxRepresentative.Address", 64, "BT-164");

        // The reader takes the first identifier as the VAT identifier whatever tax scheme it has, or none.
        var vat = new InvoiceField("TaxRepresentative.VatIdentifier", "BT-63");
        var registrations = Groups(party, "PartyTaxScheme");
        var kept = Values(registrations.Elements(s_cbc + "CompanyID"), representative?.VatIdentifier, vat, first: true)?.Parent;
        foreach (var registration in registrations)
        {
            var schemes = Groups(registration, "TaxScheme");
            if (registration == kept && schemes.Length == 0)
            {
                _assessed[registration] = new(vat, ImportEffect.Changed, Group: true);
            }

            foreach (var scheme in schemes)
            {
                if (registration == kept)
                {
                    Role(scheme, s_cbc + "ID", "VAT", vat, expected: true);
                }
                else
                {
                    DiscardedRole(scheme, s_cbc + "ID", "VAT", vat);
                }
            }
        }
    }
}
