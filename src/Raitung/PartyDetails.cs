namespace Raitung;

/// <summary>
/// What Factur-X EXTENDED adds to the payee (BG-10). Set <see cref="Payee.Details"/> to null to write the payee in a format
/// that has no place for it.
/// </summary>
public sealed record PayeeDetails
{
    /// <summary>
    /// Further identifiers (BT-60) after <see cref="Payee.Identifier"/>. Identifiers without a scheme are written first, as the
    /// XSD demands.
    /// </summary>
    public ValueList<Identifier> AdditionalIdentifiers { get; init; } = [];

    /// <summary>BT-X-243 Trading name.</summary>
    public string? TradingName { get; init; }

    /// <summary>BT-X-468 Role code (UNTDID 3035).</summary>
    public string? RoleCode { get; init; }

    /// <summary>BG-X-72 Address in the legal registration, when it differs from the postal address. The country code is empty if the document that was read has none.</summary>
    public PostalAddress? LegalAddress { get; init; }

    /// <summary>BG-X-40 Postal address. The country code is empty if the element was.</summary>
    public PostalAddress? Address { get; init; }

    /// <summary>BT-X-256 Electronic address, with its EAS scheme.</summary>
    public Identifier? ElectronicAddress { get; init; }

    /// <summary>BT-X-257 Tax registrations with the scheme VA or FC. Factur-X allows one of them.</summary>
    public ValueList<Identifier> TaxRegistrations { get; init; } = [];

    /// <summary>BG-X-39 Contacts, in order.</summary>
    public ValueList<ExtendedContact> Contacts { get; init; } = [];
}

/// <summary>
/// What Factur-X EXTENDED adds to the party that receives the delivery (BG-13). Set <see cref="Delivery.Details"/> to null to
/// write the delivery in a format that has no place for it.
/// </summary>
public sealed record DeliveryPartyDetails
{
    /// <summary>
    /// Further identifiers (BT-71) after <see cref="Delivery.LocationIdentifier"/>. Identifiers without a scheme are written
    /// first, as the XSD demands.
    /// </summary>
    public ValueList<Identifier> AdditionalIdentifiers { get; init; } = [];

    /// <summary>BT-X-154 Trading name.</summary>
    public string? TradingName { get; init; }

    /// <summary>BT-X-550 Role code (UNTDID 3035).</summary>
    public string? RoleCode { get; init; }

    /// <summary>BT-X-153 Legal registration identifier.</summary>
    public Identifier? LegalRegistrationIdentifier { get; init; }

    /// <summary>BG-X-67 Address in the legal registration, when it differs from the delivery address. The country code is empty if the document that was read has none.</summary>
    public PostalAddress? LegalAddress { get; init; }

    /// <summary>BT-X-160 Electronic address, with its EAS scheme.</summary>
    public Identifier? ElectronicAddress { get; init; }

    /// <summary>BT-X-161 Tax registrations with the scheme VA or FC. Factur-X allows one of them.</summary>
    public ValueList<Identifier> TaxRegistrations { get; init; } = [];

    /// <summary>BG-X-26 Contacts, in order.</summary>
    public ValueList<ExtendedContact> Contacts { get; init; } = [];
}
