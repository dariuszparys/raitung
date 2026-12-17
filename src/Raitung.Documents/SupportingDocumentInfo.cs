namespace Raitung.Documents;

/// <summary>A supporting document (BG-24) in the original invoice XML. Listing references never decodes a file.</summary>
public sealed class SupportingDocumentInfo
{
    private readonly InvoiceDocument _document;
    private readonly int _attachment;

    internal SupportingDocumentInfo(InvoiceDocument document, int attachment)
    {
        _document = document;
        _attachment = attachment;
    }

    /// <summary>BT-122 Supporting document reference.</summary>
    public string? Reference { get; internal init; }

    /// <summary>BT-123 Supporting document description.</summary>
    public string? Description { get; internal init; }

    /// <summary>BT-124 External location as text. The reader never follows it.</summary>
    public string? ExternalLocation { get; internal init; }

    /// <summary>Whether a BT-125 element is present, even if empty or malformed.</summary>
    public bool HasAttachment => _attachment >= 0;

    /// <summary>BT-125 File name, if supplied. Treat this as untrusted text, never as a path.</summary>
    public string? FileName { get; internal init; }

    /// <summary>BT-125 MIME code, if supplied.</summary>
    public string? MimeCode { get; internal init; }

    /// <summary>Decodes only this entry's BT-125 from the saved XML, without reading the invoice model.</summary>
    /// <param name="maximumBytes">Inclusive limit on decoded bytes. The XML byte limit also bounds the encoded content.</param>
    /// <returns>The file in memory, or <see langword="null"/> if the element is absent. An empty element gives zero bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumBytes"/> is not positive.</exception>
    /// <exception cref="InvoiceDocumentException">The file exceeds the limit, lacks its name or MIME code, or has invalid Base64.</exception>
    public Attachment? ReadAttachment(int maximumBytes = InvoiceReaderOptions.XmlCeiling)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        if (!HasAttachment)
        {
            return null;
        }

        if (FileName is null || MimeCode is null)
        {
            throw new InvoiceDocumentException(InvoiceDocumentError.MalformedAttachment, "A supporting file needs a filename and mimeCode.");
        }

        return new Attachment
        {
            FileName = FileName,
            MimeCode = MimeCode,
            Content = SupportingDocumentReader.ReadContent(_document, _attachment, maximumBytes),
        };
    }
}
