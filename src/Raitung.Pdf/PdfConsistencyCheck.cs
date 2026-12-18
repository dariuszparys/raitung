namespace Raitung.Pdf;

/// <summary>The comparison of one field of the invoice with the visible text of the PDF.</summary>
public sealed record PdfConsistencyCheck
{
    /// <summary>The EN 16931 business term, for example <c>BT-112</c>.</summary>
    public required string Term { get; init; }

    /// <summary>The term's name, for example <c>Invoice total amount with VAT</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the value was found, not found, unresolved, or a different value was found.</summary>
    public required PdfConsistencyOutcome Outcome { get; init; }

    /// <summary>
    /// The field's tier: <see cref="IssueSeverity.Warning"/> for the invoice number (BT-1), the seller VAT identifier
    /// (BT-31), the IBAN (BT-84), and the total with VAT (BT-112) when the currency is EUR;
    /// <see cref="IssueSeverity.Information"/> for the others. Only a warning-tier field whose outcome is not
    /// <see cref="PdfConsistencyOutcome.Found"/> makes the report <see cref="PdfConsistencyStatus.Inconsistent"/>, or
    /// <see cref="PdfConsistencyStatus.NotCheckable"/> when unresolved glyphs or an image-only page could hide it.
    /// </summary>
    public required IssueSeverity Severity { get; init; }

    /// <summary>
    /// The value as the invoice states it, formatted with the invariant culture: strings as written, dates as
    /// <c>yyyy-MM-dd</c>, amounts with the decimals of the model. For BT-84, every IBAN of the credit transfers,
    /// separated by <c>", "</c>.
    /// </summary>
    public required string XmlValue { get; init; }

    /// <summary>
    /// The finding's identifier, <c>PDF-&lt;term&gt;-NOTFOUND</c>, <c>PDF-&lt;term&gt;-MISMATCH</c> or
    /// <c>PDF-&lt;term&gt;-UNRESOLVED</c>, for example
    /// <c>PDF-BT-112-NOTFOUND</c>; <see langword="null"/> when <see cref="Outcome"/> is
    /// <see cref="PdfConsistencyOutcome.Found"/>.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>A description for people; <see langword="null"/> when the value was found.</summary>
    public string? Message { get; init; }

    /// <summary>
    /// For <see cref="PdfConsistencyOutcome.Mismatch"/>, the different value the PDF shows, without spaces or dots;
    /// otherwise <see langword="null"/>.
    /// </summary>
    public string? PdfValue { get; init; }

    /// <summary>
    /// The 1-based page: where the value was first found, or where <see cref="PdfValue"/> stands;
    /// <see langword="null"/> when the value was not found.
    /// </summary>
    public int? Page { get; init; }
}
