using Raitung.CodeLists;

namespace Raitung;

/// <summary>BG-25 Invoice line.</summary>
public sealed record InvoiceLine : InvoiceLineBase
{
    /// <summary>BT-X-304 parent line identifier in Factur-X EXTENDED.</summary>
    public string? ParentLineId { get; init; }

    /// <summary>BT-X-8 line subtype in Factur-X EXTENDED. See <see cref="CodeLists.LineSubtypeCodes"/>.</summary>
    public string? SubtypeCode { get; init; }

    /// <summary>
    /// BT-129 Invoiced quantity. <see langword="null"/> only on a <c>GROUP</c> or <c>INFORMATION</c> line
    /// (<see cref="SubtypeCode"/>) that leaves it out.
    /// </summary>
    public required decimal? Quantity { get; init; }

    /// <summary>BT-X-330 supplied line total including VAT in Factur-X EXTENDED.</summary>
    public decimal? AmountIncludingVat { get; init; }

    /// <summary>BG-X-47 Quotation of the line in Factur-X EXTENDED.</summary>
    public LineQuotationReference? Quotation { get; init; }

    /// <summary>BT-X-96 VAT exemption reason of the line, in Factur-X EXTENDED and XRechnung CII.</summary>
    /// <remarks>
    /// In EXTENDED it assigns the line to a VAT breakdown. In XRechnung it is only an explanation: the VAT breakdown
    /// has its own reason (BT-120), and lines are grouped by category and rate.
    /// </remarks>
    public string? VatExemptionReason { get; init; }

    /// <summary>BT-X-97 VAT exemption reason code of the line, in Factur-X EXTENDED and XRechnung CII.</summary>
    /// <remarks>It is used like <see cref="VatExemptionReason"/>. The code of the VAT breakdown is BT-121.</remarks>
    public string? VatExemptionReasonCode { get; init; }

    /// <summary>BG-29 Price details.</summary>
    public required PriceDetails Price { get; init; }
}

/// <summary>BG-DEX-01 Sub invoice line of an XRechnung extension invoice.</summary>
public sealed record SubInvoiceLine : InvoiceLineBase
{
    /// <summary>BT-129 Invoiced quantity, when supplied for this sub line.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>
    /// Currency of the net amount (BT-131) when it differs from the invoice currency (BT-5). <see langword="null"/> stands
    /// for the invoice currency. No amount is converted, and the XRechnung rules add up sub invoice lines without looking
    /// at the currency.
    /// </summary>
    public string? NetAmountCurrencyCode { get; init; }

    /// <summary>BG-DEX-07 Sub invoice line price details, when supplied.</summary>
    public PriceDetails? Price { get; init; }

    /// <summary>
    /// Currency of the amounts in <see cref="Price"/> (BT-146, BT-147, BT-148) when it differs from the invoice currency
    /// (BT-5). <see langword="null"/> stands for the invoice currency.
    /// </summary>
    public string? PriceCurrencyCode { get; init; }

    /// <summary>
    /// Tax scheme of the category and rate (BG-DEX-06), for example <c>GST</c>, when it is not VAT.
    /// <see langword="null"/> stands for <c>VAT</c>.
    /// </summary>
    public string? TaxSchemeId { get; init; }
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

    /// <summary>
    /// The role of <see cref="ObjectIdentifier"/> (UNTDID 1001). 130 stands for an invoiced object, the only role that EN 16931
    /// defines. Another code, which Factur-X EXTENDED permits, says that the reference is not a BT-128.
    /// </summary>
    public string ObjectTypeCode { get; init; } = ReferencedDocumentTypeCodes.InvoicedObject;

    /// <summary>
    /// Further objects that the line refers to, beside <see cref="ObjectIdentifier"/>, in document order. EN 16931 defines one
    /// (BT-128); Factur-X EXTENDED permits several.
    /// </summary>
    /// <remarks>
    /// The CII reader takes the last object as <see cref="ObjectIdentifier"/> and the UBL reader the first, and the writers put
    /// it back there. Setting <see cref="ObjectIdentifier"/> replaces only that object. If it is null, the last or first object
    /// here takes its place when the invoice is read again.
    /// </remarks>
    public ValueList<LineObjectReference> AdditionalObjects { get; init; } = [];

    /// <summary>BT-130 Invoiced quantity unit of measure code (UN/ECE Recommendation 20/21).</summary>
    public string? UnitCode { get; init; }

    /// <summary>BT-131 Invoice line net amount. The calculator computes this for top-level invoice lines.</summary>
    /// <remarks>
    /// <see langword="null"/> before the calculation, and on a <c>GROUP</c> or <c>INFORMATION</c> line that leaves it out. The
    /// writers refuse any other line without it.
    /// </remarks>
    public decimal? NetAmount { get; init; }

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

