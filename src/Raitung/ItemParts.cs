namespace Raitung;

/// <summary>
/// BG-X-1 A product that is part of the item of a line, in Factur-X EXTENDED. It is a description: it has no price or VAT, and
/// it is no invoice line of its own.
/// </summary>
public sealed record ItemComponent
{
    /// <summary>BT-X-308 Component identifier.</summary>
    public string? Id { get; init; }

    /// <summary>BT-X-15 Standard identifiers of the component, each with its ISO 6523 scheme.</summary>
    public ValueList<Identifier> StandardIdentifiers { get; init; } = [];

    /// <summary>BT-X-16 Seller's identifier of the component.</summary>
    public string? SellerIdentifier { get; init; }

    /// <summary>BT-X-17 Buyer's identifier of the component.</summary>
    public string? BuyerIdentifier { get; init; }

    /// <summary>BT-X-309 Industry identifier of the component.</summary>
    public string? IndustryIdentifier { get; init; }

    /// <summary>BT-X-18 Component name. Factur-X requires it.</summary>
    public string? Name { get; init; }

    /// <summary>BT-X-19 Component description.</summary>
    public string? Description { get; init; }

    /// <summary>BT-X-20 Quantity of the component in one item.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>BT-X-20-1 Unit of the quantity (UN/ECE Recommendation 20/21).</summary>
    public string? UnitCode { get; init; }
}

/// <summary>BG-X-84 A single delivered piece or batch of the item of a line, in Factur-X EXTENDED.</summary>
public sealed record ItemInstance
{
    /// <summary>BT-X-306 Batch identifier.</summary>
    public string? BatchId { get; init; }

    /// <summary>BT-X-307 Serial number that the supplier assigned.</summary>
    public string? SerialNumber { get; init; }
}
