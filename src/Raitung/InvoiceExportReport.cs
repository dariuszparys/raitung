using Raitung.Cii;

namespace Raitung;

/// <summary>The predicted effect of an export on a populated field or a required input.</summary>
public enum ExportEffect
{
    /// <summary>A supplied value will not be present after writing and reading.</summary>
    Omitted,
    /// <summary>A value will return in a different form or property.</summary>
    Normalized,
    /// <summary>The writer refuses this feature in the selected binding.</summary>
    RejectedByWriter,
    /// <summary>The writer refuses an incomplete or inconsistent combination of model values.</summary>
    InvalidInput,
    /// <summary>The selected profile or release does not support this populated field, even if the writer emits it.</summary>
    UnsupportedByProfile,
    /// <summary>The target binding could not be assessed for this field or group.</summary>
    Unassessed,
}

/// <summary>One predicted export effect, without the invoice value.</summary>
/// <param name="Effect">What the binding or writer does.</param>
/// <param name="Field">The affected input property or group, with zero-based occurrences.</param>
/// <param name="Reason">An explanation that does not contain invoice data.</param>
/// <param name="TargetField">For a normalization, the property holding the result after reading it back.</param>
public sealed record ExportFinding(ExportEffect Effect, InvoiceField Field, string Reason, InvoiceField? TargetField = null);

/// <summary>Read-only predictions within the target writer's documented scope, independent of validation.</summary>
/// <param name="SpecificationIdentifier">The specification identifier (BT-24) selected for export.</param>
/// <param name="Findings">Predictions in deterministic model traversal order.</param>
public sealed record InvoiceExportReport(string SpecificationIdentifier, ValueList<ExportFinding> Findings)
{
    /// <summary>The release argument selected for a CII preview. UBL leaves it null. XRechnung uses D16B for either selection.</summary>
    public FacturXRelease? FacturXRelease { get; init; }

    /// <summary>Whether a checked condition prevents the writer from producing XML.
    /// A negative result does not guarantee success, validity or a lossless round trip.</summary>
    public bool HasWriteBlocker => Findings.Any(f => f.Effect is ExportEffect.RejectedByWriter or ExportEffect.InvalidInput);
}
