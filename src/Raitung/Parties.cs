namespace Raitung;

/// <summary>The seller (BG-4) or the buyer (BG-7).</summary>
/// <remarks>
/// Both share one type because CII uses one party structure for them. Terms that EN 16931 defines only for the seller
/// (BT-32, BT-33) stay empty on the buyer.
/// </remarks>
public sealed record Party
{
    /// <summary>BT-27 Seller name / BT-44 Buyer name.</summary>
    public string? Name { get; init; }

    /// <summary>BT-28 Seller trading name / BT-45 Buyer trading name.</summary>
    public string? TradingName { get; init; }

    /// <summary>
    /// BT-29 Seller identifier / BT-46 Buyer identifier. In CII, identifiers without a scheme are written before
    /// those with a scheme, as the XSD demands; the order within each group is kept.
    /// </summary>
    public ValueList<Identifier> Identifiers { get; init; } = [];

    /// <summary>BT-30 Seller legal registration identifier / BT-47 Buyer legal registration identifier.</summary>
    public Identifier? LegalRegistrationIdentifier { get; init; }

    /// <summary>BT-31 Seller VAT identifier / BT-48 Buyer VAT identifier.</summary>
    public string? VatIdentifier { get; init; }

    /// <summary>BT-32 Seller tax registration identifier (local tax number).</summary>
    public string? TaxRegistrationIdentifier { get; init; }

    /// <summary>
    /// The tax scheme that UBL states for <see cref="TaxRegistrationIdentifier"/>, if it isn't <c>FC</c>. Null stands for
    /// <c>FC</c>, the code that the UBL writer supplies. The UBL writer refuses <c>VAT</c> beside a number, because it would
    /// be read as the VAT identifier. Use <see cref="VatIdentifier"/> for that number.
    /// </summary>
    /// <remarks>EN 16931 has no term for it. CII marks every tax registration as <c>FC</c>, so its writer leaves the code out.</remarks>
    public string? TaxRegistrationSchemeId { get; init; }

    /// <summary>BT-33 Seller additional legal information.</summary>
    public string? AdditionalLegalInformation { get; init; }

    /// <summary>BT-34 Seller electronic address / BT-49 Buyer electronic address, with its EAS scheme.</summary>
    public Identifier? ElectronicAddress { get; init; }

    /// <summary>BG-5 Seller postal address / BG-8 Buyer postal address.</summary>
    public PostalAddress? Address { get; init; }

    /// <summary>BG-6 Seller contact / BG-9 Buyer contact.</summary>
    public Contact? Contact { get; init; }
}

/// <summary>A postal address (BG-5, BG-8, BG-12, BG-15).</summary>
public sealed record PostalAddress
{
    /// <summary>Address line 1 (BT-35, BT-50, BT-64, BT-75).</summary>
    public string? Line1 { get; init; }

    /// <summary>Address line 2 (BT-36, BT-51, BT-65, BT-76).</summary>
    public string? Line2 { get; init; }

    /// <summary>Address line 3 (BT-162, BT-163, BT-164, BT-165).</summary>
    public string? Line3 { get; init; }

    /// <summary>City (BT-37, BT-52, BT-66, BT-77).</summary>
    public string? City { get; init; }

    /// <summary>Post code (BT-38, BT-53, BT-67, BT-78).</summary>
    public string? PostCode { get; init; }

    /// <summary>Country subdivision (BT-39, BT-54, BT-68, BT-79).</summary>
    public string? CountrySubdivision { get; init; }

    /// <summary>Country code, ISO 3166-1 alpha-2 (BT-40, BT-55, BT-69, BT-80).</summary>
    public required string CountryCode { get; init; }
}

/// <summary>A contact (BG-6, BG-9).</summary>
public sealed record Contact
{
    /// <summary>BT-41 Seller contact point / BT-56 Buyer contact point (CII: person name).</summary>
    public string? Name { get; init; }

    /// <summary>Department name. Part of the contact point in Factur-X; EN 16931 has no own term for it.</summary>
    public string? DepartmentName { get; init; }

    /// <summary>BT-42 / BT-57 contact telephone number.</summary>
    public string? Telephone { get; init; }

    /// <summary>BT-43 / BT-58 contact email address.</summary>
    public string? Email { get; init; }
}

/// <summary>BG-10 Payee.</summary>
public sealed record Payee
{
    /// <summary>BT-59 Payee name.</summary>
    public string? Name { get; init; }

    /// <summary>BT-60 Payee identifier.</summary>
    public Identifier? Identifier { get; init; }

    /// <summary>BT-61 Payee legal registration identifier.</summary>
    public Identifier? LegalRegistrationIdentifier { get; init; }

    /// <summary>Address, role, contacts and further data of the payee in Factur-X EXTENDED.</summary>
    public PayeeDetails? Details { get; init; }
}

/// <summary>BG-11 Seller tax representative party.</summary>
public sealed record TaxRepresentative
{
    /// <summary>BT-62 Seller tax representative name.</summary>
    public string? Name { get; init; }

    /// <summary>BT-63 Seller tax representative VAT identifier.</summary>
    public string? VatIdentifier { get; init; }

    /// <summary>BG-12 Seller tax representative postal address.</summary>
    public PostalAddress? Address { get; init; }
}

/// <summary>BG-13 Delivery information (without BG-14, see <see cref="Invoice.InvoicingPeriod"/>).</summary>
public sealed record Delivery
{
    /// <summary>BT-70 Deliver to party name.</summary>
    public string? Name { get; init; }

    /// <summary>BT-71 Deliver to location identifier.</summary>
    public Identifier? LocationIdentifier { get; init; }

    /// <summary>BT-72 Actual delivery date.</summary>
    public DateOnly? ActualDeliveryDate { get; init; }

    /// <summary>BG-15 Deliver to address.</summary>
    public PostalAddress? Address { get; init; }

    /// <summary>Tax registrations, electronic address and further data of the delivery party in Factur-X EXTENDED.</summary>
    public DeliveryPartyDetails? Details { get; init; }
}
