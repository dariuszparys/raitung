namespace Raitung.Pdf.Rendering;

/// <summary>Language used for A4 invoice labels, dates and numbers.</summary>
public enum InvoicePdfLanguage
{
    /// <summary>German labels, dates and numbers.</summary>
    German,

    /// <summary>English labels, dates and numbers.</summary>
    English,
}

/// <summary>Options for rendering a Factur-X EN 16931 invoice or credit note.</summary>
public sealed record InvoicePdfRenderOptions
{
    /// <summary>Gets the display language. The default is German. Party and item text retains its original language.</summary>
    public InvoicePdfLanguage Language { get; init; } = InvoicePdfLanguage.German;

    /// <summary>Gets the metadata and attachment timestamp. The default is midnight UTC on the invoice issue date.</summary>
    public DateTimeOffset? Timestamp { get; init; }
}
