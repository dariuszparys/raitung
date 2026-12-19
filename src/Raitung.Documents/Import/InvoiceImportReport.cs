namespace Raitung.Documents;

/// <summary>What happened to a source occurrence when it was read into the invoice model.</summary>
public enum ImportEffect
{
    /// <summary>A known source value or group has no corresponding value in the model.</summary>
    Omitted,
    /// <summary>The model contains a different value, for example a date without its time zone.</summary>
    Changed,
    /// <summary>Another occurrence was selected for a single model field or group.</summary>
    Collapsed,
    /// <summary>An extension was skipped. Its semantics have not been assessed.</summary>
    UnsupportedExtension,
    /// <summary>This part of the source falls outside the mapping or assessment limits.</summary>
    Unassessed,
}

/// <summary>A source occurrence requiring review, without copying its value into the report.</summary>
/// <param name="Effect">The effect of reading the source.</param>
/// <param name="SourcePath">Local names with one-based sibling indexes in the original XML.</param>
/// <param name="LineNumber">One-based source line.</param>
/// <param name="LinePosition">One-based character position within the line.</param>
/// <param name="Field">The affected model property or closest known group, when available.</param>
public sealed record ImportFinding(ImportEffect Effect, string SourcePath, int LineNumber, int LinePosition, InvoiceField? Field);

/// <summary>Result of comparing source information with the model returned by the existing reader.</summary>
public sealed class InvoiceImportReport
{
    internal InvoiceImportReport(Invoice invoice, ValueList<ImportFinding> findings)
    {
        Invoice = invoice;
        Findings = findings;
    }

    /// <summary>The model returned by <see cref="InvoiceDocument.ReadInvoice"/>.</summary>
    public Invoice Invoice { get; }

    /// <summary>Findings in source order. The original XML remains on the document.</summary>
    public ValueList<ImportFinding> Findings { get; }

    /// <summary>Whether the inspector encountered no unassessed content or unsupported extension.
    /// This does not imply a lossless read or a valid invoice.</summary>
    public bool IsComplete => !Findings.Any(f => f.Effect is ImportEffect.Unassessed or ImportEffect.UnsupportedExtension);
}
