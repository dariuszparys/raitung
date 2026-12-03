namespace Rechnungswerk.Pdf;

/// <summary>
/// How an embedded file relates to the PDF (<c>/AFRelationship</c>, ISO 32000-2, 14.13). Factur-X and ZUGFeRD use
/// <see cref="Alternative"/> for invoice profiles and <see cref="Data"/> for MINIMUM and BASIC WL.
/// </summary>
public enum AttachmentRelationship
{
    /// <summary>The file is an equivalent representation of the document's content.</summary>
    Alternative,

    /// <summary>The file holds data the document's content was derived from or that it presents.</summary>
    Data,

    /// <summary>The file is the source of the document's content.</summary>
    Source,

    /// <summary>The file supplements the document's content.</summary>
    Supplement,

    /// <summary>The relationship is not known or none of the others.</summary>
    Unspecified,
}
