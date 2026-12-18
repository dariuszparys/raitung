namespace Raitung;

/// <summary>BT-147-00 price discount or BT-X-302-00 price charge in Factur-X EXTENDED, before line adjustments.</summary>
public sealed record PriceAdjustment
{
    /// <summary>BT-147-02 / BT-X-302-02. True for a charge or non-VAT tax, false for a discount.</summary>
    public required bool IsCharge { get; init; }

    /// <summary>BT-147 / BT-X-302 supplied amount on the gross price basis, excluding VAT.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-X-34 / BT-X-300 percentage.</summary>
    public decimal? Percentage { get; init; }

    /// <summary>BT-X-35 / BT-X-301 base amount.</summary>
    public decimal? BaseAmount { get; init; }

    /// <summary>BT-X-313 discount reason code (5189) or BT-X-314 charge reason code (7161).</summary>
    public string? ReasonCode { get; init; }

    /// <summary>BT-X-616 non-VAT tax code (UNTDID 5153) instead of BT-X-314, for a charge.</summary>
    public string? NonVatTaxCode { get; init; }

    /// <summary>BT-X-36 / BT-X-303 reason text.</summary>
    public string? Reason { get; init; }

    /// <summary>BT-X-620 / BT-X-622 supplied discount or charge including VAT in Factur-X 1.10.</summary>
    public decimal? AmountIncludingVat { get; init; }
}

/// <summary>BG-X-4 VAT on an item net price (BT-X-38 is always VAT) in Factur-X EXTENDED.</summary>
public sealed record PriceVat
{
    /// <summary>BT-X-37 VAT amount alone.</summary>
    public decimal? TaxAmount { get; init; }

    /// <summary>BT-X-39 VAT exemption reason.</summary>
    public string? ExemptionReason { get; init; }

    /// <summary>BT-X-40 VAT category code.</summary>
    public string? CategoryCode { get; init; }

    /// <summary>BT-X-41 VAT exemption reason code.</summary>
    public string? ExemptionReasonCode { get; init; }

    /// <summary>BT-X-42 VAT rate.</summary>
    public decimal? Rate { get; init; }

    /// <summary>BT-X-619 item net price including VAT on the same basis as BT-146, in Factur-X 1.10.</summary>
    public decimal? PriceIncludingVat { get; init; }
}

/// <summary>BT-148-00 an old or new gross price in Factur-X 1.10 EXTENDED.</summary>
public sealed record GrossPriceVariation
{
    /// <summary>BT-X-617 gross price type. See <see cref="CodeLists.PriceTypeCodes"/>.</summary>
    public required string TypeCode { get; init; }

    /// <summary>BT-148 item gross price before adjustments and VAT.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-149-1 gross price base quantity.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>BT-150-1 gross price base quantity unit code.</summary>
    public string? BaseQuantityUnitCode { get; init; }

    /// <summary>BT-147-00 / BT-X-302-00 adjustments to this gross price, in order.</summary>
    public ValueList<PriceAdjustment> Adjustments { get; init; } = [];

    /// <summary>BT-X-621 item gross price including VAT.</summary>
    public decimal? PriceIncludingVat { get; init; }
}

/// <summary>BT-146-00 an old or new net price in Factur-X 1.10 EXTENDED.</summary>
public sealed record NetPriceVariation
{
    /// <summary>BT-X-618 net price type. See <see cref="CodeLists.PriceTypeCodes"/>.</summary>
    public required string TypeCode { get; init; }

    /// <summary>BT-146 item net price after price adjustments and before VAT.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-149 net price base quantity.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>BT-150 net price base quantity unit code.</summary>
    public string? BaseQuantityUnitCode { get; init; }

    /// <summary>BG-X-4 VAT on this net price.</summary>
    public PriceVat? Vat { get; init; }
}

/// <summary>BT-X-623-00 effective net price after line adjustments in Factur-X 1.10 EXTENDED.</summary>
public sealed record EffectiveNetPrice
{
    /// <summary>BT-X-623 effective net price, for information only.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-X-624 effective price base quantity.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>BT-X-624-1 effective price base quantity unit code.</summary>
    public string? BaseQuantityUnitCode { get; init; }
}

/// <summary>BG-X-42 logistics service charge in Factur-X EXTENDED.</summary>
public sealed record LogisticsServiceCharge
{
    /// <summary>BT-X-271 service description.</summary>
    public required string Description { get; init; }

    /// <summary>BT-X-272 service charge amount excluding VAT.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-X-273-00 taxes on this charge. Calculation needs one unambiguous VAT assignment.</summary>
    public required ValueList<LogisticsChargeVat> Taxes { get; init; }
}

/// <summary>BT-X-273-00 VAT on a logistics service charge (BT-X-273-0 is VAT).</summary>
public sealed record LogisticsChargeVat
{
    /// <summary>BT-X-273 VAT category code.</summary>
    public required string CategoryCode { get; init; }

    /// <summary>BT-X-274 VAT rate.</summary>
    public decimal? Rate { get; init; }

    /// <summary>BT-X-591 VAT exemption reason.</summary>
    public string? ExemptionReason { get; init; }

    /// <summary>BT-X-592 VAT exemption reason code.</summary>
    public string? ExemptionReasonCode { get; init; }

    /// <summary>BT-X-630 supplied logistics charge including VAT in Factur-X 1.10.</summary>
    public decimal? AmountIncludingVat { get; init; }
}
