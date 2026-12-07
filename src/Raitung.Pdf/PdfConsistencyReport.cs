namespace Raitung.Pdf;

/// <summary>The result of <see cref="HybridPdf.CheckConsistency(byte[])"/>. The same input gives an equal report.</summary>
public sealed record PdfConsistencyReport
{
    /// <summary>
    /// <see cref="PdfConsistencyStatus.NotCheckable"/> when a reason applies; otherwise
    /// <see cref="PdfConsistencyStatus.Inconsistent"/> when a check of severity <see cref="IssueSeverity.Warning"/> is
    /// not <see cref="PdfConsistencyOutcome.Found"/>; otherwise <see cref="PdfConsistencyStatus.Consistent"/>.
    /// </summary>
    public required PdfConsistencyStatus Status { get; init; }

    /// <summary>Why the PDF could not be compared; <see langword="null"/> unless the status is not checkable.</summary>
    public PdfConsistencyNotCheckableReason? NotCheckableReason { get; init; }

    /// <summary>
    /// Every field compared, in the order BT-1, BT-2, BT-9, BT-31, BT-48, BT-84, BT-109, BT-110, BT-112, BT-115. A field
    /// the invoice does not have is not listed, nor BT-115 when it equals BT-112. Empty when the status is not
    /// checkable, except when the comparison ran and a value was missing while a page is image-only.
    /// </summary>
    public ValueList<PdfConsistencyCheck> Checks { get; init; } = [];

    /// <summary>
    /// Sentences for people: why the PDF is not checkable, and which pages show images without text and were therefore
    /// not compared.
    /// </summary>
    public ValueList<string> Notices { get; init; } = [];

    /// <summary>Tells whether the status is <see cref="PdfConsistencyStatus.Consistent"/>.</summary>
    public bool IsConsistent => Status == PdfConsistencyStatus.Consistent;

    /// <summary>The checks whose outcome is not <see cref="PdfConsistencyOutcome.Found"/>, of any severity.</summary>
    public ValueList<PdfConsistencyCheck> Findings => [.. Checks.Where(x => x.Outcome != PdfConsistencyOutcome.Found)];
}
