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
    /// the invoice does not have is not listed, nor BT-115 when it equals BT-112. Empty when the comparison could
    /// not run. A comparison with unresolved glyphs or image-only pages keeps its checks even when the status is
    /// <see cref="PdfConsistencyStatus.NotCheckable"/>.
    /// </summary>
    public ValueList<PdfConsistencyCheck> Checks { get; init; } = [];

    /// <summary>
    /// The 1-based pages on which the reader encountered visible glyphs without a usable Unicode mapping, in page
    /// order. A <see cref="PdfConsistencyStatus.Consistent"/> report can have such pages when the readable text
    /// establishes every warning-tier value. Empty if the page text was never read.
    /// </summary>
    public ValueList<int> UnresolvedGlyphPages { get; init; } = [];

    /// <summary>
    /// Sentences for people explaining why the PDF is not checkable or which pages have unresolved glyphs or
    /// show images without text.
    /// </summary>
    public ValueList<string> Notices { get; init; } = [];

    /// <summary>Tells whether the status is <see cref="PdfConsistencyStatus.Consistent"/>.</summary>
    public bool IsConsistent => Status == PdfConsistencyStatus.Consistent;

    /// <summary>The checks whose outcome is not <see cref="PdfConsistencyOutcome.Found"/>, of any severity.</summary>
    public ValueList<PdfConsistencyCheck> Findings => [.. Checks.Where(x => x.Outcome != PdfConsistencyOutcome.Found)];
}
