namespace Raitung.Pdf;

/// <summary>A label with which a hybrid PDF describes its invoice attachment.</summary>
public enum PdfMetadataField
{
    /// <summary>The profile in the XMP metadata (<c>ConformanceLevel</c>), compared with BT-24 of the invoice XML.</summary>
    ConformanceLevel,

    /// <summary>The file name in the XMP metadata (<c>DocumentFileName</c>), compared with the attachment.</summary>
    DocumentFileName,

    /// <summary>The document type in the XMP metadata (<c>DocumentType</c>).</summary>
    DocumentType,

    /// <summary>The version in the XMP metadata (<c>Version</c>).</summary>
    Version,

    /// <summary>The attachment's own file name, compared with the name its profile uses.</summary>
    AttachmentName,

    /// <summary>Whether the document catalog lists the attachment as an associated file (<c>/AF</c>).</summary>
    AssociatedFile,

    /// <summary>The attachment's relationship to the PDF (<c>/AFRelationship</c>).</summary>
    Relationship,
}
