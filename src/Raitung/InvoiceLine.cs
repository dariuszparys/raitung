namespace Raitung;

/// <summary>BG-25 Invoice line.</summary>
public sealed record InvoiceLine : InvoiceLineBase
{
    /// <summary>BT-129 Invoiced quantity.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>BG-29 Price details.</summary>
    public required PriceDetails Price { get; init; }
}

/// <summary>BG-DEX-01 Sub invoice line of an XRechnung extension invoice.</summary>
public sealed record SubInvoiceLine : InvoiceLineBase
{
    /// <summary>BT-129 Invoiced quantity, when supplied for this sub line.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>BG-DEX-07 Sub invoice line price details, when supplied.</summary>
    public PriceDetails? Price { get; init; }
}

/// <summary>Business terms shared by an invoice line (BG-25) and a sub invoice line (BG-DEX-01).</summary>
public abstract record InvoiceLineBase
{
    private protected InvoiceLineBase()
    {
    }

    /// <summary>BT-126 Invoice line identifier.</summary>
    public required string Id { get; init; }

    /// <summary>BT-127 Invoice line note.</summary>
    public string? Note { get; init; }

    /// <summary>BT-128 Invoice line object identifier, with its scheme (UNTDID 1153).</summary>
    public Identifier? ObjectIdentifier { get; init; }

    /// <summary>BT-130 Invoiced quantity unit of measure code (UN/ECE Recommendation 20/21).</summary>
    public string? UnitCode { get; init; }

    /// <summary>BT-131 Invoice line net amount. The calculator computes this for top-level invoice lines.</summary>
    public decimal NetAmount { get; init; }

    /// <summary>BT-132 Referenced purchase order line reference.</summary>
    public string? PurchaseOrderLineReference { get; init; }

    /// <summary>BT-133 Invoice line buyer accounting reference.</summary>
    public string? BuyerAccountingReference { get; init; }

    /// <summary>BG-26 Invoice line period.</summary>
    public Period? Period { get; init; }

    /// <summary>BG-27 Invoice line allowances.</summary>
    public ValueList<LineAllowanceCharge> Allowances { get; init; } = [];

    /// <summary>BG-28 Invoice line charges.</summary>
    public ValueList<LineAllowanceCharge> Charges { get; init; } = [];

    /// <summary>BT-151 Invoiced item VAT category code (UNTDID 5305); part of BG-30.</summary>
    public required string VatCategoryCode { get; init; }

    /// <summary>BT-152 Invoiced item VAT rate; part of BG-30.</summary>
    public decimal? VatRate { get; init; }

    /// <summary>BG-31 Item information.</summary>
    public required Item Item { get; init; }

    /// <summary>BG-DEX-01 Direct sub invoice lines, in document order.</summary>
    public ValueList<SubInvoiceLine> SubLines { get; init; } = [];
}

/// <summary>An invoice line allowance (BG-27) or charge (BG-28).</summary>
public sealed record LineAllowanceCharge
{
    /// <summary>
    /// BT-136 / BT-141 amount. Computed by <see cref="Calculation.InvoiceCalculator"/> when
    /// <see cref="BaseAmount"/> and <see cref="Percentage"/> are given.
    /// </summary>
    public decimal Amount { get; init; }

    /// <summary>BT-137 / BT-142 base amount.</summary>
    public decimal? BaseAmount { get; init; }

    /// <summary>BT-138 / BT-143 percentage.</summary>
    public decimal? Percentage { get; init; }

    /// <summary>BT-139 / BT-144 reason.</summary>
    public string? Reason { get; init; }

    /// <summary>BT-140 (UNTDID 5189) / BT-145 (UNTDID 7161) reason code.</summary>
    public string? ReasonCode { get; init; }
}

/// <summary>BG-29 Price details.</summary>
public sealed record PriceDetails
{
    /// <summary>BT-146 Item net price.</summary>
    public required decimal NetPrice { get; init; }

    /// <summary>BT-147 Item price discount. CII can only carry it together with <see cref="GrossPrice"/>.</summary>
    public decimal? PriceDiscount { get; init; }

    /// <summary>BT-148 Item gross price.</summary>
    public decimal? GrossPrice { get; init; }

    /// <summary>BT-149 Item price base quantity.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>BT-150 Item price base quantity unit of measure code.</summary>
    public string? BaseQuantityUnitCode { get; init; }
}

/// <summary>BG-31 Item information.</summary>
public sealed record Item
{
    /// <summary>BT-153 Item name.</summary>
    public required string Name { get; init; }

    /// <summary>BT-154 Item description.</summary>
    public string? Description { get; init; }

    /// <summary>BT-155 Item seller's identifier.</summary>
    public string? SellerIdentifier { get; init; }

    /// <summary>BT-156 Item buyer's identifier.</summary>
    public string? BuyerIdentifier { get; init; }

    /// <summary>BT-157 Item standard identifier, with its ISO 6523 scheme.</summary>
    public Identifier? StandardIdentifier { get; init; }

    /// <summary>BT-158 Item classification identifiers.</summary>
    public ValueList<ItemClassification> Classifications { get; init; } = [];

    /// <summary>BT-159 Item country of origin (ISO 3166-1 alpha-2).</summary>
    public string? OriginCountryCode { get; init; }

    /// <summary>BG-32 Item attributes.</summary>
    public ValueList<ItemProperty> Properties { get; init; } = [];
}

/// <summary>BT-158 Item classification identifier.</summary>
public sealed record ItemClassification
{
    /// <summary>BT-158 Item classification identifier.</summary>
    public string? Code { get; init; }

    /// <summary>BT-158-1 Scheme identifier (UNTDID 7143).</summary>
    public string? ListId { get; init; }

    /// <summary>BT-158-2 Scheme version identifier.</summary>
    public string? ListVersionId { get; init; }
}

/// <summary>BG-32 Item attribute (named "property" because .NET reserves the suffix "Attribute").</summary>
/// <param name="Name">BT-160 Item attribute name.</param>
/// <param name="Value">BT-161 Item attribute value.</param>
public sealed record ItemProperty(string Name, string Value);
