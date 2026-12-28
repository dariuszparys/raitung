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

    private void CiiPayee(XElement? settlement)
    {
        var payee = One(settlement, s_ram + "PayeeTradeParty", s_payee);
        Value(payee, s_ram + "Name", invoice.Payee?.Name, "Payee.Name", "BT-59");
        CiiIdentifiers(payee, invoice.Payee?.Identifier, "Payee.Identifier", "BT-60", invoice.Payee?.Details?.AdditionalIdentifiers, "Payee.Details");
        IdentifierValue(One(payee, s_ram + "SpecifiedLegalOrganization"), s_ram + "ID", invoice.Payee?.LegalRegistrationIdentifier,
            "Payee.LegalRegistrationIdentifier", "BT-61");
        if (invoice.Payee?.Details is { } details)
        {
            CiiPartyDetails(payee, details.ToExtendedParty(), "Payee.Details", ExtendedPartyTerms.Payee);
        }

        LostParts(payee, s_partyParts, s_payee);
    }

    // The reader takes the party in EXTENDED only. Any other profile loses it.
    private void CiiExtendedParty(XElement? parent, string name, ExtendedParty? party, string path, ExtendedPartyTerms terms)
    {
        if (party is null)
        {
            LostParties(parent, name);
            return;
        }

        string T(int number) => ExtendedPartyTerms.Term(number);
        var group = new InvoiceField(path, terms.Group);
        var element = One(parent, s_ram + name, group);
        Value(element, s_ram + "Name", party.Name, path + ".Name", T(terms.Name));
        Repeated(Identifiers(element), party.Identifiers, path + ".Identifiers", terms.Group, (source, id, prefix) =>
            IdentifierElement(source, id, prefix, terms.Identifier(id)));
        CiiPartyDetails(element, party, path, terms);
        LostParts(element, s_partyParts, group);
    }

    // EN 16931 has one identifier. EXTENDED keeps the others as details.
    private void CiiIdentifiers(XElement? party, Identifier? first, string path, string term, ValueList<Identifier>? additional, string details)
    {
        var ids = Identifiers(party).ToArray();
        FirstIdentifier(additional is not { Count: > 0 } ? ids : ids.Take(1), first, path, term);
        if (additional is { Count: > 0 })
        {
            Repeated(ids.Skip(1), additional, details + ".AdditionalIdentifiers", term, (source, id, prefix) => IdentifierElement(source, id, prefix, term));
        }
    }

    // A term of zero belongs to EN 16931 and is checked with its own group.
    private void CiiPartyDetails(XElement? element, ExtendedParty party, string path, ExtendedPartyTerms terms)
    {
        string T(int number) => ExtendedPartyTerms.Term(number);
        var organization = One(element, s_ram + "SpecifiedLegalOrganization");
        if (terms.LegalId != 0)
        {
            IdentifierValue(organization, s_ram + "ID", party.LegalRegistrationIdentifier, path + ".LegalRegistrationIdentifier", T(terms.LegalId));
        }

        if (terms.Address != 0)
        {
            ExtendedAddress(element, party.Address, path + ".Address", terms.Address);
        }

        Value(organization, s_ram + "TradingBusinessName", party.TradingName, path + ".TradingName", T(terms.TradingName));
        Value(element, s_ram + "RoleCode", party.RoleCode, path + ".RoleCode", T(terms.Role));
        ExtendedAddress(organization, party.LegalAddress, path + ".LegalAddress", terms.LegalAddress);
        IdentifierValue(One(element, s_ram + "URIUniversalCommunication"), s_ram + "URIID", party.ElectronicAddress, path + ".ElectronicAddress", T(terms.ElectronicAddress));
        var registrations = element?.Elements(s_ram + "SpecifiedTaxRegistration").ToArray() ?? [];
        foreach (var registration in registrations)
        {
            Group(registration);
        }

        Repeated(registrations.Select(x => Last(x, s_ram + "ID")).OfType<XElement>(), party.TaxRegistrations, path + ".TaxRegistrations", terms.Group,
            (source, id, prefix) => IdentifierElement(source, id, prefix, T(terms.TaxRegistration)));
        Repeated(element?.Elements(s_ram + "DefinedTradeContact") ?? [], party.Contacts, path + ".Contacts", terms.Group, (source, contact, prefix) =>
        {
            Value(source, s_ram + "PersonName", contact.Name, prefix + ".Name", terms.Contact(0));
            Value(source, s_ram + "DepartmentName", contact.DepartmentName, prefix + ".DepartmentName", terms.Contact(1));
            Value(source, s_ram + "TypeCode", contact.TypeCode, prefix + ".TypeCode", T(terms.ContactType));
            Value(One(source, s_ram + "TelephoneUniversalCommunication"), s_ram + "CompleteNumber", contact.Telephone, prefix + ".Telephone", terms.Contact(2));
            Value(One(source, s_ram + "FaxUniversalCommunication"), s_ram + "CompleteNumber", contact.Fax, prefix + ".Fax", terms.Contact(3));
            var email = Value(One(source, s_ram + "EmailURIUniversalCommunication"), s_ram + "URIID", contact.Email, prefix + ".Email", terms.Contact(4));
            Attribute(email, "schemeID", null, new(prefix + ".Email", terms.Contact(4)));
        });
    }

    private void IdentifierElement(XElement source, Identifier id, string path, string term) =>
        Attribute(Values([source], id.Value, new(path + ".Value", term)), "schemeID", id.SchemeId, new(path + ".SchemeId", term));

    private void ExtendedAddress(XElement? parent, PostalAddress? address, string path, int first)
    {
        var element = One(parent, s_ram + "PostalTradeAddress");
        string[] names = ["PostcodeCode", "LineOne", "LineTwo", "LineThree", "CityName", "CountryID", "CountrySubDivisionName"];
        foreach (var (name, part) in names.Zip(ExtendedPartyTerms.AddressParts(address, first)))
        {
            Value(element, s_ram + name, part.Value, path + "." + part.Property, part.Term);
        }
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
        CiiIdentifiers(party, invoice.Delivery?.LocationIdentifier, "Delivery.LocationIdentifier", "BT-71", invoice.Delivery?.Details?.AdditionalIdentifiers, "Delivery.Details");
        Address(One(party, s_ram + "PostalTradeAddress"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        if (invoice.Delivery?.Details is { } details)
        {
            CiiPartyDetails(party, details.ToExtendedParty(), "Delivery.Details", ExtendedPartyTerms.Delivery);
        }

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
        var ids = Groups(payee, "PartyIdentification").Elements(s_cbc + "ID").Where(id => !IsSepa(id));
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
        UblRegistrations(Groups(party, "PartyTaxScheme"), representative?.VatIdentifier, null, new("TaxRepresentative.VatIdentifier", "BT-63"), vat: true);
    }
}
