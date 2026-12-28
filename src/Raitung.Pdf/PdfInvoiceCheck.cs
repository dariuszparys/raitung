namespace Raitung.Pdf;

/// <summary>A check of a hybrid invoice with the result of selecting its attachment by XMP.</summary>
/// <typeparam name="TReport">The validation or visible-text consistency report.</typeparam>
public sealed record PdfInvoiceCheck<TReport>
{
    /// <summary>The selected attachment name, or <see langword="null"/> if no invoice was selected.</summary>
    public string? AttachmentName { get; init; }

    /// <summary>
    /// One name per competing file specification in a fixed listing order, including duplicates.
    /// Empty unless multiple invoices could not be distinguished.
    /// </summary>
    public ValueList<string> CompetingFileNames { get; init; } = [];

    /// <summary>The report for the selected XML or the reason the check could not run.</summary>
    public required TReport Report { get; init; }
}
