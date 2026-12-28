namespace Raitung;

/// <summary>BG-16 Payment instructions.</summary>
public sealed record PaymentInstructions
{
    /// <summary>
    /// BT-81 Payment means type code (UNTDID 4461), for example 58 (SEPA credit transfer) or 59 (SEPA direct debit).
    /// Empty only when a read document carries payment details (BT-83, BT-89, BT-90) without any payment means.
    /// </summary>
    public string? TypeCode { get; init; }

    /// <summary>BT-82 Payment means text.</summary>
    public string? TypeText { get; init; }

    /// <summary>BT-83 Remittance information.</summary>
    public string? RemittanceInformation { get; init; }

    /// <summary>BG-17 Credit transfers. In CII each account is a payment means of its own.</summary>
    public ValueList<CreditTransfer> CreditTransfers { get; init; } = [];

    /// <summary>BG-18 Payment card information.</summary>
    public PaymentCard? Card { get; init; }

    /// <summary>BG-19 Direct debit.</summary>
    public DirectDebit? DirectDebit { get; init; }
}

/// <summary>BG-17 Credit transfer.</summary>
/// <remarks>BT-84 is either an IBAN or a proprietary account identifier; CII has a separate element for each.</remarks>
public sealed record CreditTransfer
{
    /// <summary>BT-84 Payment account identifier, as an IBAN.</summary>
    public string? Iban { get; init; }

    /// <summary>BT-84 Payment account identifier, when it is not an IBAN.</summary>
    public string? ProprietaryId { get; init; }

    /// <summary>BT-85 Payment account name.</summary>
    public string? AccountName { get; init; }

    /// <summary>BT-86 Payment service provider identifier (BIC).</summary>
    public string? ServiceProviderIdentifier { get; init; }
}

/// <summary>BG-18 Payment card information.</summary>
public sealed record PaymentCard
{
    /// <summary>
    /// BT-87 Payment card primary account number (usually only the last digits). Empty when a CII document that was read
    /// gives none.
    /// </summary>
    public required string PrimaryAccountNumber { get; init; }

    /// <summary>BT-88 Payment card holder name.</summary>
    public string? HolderName { get; init; }

    /// <summary>
    /// The card network that UBL states, for example <c>VISA</c>, if it isn't <c>NA</c>. Null stands for <c>NA</c>, which the
    /// UBL writer supplies because the schema requires a network.
    /// </summary>
    /// <remarks>EN 16931 has no term for it, and CII has no place for it.</remarks>
    public string? NetworkId { get; init; }
}

/// <summary>BG-19 Direct debit.</summary>
public sealed record DirectDebit
{
    /// <summary>BT-89 Mandate reference identifier.</summary>
    public string? MandateReference { get; init; }

    /// <summary>BT-90 Bank assigned creditor identifier.</summary>
    public string? CreditorIdentifier { get; init; }

    /// <summary>
    /// The party that a UBL invoice names as the owner of <see cref="CreditorIdentifier"/>. Null means the usual place: the
    /// payee (BG-10) if the invoice has one, otherwise the seller. Reading UBL sets it only for another place. CII has one
    /// place for the identifier and no party.
    /// </summary>
    public CreditorIdentifierParty? CreditorIdentifierParty { get; init; }

    /// <summary>BT-91 Debited account identifier.</summary>
    public string? DebitedAccountIdentifier { get; init; }
}

/// <summary>The party beside which UBL gives the bank assigned creditor identifier (BT-90).</summary>
public enum CreditorIdentifierParty
{
    /// <summary>The seller.</summary>
    Seller,

    /// <summary>The payee.</summary>
    Payee,
}

/// <summary>BG-DEX-09 Third party payment on a UBL XRechnung extension invoice.</summary>
public sealed record ThirdPartyPayment
{
    /// <summary>BT-DEX-001 Third party payment type.</summary>
    public string? Type { get; init; }

    /// <summary>BT-DEX-002 Third party payment amount. This amount contributes to BT-115.</summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Currency of BT-DEX-002 when it differs from the invoice currency (BT-5).
    /// BR-DEX-14 requires the invoice currency, represented by <see langword="null"/>.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>BT-DEX-003 Third party payment description.</summary>
    public string? Description { get; init; }
}

