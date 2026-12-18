namespace Raitung.Pdf;

/// <summary>The result of comparing one field of the invoice with the visible text of the PDF.</summary>
public enum PdfConsistencyOutcome
{
    /// <summary>A print form of the value occurs in the text.</summary>
    Found,

    /// <summary>No print form of the value occurs in the text.</summary>
    NotFound,

    /// <summary>
    /// The readable text shows a different IBAN or VAT identifier that is none of the invoice's own and no match for
    /// the expected value. When the report is not checkable, the expected value might also be present.
    /// </summary>
    Mismatch,

    /// <summary>
    /// The readable text does not establish the value. A visible glyph has no usable Unicode mapping, so the value
    /// could still be present.
    /// </summary>
    Unresolved,
}
