namespace Raitung;

/// <summary>
/// The Factur-X terms (BT-X) of a party role. Raitung.Documents compiles this file too, so that the comparison, the
/// preview and the import report name the same term.
/// </summary>
internal sealed record ExtendedPartyTerms(string Group, int Role, int TradingName, int LegalAddress, int ContactName, int ContactType,
    int Address, int ElectronicAddress, int TaxRegistration)
{
    public int Id { get; init; }

    public int GlobalId { get; init; }

    public int Name { get; init; }

    public int LegalId { get; init; }

    public static ExtendedPartyTerms Invoicee { get; } = new("BG-X-36", 554, 228, 461, 229, 325, 234, 241, 242)
    {
        Id = 224, GlobalId = 225, Name = 226, LegalId = 227,
    };

    public static ExtendedPartyTerms Payer { get; } = new("BG-X-73", 483, 477, 497, 484, 486, 490, 482, 481)
    {
        Id = 478, GlobalId = 479, Name = 476, LegalId = 480,
    };

    /// <summary>The terms beyond BG-10. BT-59 to BT-61 are not among them.</summary>
    public static ExtendedPartyTerms Payee { get; } = new("BG-10", 468, 243, 469, 244, 326, 249, 256, 257);

    /// <summary>The terms beyond BG-13. BT-70, BT-71 and the address (BG-15) are not among them.</summary>
    public static ExtendedPartyTerms Delivery { get; } = new("BG-13", 550, 154, 433, 155, 321, 0, 160, 161) { LegalId = 153 };

    public string Identifier(Identifier? id) => Term(id?.SchemeId is null ? Id : GlobalId);

    /// <summary>
    /// The terms of a contact are numbered in the order person, department, telephone, fax, email. The payer has the type
    /// after the department.
    /// </summary>
    public string Contact(int offset) => Term(ContactName + offset + (offset >= 2 && ContactType == ContactName + 2 ? 1 : 0));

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
