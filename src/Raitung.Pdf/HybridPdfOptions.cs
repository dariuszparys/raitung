using Blattkern;
using Raitung.CodeLists;

namespace Raitung.Pdf;

/// <summary>Options for creating a hybrid invoice with <see cref="HybridPdf"/>.</summary>
public sealed record HybridPdfOptions
{
    /// <summary>Dictionary repairs to apply before embedding the invoice. Defaults to <see cref="PdfRepairs.None"/>.</summary>
    public PdfRepairs Repairs { get; init; }

    /// <summary>
    /// Supplies a full static TrueType program by the carrier's exact BaseFont name, or returns
    /// <see langword="null"/> when unavailable. Setting a resolver enables <see cref="PdfRepairs.EmbedTrueTypeFonts"/>.
    /// The program must match by PostScript name or by verified family and style (family for Regular,
    /// family followed by <c>,Bold</c> for Bold). The resolver and reports retain the carrier's name.
    /// Fonts used exclusively for invisible text (<c>3 Tr</c>) do not trigger the resolver.
    /// The caller is responsible for the font licence.
    /// </summary>
    public Func<string, byte[]?>? FontResolver { get; init; }

    internal PdfRepairs GetRequestedRepairs()
    {
        const PdfRepairs supported = PdfRepairs.Interpolate | PdfRepairs.AnnotationFlags | PdfRepairs.Actions | PdfRepairs.EmbedTrueTypeFonts;
        if ((Repairs & ~supported) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Repairs), Repairs, "Unknown PDF repair flags.");
        }

        return FontResolver is null ? Repairs : Repairs | PdfRepairs.EmbedTrueTypeFonts;
    }

    /// <summary>
    /// Maximum number of PDF values and operators parsed per operation during pre-flight and writing.
    /// Supply a positive value for a known carrier, or leave it <see langword="null"/> to use Blattkern's
    /// default of 250,000. Byte and nesting limits still apply.
    /// </summary>
    public int? MaximumParsedValues { get; init; }

    internal PdfOpenOptions? GetParserOptions() => MaximumParsedValues is int limit
        ? new PdfOpenOptions { MaximumParsedValues = limit }
        : null;

    /// <summary>
    /// The profile of the invoice. <see langword="null"/> (the default) takes it from the specification identifier (BT-24)
    /// of the invoice XML. Set it when the identifier is not one of <see cref="InvoiceProfiles"/>. When the identifier is
    /// known, a profile that does not match it is refused, because the PDF would be labelled as something its XML is not.
    /// For an XRechnung older than 3.0, also set <see cref="InvoiceProfile.FacturXVersion"/> to its version.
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
    /// (the default) takes the current time; set it to get byte-identical output for the same input
    /// and the same version of Blattkern.
    /// </summary>
    public DateTimeOffset? Timestamp { get; init; }
}
