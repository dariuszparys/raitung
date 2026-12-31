namespace Raitung.Pdf;

/// <summary>
/// Why a PDF could not be compared with its invoice. When several apply, one is reported, in this order: the invoice
/// reasons (<see cref="NoInvoice"/>, <see cref="AmbiguousInvoice"/>, <see cref="InvoiceNotReadable"/>), then <see cref="TextExtractionNotPermitted"/>,
/// <see cref="PageNotReadable"/>, <see cref="NoText"/> and <see cref="UnreliableText"/>.
/// </summary>
public enum PdfConsistencyNotCheckableReason
{
    /// <summary>The PDF has no invoice attachment.</summary>
    NoInvoice,

    /// <summary>The attachment is not a CII invoice, or <see cref="Raitung.Cii.CiiReader"/> cannot read it.</summary>
    InvoiceNotReadable,

    /// <summary>
    /// The PDF has too little visible text (fewer than 20 letters), or a warning-tier value was not found while a page
    /// shows images and no text, such as a scanned page, on which the value may stand.
    /// </summary>
    NoText,

    /// <summary>
    /// More than 10 % of the visible letters cannot be trusted, or visible text lacks a Unicode mapping and a
    /// warning-tier value could not be found in the readable text.
    /// </summary>
    UnreliableText,

    /// <summary>
    /// The parser failed on the content of a page. Damaged content that the parser skips without failing reads as an
    /// empty page, which is compared like any other page.
    /// </summary>
    PageNotReadable,

    /// <summary>Several invoice attachments compete and XMP does not uniquely identify one of them.</summary>
    AmbiguousInvoice,

    /// <summary>
    /// The PDF is encrypted and does not permit copying its text. The invoice attachment stays readable.
    /// </summary>
    TextExtractionNotPermitted,
}
