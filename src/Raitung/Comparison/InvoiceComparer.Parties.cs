namespace Raitung;

public static partial class InvoiceComparer
{
    private static void TradePartyFields(Scope s, TradeParty? a, TradeParty? b, TradePartyTerms terms)
    {
        s.Value("Name", TradePartyTerms.Term(terms.Name), a?.Name, b?.Name);
        s.Ordered("Identifiers", a?.Identifiers, b?.Identifiers, (s, x, y) => IdentifierFields(s, x, y, terms.Identifier(x ?? y)));
        PartyDetails(s, a, b, terms);
    }

    private static void PartyDetails(Scope s, TradeParty a, TradeParty b, TradePartyTerms terms, string identifier)
    {
        s.Ordered("AdditionalIdentifiers", a.Identifiers, b.Identifiers, (s, x, y) => IdentifierFields(s, x, y, identifier));
        PartyDetails(s, a, b, terms);
    }

    private static void PartyDetails(Scope s, TradeParty? a, TradeParty? b, TradePartyTerms terms)
    {
        IdentifierFields(s.Child("LegalRegistrationIdentifier"), a?.LegalRegistrationIdentifier, b?.LegalRegistrationIdentifier, TradePartyTerms.Term(terms.LegalId));
        ExtendedAddress(s.Child("Address"), a?.Address, b?.Address, terms.Address);
        s.Value("TradingName", TradePartyTerms.Term(terms.TradingName), a?.TradingName, b?.TradingName);
        s.Value("RoleCode", TradePartyTerms.Term(terms.Role), a?.RoleCode, b?.RoleCode);
        ExtendedAddress(s.Child("LegalAddress"), a?.LegalAddress, b?.LegalAddress, terms.LegalAddress);
        IdentifierFields(s.Child("ElectronicAddress"), a?.ElectronicAddress, b?.ElectronicAddress, TradePartyTerms.Term(terms.ElectronicAddress));
        s.Ordered("TaxRegistrations", a?.TaxRegistrations, b?.TaxRegistrations, (s, x, y) => IdentifierFields(s, x, y, TradePartyTerms.Term(terms.TaxRegistration)));
        s.Ordered("Contacts", a?.Contacts, b?.Contacts, (s, x, y) =>
        {
            s.Value("Name", terms.Contact(0), x?.Name, y?.Name);
            s.Value("DepartmentName", terms.Contact(1), x?.DepartmentName, y?.DepartmentName);
            s.Value("TypeCode", TradePartyTerms.Term(terms.ContactType), x?.TypeCode, y?.TypeCode);
            s.Value("Telephone", terms.Contact(2), x?.Telephone, y?.Telephone);
            s.Value("Fax", terms.Contact(3), x?.Fax, y?.Fax);
            s.Value("Email", terms.Contact(4), x?.Email, y?.Email);
        });
    }

    private static void ExtendedAddress(Scope s, PostalAddress? a, PostalAddress? b, int first)
    {
        foreach (var (x, y) in TradePartyTerms.AddressParts(a, first).Zip(TradePartyTerms.AddressParts(b, first)))
        {
            s.Value(x.Property, x.Term, x.Value, y.Value);
        }
    }
}
