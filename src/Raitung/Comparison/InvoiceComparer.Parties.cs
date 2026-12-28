namespace Raitung;

public static partial class InvoiceComparer
{
    private static void ExtendedPartyFields(Scope s, ExtendedParty? a, ExtendedParty? b, ExtendedPartyTerms terms)
    {
        s.Value("Name", ExtendedPartyTerms.Term(terms.Name), a?.Name, b?.Name);
        s.Ordered("Identifiers", a?.Identifiers, b?.Identifiers, (s, x, y) => IdentifierFields(s, x, y, terms.Identifier(x ?? y)));
        PartyDetails(s, a, b, terms);
    }

    private static void PartyDetails(Scope s, ExtendedParty a, ExtendedParty b, ExtendedPartyTerms terms, string identifier)
    {
        s.Ordered("AdditionalIdentifiers", a.Identifiers, b.Identifiers, (s, x, y) => IdentifierFields(s, x, y, identifier));
        PartyDetails(s, a, b, terms);
    }

    private static void PartyDetails(Scope s, ExtendedParty? a, ExtendedParty? b, ExtendedPartyTerms terms)
    {
        IdentifierFields(s.Child("LegalRegistrationIdentifier"), a?.LegalRegistrationIdentifier, b?.LegalRegistrationIdentifier, ExtendedPartyTerms.Term(terms.LegalId));
        ExtendedAddress(s.Child("Address"), a?.Address, b?.Address, terms.Address);
        s.Value("TradingName", ExtendedPartyTerms.Term(terms.TradingName), a?.TradingName, b?.TradingName);
        s.Value("RoleCode", ExtendedPartyTerms.Term(terms.Role), a?.RoleCode, b?.RoleCode);
        ExtendedAddress(s.Child("LegalAddress"), a?.LegalAddress, b?.LegalAddress, terms.LegalAddress);
        IdentifierFields(s.Child("ElectronicAddress"), a?.ElectronicAddress, b?.ElectronicAddress, ExtendedPartyTerms.Term(terms.ElectronicAddress));
        s.Ordered("TaxRegistrations", a?.TaxRegistrations, b?.TaxRegistrations, (s, x, y) => IdentifierFields(s, x, y, ExtendedPartyTerms.Term(terms.TaxRegistration)));
        s.Ordered("Contacts", a?.Contacts, b?.Contacts, (s, x, y) =>
        {
            s.Value("Name", terms.Contact(0), x?.Name, y?.Name);
            s.Value("DepartmentName", terms.Contact(1), x?.DepartmentName, y?.DepartmentName);
            s.Value("TypeCode", ExtendedPartyTerms.Term(terms.ContactType), x?.TypeCode, y?.TypeCode);
            s.Value("Telephone", terms.Contact(2), x?.Telephone, y?.Telephone);
            s.Value("Fax", terms.Contact(3), x?.Fax, y?.Fax);
            s.Value("Email", terms.Contact(4), x?.Email, y?.Email);
        });
    }

    private static void ExtendedAddress(Scope s, PostalAddress? a, PostalAddress? b, int first)
    {
        foreach (var (x, y) in ExtendedPartyTerms.AddressParts(a, first).Zip(ExtendedPartyTerms.AddressParts(b, first)))
        {
            s.Value(x.Property, x.Term, x.Value, y.Value);
        }
    }
}
