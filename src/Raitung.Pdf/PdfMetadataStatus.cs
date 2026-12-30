namespace Raitung.Pdf;

/// <summary>The verdict of <see cref="HybridPdf.CheckMetadata(byte[])"/>.</summary>
public enum PdfMetadataStatus
{
    /// <summary>Every warning-tier label is present and fits the invoice XML.</summary>
    Consistent,

    /// <summary>At least one warning-tier label contradicts the invoice XML or the attachment.</summary>
    Contradictory,

    /// <summary>Nothing contradicts the invoice, but a warning-tier label is missing or could not be assessed.</summary>
    Incomplete,

    /// <summary>The PDF has no invoice attachment, or several that cannot be told apart.</summary>
    NotCheckable,
}
