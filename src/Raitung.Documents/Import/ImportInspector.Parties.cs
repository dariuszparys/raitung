using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly InvoiceField s_payee = new("Payee", "BG-10");
    private static readonly InvoiceField s_representative = new("TaxRepresentative", "BG-11");
    private static readonly InvoiceField s_delivery = new("Delivery", "BG-13");

    // The parts of a CII party in Factur-X EXTENDED. Anything else in a party stays unassessed.
    private static readonly string[] s_partyParts =
        ["ID", "GlobalID", "Name", "RoleCode", "Description", "SpecifiedLegalOrganization", "DefinedTradeContact",
            "PostalTradeAddress", "URIUniversalCommunication", "SpecifiedTaxRegistration"];

    private static readonly Dictionary<string, string[]> s_partyGroups = new(StringComparer.Ordinal)
    {
        ["SpecifiedLegalOrganization"] = ["ID", "TradingBusinessName", "PostalTradeAddress"],
        ["DefinedTradeContact"] = ["PersonName", "DepartmentName", "TypeCode", "TelephoneUniversalCommunication",
            "FaxUniversalCommunication", "EmailURIUniversalCommunication"],
        ["PostalTradeAddress"] = ["PostcodeCode", "LineOne", "LineTwo", "LineThree", "CityName", "CountryID", "CountrySubDivisionName"],
        ["URIUniversalCommunication"] = ["URIID", "CompleteNumber"],
        ["TelephoneUniversalCommunication"] = ["URIID", "CompleteNumber"],
        ["FaxUniversalCommunication"] = ["URIID", "CompleteNumber"],
        ["EmailURIUniversalCommunication"] = ["URIID", "CompleteNumber"],
        ["SpecifiedTaxRegistration"] = ["ID"],
    };

    private void CiiPayee(XElement? settlement)
    {
        var payee = One(settlement, s_ram + "PayeeTradeParty", s_payee);
        Value(payee, s_ram + "Name", invoice.Payee?.Name, "Payee.Name", "BT-59");
        FirstIdentifier(payee, invoice.Payee?.Identifier, "Payee.Identifier", "BT-60");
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
        Attribute(Values(ids, representative?.VatIdentifier, vat), "schemeID", "VA", vat);
        Address(One(party, s_ram + "PostalTradeAddress"), representative?.Address, "TaxRepresentative.Address", 64, "BT-164");
        LostParts(party, s_partyParts, s_representative);
    }

    private void CiiShipTo(XElement? delivery)
    {
        var party = One(delivery, s_ram + "ShipToTradeParty", s_delivery);
        Value(party, s_ram + "Name", invoice.Delivery?.Name, "Delivery.Name", "BT-70");
        FirstIdentifier(party, invoice.Delivery?.LocationIdentifier, "Delivery.LocationIdentifier", "BT-71");
        Address(One(party, s_ram + "PostalTradeAddress"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        LostParts(party, s_partyParts, s_delivery);
    }

    // The model has no property for these parties, so the source path is what tells their role.
    private void LostParties(XElement? parent, params string[] names)
    {
        foreach (var party in names.SelectMany(name => parent?.Elements(s_ram + name) ?? []))
        {
            Group(party);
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
                assessment = group ? new(field, Group: true) : new(field, IsBlank(part) ? null : ImportEffect.Omitted);
                _assessed[part] = assessment;
                Attribute(part, "schemeID", null, field);
            }

            if (group && assessment.Effect is null)
            {
                LostParts(part, children!, field);
            }
        }
    }

    // The CII reader puts every ID before the global IDs and takes the first of them.
    private void FirstIdentifier(XElement? party, Identifier? kept, string path, string term)
    {
        var ids = (party?.Elements(s_ram + "ID") ?? []).Concat(party?.Elements(s_ram + "GlobalID") ?? []);
        var source = Values(ids, kept?.Value, new(path + ".Value", term), first: true);
        Attribute(source, "schemeID", kept?.SchemeId, new(path + ".SchemeId", term));
    }

    private void UblPayee(XElement root)
    {
        var payee = One(root, s_cac + "PayeeParty", s_payee);
        // An ID with the SEPA scheme is the creditor of a direct debit, not the payee.
        var ids = Groups(payee, "PartyIdentification").Elements(s_cbc + "ID")
            .Where(id => !string.Equals(id.Attribute("schemeID")?.Value.Trim(), "SEPA", StringComparison.OrdinalIgnoreCase));
        FirstUblIdentifier(ids, invoice.Payee?.Identifier, "Payee.Identifier", "BT-60");
        FirstValue(payee, "PartyName", "Name", invoice.Payee?.Name, new("Payee.Name", "BT-59"));
        FirstUblIdentifier(Groups(payee, "PartyLegalEntity").Elements(s_cbc + "CompanyID"), invoice.Payee?.LegalRegistrationIdentifier,
            "Payee.LegalRegistrationIdentifier", "BT-61");
    }

    private void FirstUblIdentifier(IEnumerable<XElement> ids, Identifier? kept, string path, string term)
    {
        var source = Values(ids, kept?.Value, new(path + ".Value", term), first: true);
        Attribute(source, "schemeID", kept?.SchemeId, new(path + ".SchemeId", term));
    }

    private void UblTaxRepresentative(XElement root)
    {
        var party = One(root, s_cac + "TaxRepresentativeParty", s_representative);
        var representative = invoice.TaxRepresentative;
        FirstValue(party, "PartyName", "Name", representative?.Name, new("TaxRepresentative.Name", "BT-62"));
        Address(One(party, s_cac + "PostalAddress"), representative?.Address, "TaxRepresentative.Address", 64, "BT-164");

        // The reader takes the first VAT identifier whatever tax scheme it has.
        var vat = new InvoiceField("TaxRepresentative.VatIdentifier", "BT-63");
        var registrations = Groups(party, "PartyTaxScheme");
        var kept = Values(registrations.Elements(s_cbc + "CompanyID"), representative?.VatIdentifier, vat, first: true)?.Parent;
        foreach (var registration in registrations)
        {
            foreach (var scheme in Groups(registration, "TaxScheme"))
            {
                if (registration == kept)
                {
                    Role(scheme, s_cbc + "ID", "VAT", vat);
                }
                else
                {
                    DiscardedRole(scheme, s_cbc + "ID", "VAT", vat);
                }
            }
        }
    }
}
