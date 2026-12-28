namespace Raitung;

/// <summary>A party in a role that only Factur-X EXTENDED knows, such as the invoicee (BG-X-36).</summary>
/// <remarks>EN 16931 has no terms for these parties. The seller and buyer use <see cref="Party"/>.</remarks>
public sealed record ExtendedParty
{
    /// <summary>Name. Factur-X requires it.</summary>
    public string? Name { get; init; }

    /// <summary>Trading name.</summary>
    public string? TradingName { get; init; }

    /// <summary>
    /// Identifiers with an optional ISO 6523 scheme. Identifiers without a scheme are written before those with a scheme,
    /// as the XSD demands. Factur-X allows one without a scheme.
    /// </summary>
    public ValueList<Identifier> Identifiers { get; init; } = [];

    /// <summary>Role code (UNTDID 3035).</summary>
    public string? RoleCode { get; init; }

    /// <summary>Legal registration identifier.</summary>
    public Identifier? LegalRegistrationIdentifier { get; init; }

    /// <summary>Address in the legal registration, when it differs from the postal address.</summary>
    public PostalAddress? LegalAddress { get; init; }

    /// <summary>Tax registrations. The scheme is VA for a VAT identifier or FC for a local tax number. Factur-X allows one of them.</summary>
    public ValueList<Identifier> TaxRegistrations { get; init; } = [];

    /// <summary>Electronic address, with its EAS scheme.</summary>
    public Identifier? ElectronicAddress { get; init; }

    /// <summary>Postal address. The country code is empty if the document that was read has none.</summary>
    public PostalAddress? Address { get; init; }

    /// <summary>Contacts, in order.</summary>
    public ValueList<ExtendedContact> Contacts { get; init; } = [];
}

/// <summary>
/// A contact that only Factur-X EXTENDED knows, of an <see cref="ExtendedParty"/>, the payee (<see cref="PayeeDetails"/>) or the
/// delivery party (<see cref="DeliveryPartyDetails"/>).
/// </summary>
public sealed record ExtendedContact
{
    /// <summary>Person name.</summary>
    public string? Name { get; init; }

    /// <summary>Department name.</summary>
    public string? DepartmentName { get; init; }

    /// <summary>Contact type code (UNTDID 3139).</summary>
    public string? TypeCode { get; init; }

    /// <summary>Telephone number.</summary>
    public string? Telephone { get; init; }

    /// <summary>Fax number.</summary>
    public string? Fax { get; init; }

    /// <summary>Email address.</summary>
    public string? Email { get; init; }
}
