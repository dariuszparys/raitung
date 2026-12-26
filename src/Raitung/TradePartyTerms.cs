namespace Raitung;

/// <summary>
/// The Factur-X terms (BT-X) of a party role. Raitung.Documents compiles this file too, so that the comparison, the
/// preview and the import report name the same term.
/// </summary>
internal sealed record TradePartyTerms(string Group, int Role, int TradingName, int LegalAddress, int ContactName, int ContactType,
    int Address, int ElectronicAddress, int TaxRegistration)
{
    public int Id { get; init; }

    public int GlobalId { get; init; }

    public int Name { get; init; }

    public int LegalId { get; init; }

    public static TradePartyTerms Invoicee { get; } = new("BG-X-36", 554, 228, 461, 229, 325, 234, 241, 242)
    {
        Id = 224, GlobalId = 225, Name = 226, LegalId = 227,
    };

    public string Identifier(Identifier? id) => Term(id?.SchemeId is null ? Id : GlobalId);

    /// <summary>The terms of a contact are numbered in the order person, department, telephone, fax, email.</summary>
    public string Contact(int offset) => Term(ContactName + offset);

    public static string Term(int number) => FormattableString.Invariant($"BT-X-{number}");

    /// <summary>The seven parts of an address in the order in which Factur-X numbers their terms.</summary>
    public static IEnumerable<(string Property, string Term, string? Value)> AddressParts(PostalAddress? address, int first) =>
    [
        ("PostCode", Term(first), address?.PostCode),
        ("Line1", Term(first + 1), address?.Line1),
        ("Line2", Term(first + 2), address?.Line2),
        ("Line3", Term(first + 3), address?.Line3),
        ("City", Term(first + 4), address?.City),
        ("CountryCode", Term(first + 5), address?.CountryCode),
        ("CountrySubdivision", Term(first + 6), address?.CountrySubdivision),
    ];
}
