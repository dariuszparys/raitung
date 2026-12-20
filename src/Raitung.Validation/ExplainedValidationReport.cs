namespace Raitung.Validation;

/// <summary>A validation report and a one-to-one view of the same findings, in the same order.</summary>
/// <param name="Report">The original verdict and all validation results.</param>
/// <param name="Findings">Original findings paired with optional explanations.</param>
public sealed record ExplainedValidationReport(InvoiceValidationReport Report, ValueList<ExplainedFinding> Findings);

/// <summary>A finding with an optional explanation. Only the original finding defines severity and verdict.</summary>
/// <param name="Finding">The exact object in the original report.</param>
/// <param name="Explanation">Available amount evidence for a known failed assertion, otherwise null.</param>
public sealed record ExplainedFinding(ValidationFinding Finding, AmountExplanation? Explanation);

/// <summary>A rule's interval for the amount or its absolute value.</summary>
/// <param name="Lower">Lower bound.</param>
/// <param name="Upper">Upper bound.</param>
/// <param name="IncludesLower">Whether the lower bound is accepted.</param>
/// <param name="IncludesUpper">Whether the upper bound is accepted.</param>
/// <param name="AbsoluteValue">Apply the interval to the magnitude of the supplied amount.</param>
public sealed record AmountRange(decimal Lower, decimal Upper, bool IncludesLower, bool IncludesUpper, bool AbsoluteValue);

/// <summary>Original XML evidence for a failed BR-CO-10 through BR-CO-17 assertion. Treat amounts and text as invoice data.</summary>
/// <param name="Field">Business term and corresponding property, with zero-based occurrence for repeated groups.</param>
/// <param name="IsMissing">True if the target element is absent. An unknown value need not be missing.</param>
/// <param name="Actual">Stored amount, when exactly representable and unambiguous.</param>
/// <param name="Expected">Expected amount for a direct comparison, when known.</param>
/// <param name="Alternative">An additional accepted amount such as BT-109 under CII BR-CO-15.</param>
/// <param name="PermittedRange">Accepted interval when the rule tests a range.</param>
/// <param name="English">Explanation in English.</param>
/// <param name="German">Explanation in German.</param>
public sealed record AmountExplanation(
    InvoiceField Field, bool IsMissing, decimal? Actual, decimal? Expected, decimal? Alternative,
    AmountRange? PermittedRange, string English, string German)
{
    /// <summary>Whether the rule distinguishes two zero amounts of opposite sign in Saxon-compatible mode.</summary>
    public bool SignOfZeroDiffers => Actual is 0m && Expected is 0m && decimal.IsNegative(Actual.Value) != decimal.IsNegative(Expected.Value);

    /// <summary>Identifies the field without printing the invoice data.</summary>
    public override string ToString() => $"{Field.Term} ({Field.Path})";
}
