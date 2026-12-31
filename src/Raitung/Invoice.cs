using Raitung.CodeLists;

namespace Raitung;

/// <summary>
/// An invoice or credit note in the EN 16931 semantic model (BG-0). The model is independent of any syntax;
/// <c>Raitung.Cii</c> writes and reads it as UN/CEFACT CII.
/// </summary>
/// <remarks>
/// Nullability follows what the bundled XSD allows, not what the EN 16931 business rules demand: a term that the
/// schema may omit is nullable here even if a business rule makes it mandatory, so that a schema-valid document can
/// always be read and its rule violations reported. Totals (BG-22), the VAT breakdown (BG-23) and line net amounts
/// (BT-131) are stored, not derived; <see cref="Calculation.InvoiceCalculator"/> computes them.
/// </remarks>
public sealed record Invoice
{
    /// <summary>BT-1 Invoice number.</summary>
    public required string Number { get; init; }

    /// <summary>BT-2 Invoice issue date.</summary>
    public required DateOnly IssueDate { get; init; }

    /// <summary>BT-3 Invoice type code (UNTDID 1001), for example 380 (invoice) or 381 (credit note).</summary>
    public string TypeCode { get; init; } = InvoiceTypeCodes.CommercialInvoice;

    /// <summary>BT-5 Invoice currency code (ISO 4217).</summary>
    public required string CurrencyCode { get; init; }

    /// <summary>BT-6 VAT accounting currency code (ISO 4217), when it differs from the invoice currency.</summary>
    public string? VatAccountingCurrencyCode { get; init; }

    /// <summary>BT-7 Value added tax point date.</summary>
    public DateOnly? VatPointDate { get; init; }

    /// <summary>BT-8 Value added tax point date code (in CII: UNTDID 2475, for example 5, 29 or 72).</summary>
    public string? VatPointDateCode { get; init; }

    /// <summary>BT-9 Payment due date.</summary>
    public DateOnly? PaymentDueDate { get; init; }

    /// <summary>BT-10 Buyer reference (in Germany, for example, the Leitweg-ID).</summary>
    public string? BuyerReference { get; init; }

    /// <summary>BT-11 Project reference.</summary>
    public ProjectReference? Project { get; init; }

    /// <summary>BT-12 Contract reference.</summary>
    public string? ContractReference { get; init; }

    /// <summary>BT-13 Purchase order reference.</summary>
    public string? PurchaseOrderReference { get; init; }

    /// <summary>BT-14 Sales order reference.</summary>
    public string? SalesOrderReference { get; init; }

    /// <summary>BT-15 Receiving advice reference.</summary>
    public string? ReceivingAdviceReference { get; init; }

    /// <summary>BT-16 Despatch advice reference.</summary>
    public string? DespatchAdviceReference { get; init; }

    /// <summary>BT-17 Tender or lot reference.</summary>
    public string? TenderOrLotReference { get; init; }

    /// <summary>BT-18 Invoiced object identifier, with its scheme (UNTDID 1153).</summary>
    public Identifier? InvoicedObjectIdentifier { get; init; }

    /// <summary>
    /// Further invoiced objects, beside <see cref="InvoicedObjectIdentifier"/>, in document order. EN 16931 defines one (BT-18);
    /// Factur-X EXTENDED permits several.
    /// </summary>
    /// <remarks>
    /// The CII reader takes the last object as BT-18 and the UBL reader the first, and the writers put it back there. Setting
    /// <see cref="InvoicedObjectIdentifier"/> replaces only that object. If it is null, the last or first object here takes
    /// its place when the invoice is read again.
    /// </remarks>
    public ValueList<Identifier> AdditionalInvoicedObjectIdentifiers { get; init; } = [];

    /// <summary>BG-X-61 Quotation in Factur-X EXTENDED.</summary>
    public QuotationReference? Quotation { get; init; }

    /// <summary>BT-19 Buyer accounting reference.</summary>
    public string? BuyerAccountingReference { get; init; }

    /// <summary>
    /// BT-20 Payment terms. <see cref="XRechnung.XRechnungSkonto"/> writes and reads the cash discounts of an XRechnung in this text.
    /// </summary>
    public string? PaymentTerms { get; init; }

    /// <summary>BG-1 Invoice notes.</summary>
    public ValueList<Note> Notes { get; init; } = [];

    /// <summary>BT-23 Business process type.</summary>
    public string? BusinessProcessType { get; init; }

    /// <summary>BT-24 Specification identifier; see <see cref="InvoiceProfiles"/>.</summary>
    public string SpecificationIdentifier { get; init; } = InvoiceProfiles.En16931.SpecificationIdentifier;

    /// <summary>BG-3 Preceding invoice references.</summary>
    public ValueList<PrecedingInvoiceReference> PrecedingInvoices { get; init; } = [];

    /// <summary>BG-4 Seller.</summary>
    public required Party Seller { get; init; }

    /// <summary>BG-7 Buyer.</summary>
    public required Party Buyer { get; init; }

    /// <summary>BG-X-36 Invoicee in Factur-X EXTENDED: the party that receives the invoice, when it is not the buyer.</summary>
    public ExtendedParty? Invoicee { get; init; }

    /// <summary>BG-X-73 Payer in Factur-X EXTENDED: the party that pays, when it is not the buyer.</summary>
    /// <remarks>The account to debit (BT-91) is part of <see cref="PaymentInstructions"/>.</remarks>
    public ExtendedParty? Payer { get; init; }

    /// <summary>BT-X-204 Reference that the issuer of the invoice gave it, in Factur-X EXTENDED.</summary>
    /// <remarks>The remittance information that the buyer states with the payment is BT-83.</remarks>
    public string? InvoiceIssuerReference { get; init; }

