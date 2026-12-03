using Rechnungswerk.CodeLists;

namespace Rechnungswerk.Pdf;

/// <summary>Options for creating a hybrid invoice with <see cref="HybridPdf"/>.</summary>
public sealed record HybridPdfOptions
{
    /// <summary>
    /// The profile of the invoice. <see langword="null"/> (the default) takes it from the specification identifier (BT-24)
    /// of the invoice XML.
    /// </summary>
    public InvoiceProfile? Profile { get; init; }

    /// <summary>
    /// The relationship of the XML attachment to the PDF. <see langword="null"/> (the default) takes the profile's
    /// default: <see cref="AttachmentRelationship.Alternative"/>, or <see cref="AttachmentRelationship.Data"/> for
    /// MINIMUM and BASIC WL.
    /// </summary>
    public AttachmentRelationship? Relationship { get; init; }

    /// <summary>
    /// The file name of the XML attachment. <see langword="null"/> (the default) takes the profile's:
    /// <c>factur-x.xml</c>, or <c>xrechnung.xml</c> for XRECHNUNG.
    /// </summary>
    public string? FileName { get; init; }

    /// <summary>
    /// The time recorded as the attachment's modification date and as the XMP metadata date. <see langword="null"/>
    /// (the default) takes the current time; set it to get byte-identical output for the same input.
    /// </summary>
    public DateTimeOffset? Timestamp { get; init; }
}
