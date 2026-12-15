namespace Raitung.Pdf;

/// <summary>A change to one indirect PDF object in the appended carrier repair revision.</summary>
/// <param name="Kind">The repair applied to the object.</param>
/// <param name="ObjectNumber">The PDF object number.</param>
/// <param name="Generation">The PDF object generation number.</param>
/// <param name="Page">The first one-based page where the object was observed, or <see langword="null"/> when unknown.
/// For fonts this is the first page where the font paints or clips text.</param>
public sealed record PdfAppliedRepair(PdfRepairs Kind, int ObjectNumber, int Generation, int? Page)
{
    /// <summary>The carrier's BaseFont name for an embedded font, or <see langword="null"/> for other repairs.</summary>
    public string? BaseFont { get; init; }
}
