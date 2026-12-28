namespace Raitung.Pdf;

/// <summary>The result of selecting an invoice with <see cref="HybridPdf.ExtractWithXmp(byte[])"/>.</summary>
public sealed record InvoiceExtractionResult
{
    /// <summary>The selected attachment, or <see langword="null"/> when there is no invoice or the selection is ambiguous.</summary>
    public EmbeddedInvoice? Invoice { get; init; }

    /// <summary>
    /// One recognized filename per competing file specification, in a fixed listing order that
    /// expresses no preference. Distinct specifications can have the same name. Empty when a selection was made or no invoice was found.
    /// </summary>
    public ValueList<string> CompetingFileNames { get; init; } = [];
}
