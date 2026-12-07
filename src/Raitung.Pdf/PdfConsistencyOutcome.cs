namespace Raitung.Pdf;

/// <summary>The result of comparing one field of the invoice with the visible text of the PDF.</summary>
public enum PdfConsistencyOutcome
{
    /// <summary>A print form of the value occurs in the text.</summary>
    Found,

    /// <summary>No print form of the value occurs in the text.</summary>
    NotFound,

    /// <summary>
    /// No print form of the value occurs, and the text shows a different value of the same kind (an IBAN or a VAT
    /// identifier) that is none of the invoice's own.
    /// </summary>
    Mismatch,
}
