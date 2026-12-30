namespace Raitung.Pdf;

/// <summary>The check of one label of a hybrid PDF.</summary>
public sealed record PdfMetadataCheck
{
    /// <summary>The label.</summary>
    public required PdfMetadataField Field { get; init; }

    /// <summary>What the check found.</summary>
    public required PdfMetadataOutcome Outcome { get; init; }

    /// <summary>
    /// <see cref="IssueSeverity.Warning"/> when the outcome counts for <see cref="PdfMetadataReport.Status"/>;
    /// <see cref="IssueSeverity.Information"/> for the XMP version, a level that is only spelled differently, and a relationship
    /// that is allowed in some countries.
    /// </summary>
    public required IssueSeverity Severity { get; init; }

    /// <summary>The expected value, or <see langword="null"/> when none could be determined.</summary>
    public string? Expected { get; init; }

    /// <summary>
    /// The value in the PDF, or <see langword="null"/> when it has none. Several different values are separated by <c>", "</c>.
    /// </summary>
    public string? Actual { get; init; }

    /// <summary>A description for people; <see langword="null"/> for a match. It does not repeat <see cref="Actual"/>.</summary>
    public string? Message { get; init; }
}
