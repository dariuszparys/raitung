namespace Raitung.Pdf;

/// <summary>The result of <see cref="HybridPdf.CheckMetadata(byte[])"/>. The same input gives an equal report.</summary>
/// <remarks>
/// The report compares how the PDF labels its invoice with the invoice XML. It says nothing about the validity of the XML,
/// the visible text of the pages or PDF/A conformance.
/// </remarks>
public sealed record PdfMetadataReport
{
    /// <summary>
    /// <see cref="PdfMetadataStatus.NotCheckable"/> when no invoice could be selected; otherwise
    /// <see cref="PdfMetadataStatus.Contradictory"/> when a check of severity <see cref="IssueSeverity.Warning"/> is a
    /// <see cref="PdfMetadataOutcome.Mismatch"/>; otherwise <see cref="PdfMetadataStatus.Incomplete"/> when one is
    /// <see cref="PdfMetadataOutcome.Missing"/> or <see cref="PdfMetadataOutcome.NotAssessed"/>; otherwise
    /// <see cref="PdfMetadataStatus.Consistent"/>.
    /// </summary>
    public required PdfMetadataStatus Status { get; init; }

    /// <summary>The selected attachment name, or <see langword="null"/> if no invoice was selected.</summary>
    public string? AttachmentName { get; init; }

    /// <summary>One name per competing invoice attachment. Empty unless several could not be distinguished.</summary>
    public ValueList<string> CompetingFileNames { get; init; } = [];

    /// <summary>
    /// The specification identifier (BT-24) of the selected XML, or <see langword="null"/> when it has none or is not a
    /// well-formed CII invoice.
    /// </summary>
    public string? SpecificationIdentifier { get; init; }

    /// <summary>One check per <see cref="PdfMetadataField"/>, in the order of its values. Empty when not checkable.</summary>
    public ValueList<PdfMetadataCheck> Checks { get; init; } = [];

    /// <summary>Sentences for people about the whole PDF, such as why it is not checkable.</summary>
    public ValueList<string> Notices { get; init; } = [];

    /// <summary>The checks whose outcome is not <see cref="PdfMetadataOutcome.Match"/>, of any severity.</summary>
    public ValueList<PdfMetadataCheck> Findings => [.. Checks.Where(x => x.Outcome != PdfMetadataOutcome.Match)];
}
