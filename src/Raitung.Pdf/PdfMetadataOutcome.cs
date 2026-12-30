namespace Raitung.Pdf;

/// <summary>The result of checking one label of a hybrid PDF.</summary>
public enum PdfMetadataOutcome
{
    /// <summary>The label has the expected value.</summary>
    Match,

    /// <summary>The label has another value, or states several.</summary>
    Mismatch,

    /// <summary>The PDF does not have the label.</summary>
    Missing,

    /// <summary>The label cannot be judged, for example because the profile is unknown or the rules differ by country.</summary>
    NotAssessed,
}
