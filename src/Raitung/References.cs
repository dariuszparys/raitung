using Raitung.CodeLists;

namespace Raitung;

/// <summary>A further object that an invoice line refers to, beside <see cref="InvoiceLineBase.ObjectIdentifier"/> (BT-128).</summary>
public sealed record LineObjectReference
{
    /// <summary>The identifier of the object, with its scheme (UNTDID 1153).</summary>
    public required Identifier Identifier { get; init; }

    /// <summary>
    /// The role of the reference (UNTDID 1001). 130 stands for an invoiced object, the only role that EN 16931 defines for a line.
    /// </summary>
    public string TypeCode { get; init; } = ReferencedDocumentTypeCodes.InvoicedObject;
}

/// <summary>BG-X-61 The quotation that an invoice is based on, in Factur-X EXTENDED.</summary>
public sealed record QuotationReference
{
    /// <summary>BT-X-403 Quotation identifier.</summary>
    public string? Id { get; init; }

    /// <summary>BT-X-404 Date of the quotation.</summary>
    public DateOnly? IssueDate { get; init; }
}

/// <summary>BG-X-47 The quotation, and the line in it, that an invoice line is based on, in Factur-X EXTENDED.</summary>
public sealed record LineQuotationReference
{
    /// <summary>BT-X-310 Quotation identifier.</summary>
    public string? Id { get; init; }

    /// <summary>BT-X-311 Line in the quotation.</summary>
    public string? LineId { get; init; }

    /// <summary>BT-X-312 Date of the quotation.</summary>
    public DateOnly? IssueDate { get; init; }
}