/// <summary>A document level allowance (BG-20) or charge (BG-21).</summary>
public sealed record DocumentAllowanceCharge
{
    /// <summary>
    /// BT-92 / BT-99 amount. Computed by <see cref="Calculation.InvoiceCalculator"/> when
    /// <see cref="BaseAmount"/> and <see cref="Percentage"/> are given. The writers refuse an allowance or charge
    /// whose amount is still <see langword="null"/>, and so does the calculator, except for MINIMUM and BASIC WL invoices,
    /// which it returns unchanged.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>BT-93 / BT-100 base amount.</summary>
    public decimal? BaseAmount { get; init; }

    /// <summary>BT-94 / BT-101 percentage.</summary>
    public decimal? Percentage { get; init; }

    /// <summary>BT-95 / BT-102 VAT category code (UNTDID 5305).</summary>
    public string? VatCategoryCode { get; init; }

    /// <summary>BT-96 / BT-103 VAT rate.</summary>
    public decimal? VatRate { get; init; }

    /// <summary>BT-173 / BT-175 VAT exemption reason for an EXTENDED allowance or charge.</summary>
    public string? VatExemptionReason { get; init; }

    /// <summary>BT-174 / BT-176 VAT exemption reason code for an EXTENDED allowance or charge.</summary>
    public string? VatExemptionReasonCode { get; init; }

    /// <summary>BT-97 / BT-104 reason.</summary>
    public string? Reason { get; init; }

    /// <summary>BT-98 (UNTDID 5189) / BT-105 (UNTDID 7161) reason code.</summary>
    public string? ReasonCode { get; init; }

    /// <summary>BT-177 non-VAT tax code (UNTDID 5153) instead of BT-105, on an EXTENDED charge.</summary>
    public string? NonVatTaxCode { get; init; }

    /// <summary>BT-X-627 / BT-X-628 supplied allowance or charge including VAT in Factur-X 1.10 EXTENDED.</summary>
    public decimal? AmountIncludingVat { get; init; }
}

/// <summary>BG-22 Document totals.</summary>
public sealed record DocumentTotals
{
    /// <summary>BT-106 Sum of invoice line net amounts. Absent in Factur-X MINIMUM.</summary>
    public decimal? LineNetTotal { get; init; }

    /// <summary>BT-107 Sum of allowances on document level.</summary>
    public decimal? AllowanceTotal { get; init; }

    /// <summary>BT-108 Sum of charges on document level.</summary>
    public decimal? ChargeTotal { get; init; }

    /// <summary>BT-109 Invoice total amount without VAT.</summary>
    public decimal TaxExclusiveTotal { get; init; }

    /// <summary>BT-110 Invoice total VAT amount.</summary>
    public decimal? VatTotal { get; init; }

    /// <summary>BT-111 Invoice total VAT amount in accounting currency (BT-6).</summary>
    public decimal? VatTotalInAccountingCurrency { get; init; }

    /// <summary>BT-112 Invoice total amount with VAT.</summary>
    public decimal TaxInclusiveTotal { get; init; }

    /// <summary>BT-113 Paid amount.</summary>
    public decimal? PrepaidAmount { get; init; }

    /// <summary>BT-114 Rounding amount.</summary>
    public decimal? RoundingAmount { get; init; }

    /// <summary>BT-115 Amount due for payment.</summary>
    public decimal AmountDue { get; init; }
}

/// <summary>BG-23 VAT breakdown, one per VAT category and rate.</summary>
public sealed record VatBreakdown
{
    /// <summary>BT-116 VAT category taxable amount.</summary>
    public decimal? TaxableAmount { get; init; }

    /// <summary>BT-X-629 taxable amount including VAT for this breakdown in Factur-X 1.10 EXTENDED.</summary>
    public decimal? TaxableAmountIncludingVat { get; init; }

    /// <summary>BT-117 VAT category tax amount.</summary>
    public decimal? TaxAmount { get; init; }

    /// <summary>BT-118 VAT category code (UNTDID 5305).</summary>
    public required string CategoryCode { get; init; }

    /// <summary>BT-119 VAT category rate.</summary>
    public decimal? Rate { get; init; }

    /// <summary>BT-120 VAT exemption reason text.</summary>
    public string? ExemptionReason { get; init; }

    /// <summary>BT-121 VAT exemption reason code (VATEX).</summary>
    public string? ExemptionReasonCode { get; init; }
}
