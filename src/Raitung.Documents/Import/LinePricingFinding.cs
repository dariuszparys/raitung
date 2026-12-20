namespace Raitung.Documents;

/// <summary>A discrepancy or limitation found when inspecting a supplier's original line pricing.</summary>
public enum LinePricingKind
{
    /// <summary>Applied gross and net prices specify two different bases.</summary>
    ConflictingBasis,

    /// <summary>Only one of the applied prices specifies a basis. A shared basis cannot preserve that distinction.</summary>
    OneSidedBasis,

    /// <summary>A supplied price basis is zero or negative.</summary>
    NonPositiveBasis,

    /// <summary>The price unit differs from the invoiced unit.</summary>
    IncompatibleUnit,

    /// <summary>The supplied line net amount differs from the amount derived from its components.</summary>
    InconsistentLineAmount,

    /// <summary>The source does not support a reliable comparison.</summary>
    InsufficientEvidence,
}

/// <summary>One independent observation about original invoice XML. It carries no validation rule severity.</summary>
/// <param name="Kind">Reason for review.</param>
/// <param name="LineIndex">Zero-based source line occurrence, or null for a document-wide limitation.</param>
/// <param name="Field">Affected business term and model path.</param>
/// <param name="LineNumber">One-based XML source line.</param>
/// <param name="LinePosition">One-based XML character position on that line.</param>
/// <param name="Reason">Explanation without invoice data.</param>
/// <param name="StoredAmount">Original BT-131 for an amount discrepancy.</param>
/// <param name="CalculatedAmount">Calculated BT-131 for an amount discrepancy.</param>
public sealed record LinePricingFinding(
    LinePricingKind Kind, int? LineIndex, InvoiceField Field, int LineNumber, int LinePosition, string Reason,
    decimal? StoredAmount = null, decimal? CalculatedAmount = null)
{
    /// <summary>Describes the finding without disclosing invoice values.</summary>
    public override string ToString() => $"{Kind} at {Field.Path} ({Field.Term}). {Reason}";
}