    /// <summary>
    /// BT-151 Invoiced item VAT category code (UNTDID 5305); part of BG-30. <see langword="null"/> only on a <c>GROUP</c> or
    /// <c>INFORMATION</c> line that leaves it out.
    /// </summary>
    public required string? VatCategoryCode { get; init; }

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
    /// <see cref="BaseAmount"/> and <see cref="Percentage"/> are given. On a billed line the calculator refuses an
    /// allowance or charge whose amount is still <see langword="null"/>. The writers refuse it on every line.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>BT-137 / BT-142 base amount.</summary>
    public decimal? BaseAmount { get; init; }

    /// <summary>BT-138 / BT-143 percentage.</summary>
    public decimal? Percentage { get; init; }

    /// <summary>BT-139 / BT-144 reason.</summary>
    public string? Reason { get; init; }

    /// <summary>BT-140 (UNTDID 5189) / BT-145 (UNTDID 7161) reason code.</summary>
    public string? ReasonCode { get; init; }

    /// <summary>BT-193 non-VAT tax code (UNTDID 5153) instead of BT-145, on an EXTENDED charge.</summary>
    public string? NonVatTaxCode { get; init; }

    /// <summary>BT-X-625 / BT-X-626 supplied line allowance or charge including VAT in Factur-X 1.10 EXTENDED.</summary>
    public decimal? AmountIncludingVat { get; init; }
}

/// <summary>BG-29 Price details.</summary>
public sealed record PriceDetails
{
    /// <summary>
    /// BT-146 applied item net price, after price discounts and charges and before VAT. <see langword="null"/> only on a
    /// <c>GROUP</c> or <c>INFORMATION</c> line that leaves it out.
    /// </summary>
    public required decimal? NetPrice { get; init; }

    /// <summary>
    /// BT-147 single item price discount. CII requires <see cref="GrossPrice"/>. Use <see cref="Adjustments"/>
    /// instead for multiple discounts, charges or additional discount details.
    /// </summary>
    public decimal? PriceDiscount { get; init; }

    /// <summary>BT-148 applied item gross price, before price discounts, charges and VAT.</summary>
    public decimal? GrossPrice { get; init; }

    /// <summary>BT-149 Item price base quantity.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>BT-150 Item price base quantity unit of measure code.</summary>
    public string? BaseQuantityUnitCode { get; init; }

    /// <summary>BT-147-00 / BT-X-302-00 adjustments to the applied gross price, in order, in Factur-X EXTENDED.</summary>
    public ValueList<PriceAdjustment> Adjustments { get; init; } = [];

    /// <summary>BT-X-621 applied gross price including VAT in Factur-X 1.10 EXTENDED.</summary>
    public decimal? GrossPriceIncludingVat { get; init; }

    /// <summary>BG-X-4 VAT on the applied item net price in Factur-X EXTENDED.</summary>
    public PriceVat? NetPriceVat { get; init; }

    /// <summary>BT-148-00 gross prices with a type (BT-X-617) in Factur-X 1.10 EXTENDED, in variation order.</summary>
    public ValueList<GrossPriceVariation> GrossPriceVariations { get; init; } = [];

    /// <summary>BT-146-00 net prices with a type (BT-X-618) in Factur-X 1.10 EXTENDED, in variation order.</summary>
    public ValueList<NetPriceVariation> NetPriceVariations { get; init; } = [];

    /// <summary>BT-X-623-00 supplied effective net price after line adjustments in Factur-X 1.10 EXTENDED.</summary>
    public EffectiveNetPrice? EffectiveNetPrice { get; init; }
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

    /// <summary>BG-X-84 Batches and serial numbers of the delivered pieces, in Factur-X EXTENDED.</summary>
    public ValueList<ItemInstance> Instances { get; init; } = [];

    /// <summary>BG-X-1 Products that the item consists of, in Factur-X EXTENDED. They change no quantity, price or total.</summary>
    public ValueList<ItemComponent> Components { get; init; } = [];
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
/// <param name="Name">BT-160 Item attribute name. Empty if the supplier gave only a <see cref="TypeCode"/>.</param>
/// <param name="Value">BT-161 Item attribute value. Empty if the supplier gave a <see cref="Measure"/> instead.</param>
/// <remarks>
/// EN 16931 has a name and a value. Factur-X EXTENDED also permits a code beside or instead of the name, and a measure instead
/// of the value. Raitung never turns one into the other.
/// </remarks>
public sealed record ItemProperty(string Name, string Value)
{
    /// <summary>BT-X-11 Code of the attribute (UNTDID 6313 or a Factur-X code), in Factur-X EXTENDED.</summary>
    public string? TypeCode { get; init; }

    /// <summary>
    /// BT-X-11-1 Code list of <see cref="TypeCode"/>, for example <c>7143</c>, in Factur-X 1.10 EXTENDED. Version 1.09.2 has no
    /// place for it.
    /// </summary>
    public string? TypeCodeListId { get; init; }

    /// <summary>BT-X-12 Measured value, in Factur-X EXTENDED.</summary>
    public decimal? Measure { get; init; }

    /// <summary>BT-X-12-0 Unit of <see cref="Measure"/> (UN/ECE Recommendation 20/21).</summary>
    public string? MeasureUnitCode { get; init; }
}
