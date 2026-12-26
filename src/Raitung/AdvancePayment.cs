namespace Raitung;

/// <summary>BG-X-45 a payment received before the invoice was issued, in Factur-X EXTENDED.</summary>
/// <remarks>It is evidence for a part of the paid amount (BT-113). Raitung never adds it to a total.</remarks>
public sealed record AdvancePayment
{
    /// <summary>BT-X-291 amount received, including VAT.</summary>
    public required decimal Amount { get; init; }

    /// <summary>BT-X-292 date on which the payment was received.</summary>
    public DateOnly? ReceivedDate { get; init; }

    /// <summary>BG-X-46 taxes included in the payment. Factur-X requires at least one.</summary>
    public ValueList<AdvancePaymentTax> Taxes { get; init; } = [];

    /// <summary>The invoice that requested the payment (BT-X-558 to BT-X-560).</summary>
    public AdvancePaymentInvoice? Invoice { get; init; }
}

/// <summary>BG-X-46 a tax included in an advance payment.</summary>
public sealed record AdvancePaymentTax
{
    /// <summary>BT-X-293 tax amount. Factur-X requires it.</summary>
    public decimal? TaxAmount { get; init; }

    /// <summary>BT-X-294 tax type (UNTDID 5153).</summary>
    public string? TypeCode { get; init; } = "VAT";

    /// <summary>BT-X-295 VAT exemption reason.</summary>
    public string? ExemptionReason { get; init; }

    /// <summary>BT-X-296 VAT category code. Factur-X requires it.</summary>
    public string? CategoryCode { get; init; }

    /// <summary>BT-X-297 VAT exemption reason code.</summary>
    public string? ExemptionReasonCode { get; init; }

    /// <summary>BT-X-298 VAT rate.</summary>
    public decimal? Rate { get; init; }
}

/// <summary>The invoice that an advance payment belongs to.</summary>
public sealed record AdvancePaymentInvoice
{
    /// <summary>BT-X-558 invoice number. Factur-X requires it.</summary>
    public string? Number { get; init; }

    /// <summary>BT-X-559 document type code (UNTDID 1001), such as 386 for a prepayment invoice.</summary>
    public string? TypeCode { get; init; }

    /// <summary>BT-X-560 issue date.</summary>
    public DateOnly? IssueDate { get; init; }
}
