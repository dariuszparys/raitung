namespace Raitung.Pdf;

/// <summary>
/// The kinds of <see cref="PdfProblem"/>. Except for <see cref="Unreadable"/>, <see cref="AlreadyHybridInvoice"/> and <see cref="AmbiguousInvoice"/>,
/// each names a PDF/A-3b or carrier update requirement. Some findings can be addressed by enabling a dictionary
/// repair in <see cref="HybridPdfOptions.Repairs"/>.
/// </summary>
public enum PdfProblemKind
{
    /// <summary>The parser cannot read the PDF or its structure prevents an archival update. Extraction may still work.</summary>
    Unreadable,

    /// <summary>
    /// The file's cross-reference information is damaged: its last <c>startxref</c> does not lead to the section the
    /// parser used, so an appended update could not chain to it reliably.
    /// </summary>
    Damaged,

    /// <summary>The PDF is encrypted; PDF/A forbids encryption (6.1.3).</summary>
    Encrypted,

    /// <summary>
    /// PDF/A-3 (6.1.2) requires <c>%PDF-1.0</c> through <c>%PDF-1.7</c> immediately followed by one line ending
    /// and a comment starting with at least four binary bytes. An incremental update preserves the original header.
    /// </summary>
    UnsupportedHeader,

    /// <summary>
    /// The PDF already carries an invoice XML (<c>factur-x.xml</c>, <c>zugferd-invoice.xml</c>, <c>xrechnung.xml</c>).
    /// </summary>
    AlreadyHybridInvoice,

    /// <summary>A font used to paint or clip text is not embedded (6.2.11.4). Invisible text alone (<c>3 Tr</c>) is exempt.</summary>
    FontNotEmbedded,

    /// <summary>
    /// The content uses a device colour space the PDF/A output intent does not cover (6.2.4.3), for example DeviceCMYK
    /// with an RGB output intent, and no default colour space replaces it.
    /// </summary>
    DeviceColourNotCovered,

    /// <summary>A stream uses the LZW filter or refers to an external file (6.1.7).</summary>
    ForbiddenFilter,

    /// <summary>
    /// An image or form XObject uses a feature PDF/A forbids (6.2.8, 6.2.9): interpolation, alternate images, OPI,
    /// PostScript, or a reference XObject.
    /// </summary>
    ForbiddenXObject,

    /// <summary>A graphics state uses a non-standard blend mode or a transfer function (6.2.5, 6.2.10).</summary>
    ForbiddenGraphicsState,

    /// <summary>
    /// An action PDF/A forbids (6.5): JavaScript, Launch, multimedia, form import or reset and others, a named action
    /// other than page navigation, or additional actions (<c>/AA</c>) on the catalog, a page, a widget or a field.
    /// </summary>
    ForbiddenAction,

    /// <summary>
    /// An annotation breaks PDF/A (6.3): a forbidden type (3D, sound, movie, screen), flags that do not make it print
    /// or that hide it, or a missing or unexpected appearance.
    /// </summary>
    ForbiddenAnnotation,

    /// <summary>The interactive form asks viewers to generate appearances (<c>NeedAppearances</c>) or uses XFA (6.4).</summary>
    ForbiddenFormSetting,

    /// <summary>The carrier's XMP metadata is not readable XMP, so it cannot be merged.</summary>
    InvalidMetadata,

    /// <summary>
    /// The carrier's XMP metadata has a property in a namespace that is neither a predefined XMP schema nor described
    /// by an extension schema (6.6.2.3); merging keeps the carrier's properties, so the result would not be PDF/A.
    /// </summary>
    UndefinedMetadataProperty,

    /// <summary>
    /// An embedded file's specification is a direct object inside another object than the embedded files name tree, so
    /// the update cannot give it the relationship and association PDF/A-3 requires (6.8).
    /// </summary>
    UnsupportedAttachment,

    /// <summary>
    /// The PDF has a certification signature, a document timestamp or a signed signature field in any revision, or its
    /// signature status cannot be established. An appended update would alter a signed document, so it is refused.
    /// </summary>
    DigitallySigned,

    /// <summary>No font program was supplied for the carrier's BaseFont name.</summary>
    FontUnavailable,

    /// <summary>The supplied font's embedding permissions forbid embedding the full outline program.</summary>
    FontEmbeddingForbidden,

    /// <summary>The carrier font or supplied program is unsupported or the program is malformed.</summary>
    UnsupportedFont,

    /// <summary>A used character code has no matching character or glyph in the supplied font.</summary>
    IncompatibleFontMapping,

    /// <summary>The carrier widths are missing, malformed or incompatible with the advances of the used glyphs.</summary>
    IncompatibleFontMetrics,

    /// <summary>The supplied font's name or style conflicts with the carrier or cannot be verified unambiguously.</summary>
    FontNameMismatch,

    /// <summary>The font encoding is missing, unsupported or has a <c>/Differences</c> array that cannot be verified.</summary>
    UnsupportedFontEncoding,

    /// <summary>
    /// The PDF has several invoice attachments that differ or could not be compared, and its XMP metadata does not
    /// name exactly one of them. Only <see cref="HybridPdf.Extract(byte[])"/> reports it.
    /// </summary>
    AmbiguousInvoice,
}