    /// <summary>BG-X-41 Exchange rate for the VAT accounting currency in Factur-X EXTENDED. It changes no total.</summary>
    public CurrencyExchange? CurrencyExchange { get; init; }

    /// <summary>BG-10 Payee, when different from the seller.</summary>
    public Payee? Payee { get; init; }

    /// <summary>BG-11 Seller tax representative party.</summary>
    public TaxRepresentative? TaxRepresentative { get; init; }

    /// <summary>BG-13 Delivery information.</summary>
    public Delivery? Delivery { get; init; }

    /// <summary>
    /// BG-14 Invoicing period. The semantic model places it inside BG-13; it is kept on the invoice because CII and
    /// UBL carry it at document level, independent of any delivery.
    /// </summary>
    public Period? InvoicingPeriod { get; init; }

    /// <summary>BG-16 Payment instructions.</summary>
    public PaymentInstructions? PaymentInstructions { get; init; }

    /// <summary>BG-DEX-09 Third party payments, added to the amount due on an XRechnung extension invoice.</summary>
    public ValueList<ThirdPartyPayment> ThirdPartyPayments { get; init; } = [];

    /// <summary>BG-20 Document level allowances.</summary>
    public ValueList<DocumentAllowanceCharge> Allowances { get; init; } = [];

    /// <summary>BG-21 Document level charges.</summary>
    public ValueList<DocumentAllowanceCharge> Charges { get; init; } = [];

    /// <summary>BG-X-42 logistics service charges in Factur-X EXTENDED, included once in BT-108.</summary>
    public ValueList<LogisticsServiceCharge> LogisticsServiceCharges { get; init; } = [];

    /// <summary>BG-X-45 advance payments in Factur-X EXTENDED, the details behind BT-113. They change no total.</summary>
    public ValueList<AdvancePayment> AdvancePayments { get; init; } = [];

    /// <summary>BG-22 Document totals. Filled in by <see cref="Calculation.InvoiceCalculator"/>.</summary>
    public DocumentTotals Totals { get; init; } = new();

    /// <summary>BG-23 VAT breakdown. Filled in by <see cref="Calculation.InvoiceCalculator"/>.</summary>
    public ValueList<VatBreakdown> VatBreakdown { get; init; } = [];

    /// <summary>BG-24 Additional supporting documents.</summary>
    public ValueList<SupportingDocument> SupportingDocuments { get; init; } = [];

    /// <summary>BG-25 Invoice lines.</summary>
    public ValueList<InvoiceLine> Lines { get; init; } = [];
}

/// <summary>An identifier with an optional identification scheme.</summary>
/// <param name="Value">The identifier.</param>
/// <param name="SchemeId">The scheme identifier, for example an ISO 6523 ICD or an EAS code.</param>
public sealed record Identifier(string Value, string? SchemeId = null);

/// <summary>BG-1 Invoice note.</summary>
public sealed record Note
{
    /// <summary>BT-22 Invoice note. Empty for a note without content in a CII document that was read.</summary>
    public required string Text { get; init; }

    /// <summary>BT-21 Invoice note subject code (UNTDID 4451).</summary>
    public string? SubjectCode { get; init; }
}

/// <summary>BT-11 Project reference.</summary>
public sealed record ProjectReference
{
    /// <summary>The name CII requires next to the project identifier when none is given.</summary>
    public const string DefaultName = "Project reference";

    /// <summary>BT-11 Project reference.</summary>
    public required string Id { get; init; }

    /// <summary>The project name. EN 16931 has no term for it, but CII requires one.</summary>
    public string Name { get; init; } = DefaultName;
}

/// <summary>BG-3 Preceding invoice reference.</summary>
public sealed record PrecedingInvoiceReference
{
    /// <summary>BT-25 Preceding invoice reference.</summary>
    public string? Number { get; init; }

    /// <summary>BT-26 Preceding invoice issue date.</summary>
    public DateOnly? IssueDate { get; init; }
}

/// <summary>A period with optional start and end dates (BG-14, BG-26).</summary>
public sealed record Period
{
    /// <summary>BT-73 / BT-134 start date.</summary>
    public DateOnly? Start { get; init; }

    /// <summary>BT-74 / BT-135 end date.</summary>
    public DateOnly? End { get; init; }
}

/// <summary>BG-24 Additional supporting document.</summary>
public sealed record SupportingDocument
{
    /// <summary>BT-122 Supporting document reference.</summary>
    public string? Reference { get; init; }

    /// <summary>BT-123 Supporting document description.</summary>
    public string? Description { get; init; }

    /// <summary>BT-124 External document location.</summary>
    public string? ExternalLocation { get; init; }

    /// <summary>BT-125 Attached document.</summary>
    public Attachment? Attachment { get; init; }
}

/// <summary>BT-125 Attached document, with its MIME code and file name.</summary>
public sealed record Attachment
{
    /// <summary>
    /// The MIME code, for example <c>application/pdf</c>. Empty when a CII document that was read gives none.
    /// </summary>
    public required string MimeCode { get; init; }

    /// <summary>The file name. Empty when a CII document that was read gives none.</summary>
    public required string FileName { get; init; }

    /// <summary>The binary content.</summary>
    public required ReadOnlyMemory<byte> Content { get; init; }

    /// <summary>Compares MIME code, file name and content byte by byte.</summary>
    /// <param name="other">The other attachment.</param>
    /// <returns><see langword="true"/> when all three are equal.</returns>
    public bool Equals(Attachment? other) =>
        other is not null
        && MimeCode == other.MimeCode
        && FileName == other.FileName
        && Content.Span.SequenceEqual(other.Content.Span);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(MimeCode);
        hash.Add(FileName);
        hash.AddBytes(Content.Span);
        return hash.ToHashCode();
    }
}
