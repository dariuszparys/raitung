namespace Raitung.Documents;

/// <summary>Why an incoming document could not be processed.</summary>
public enum InvoiceDocumentError
{
    /// <summary>The input is unrecognized or has an unsupported XML root.</summary>
    UnsupportedInput,

    /// <summary>The XML cannot be parsed, including documents with a prohibited DTD.</summary>
    MalformedXml,

    /// <summary>A resource limit was exceeded.</summary>
    LimitExceeded,

    /// <summary>The PDF or its attachments could not be read.</summary>
    UnreadablePdf,

    /// <summary>No eligible embedded invoice was found.</summary>
    MissingInvoice,

    /// <summary>Multiple invoice attachments remain after applying the XMP selection rules.</summary>
    AmbiguousInvoice,

    /// <summary>The selected supporting file lacks a required attribute or contains invalid Base64.</summary>
    MalformedAttachment,
}

/// <summary>Thrown when an incoming document cannot be processed. Model reading has its own <see cref="InvoiceReadException"/>.</summary>
public sealed class InvoiceDocumentException : Exception
{
    /// <summary>Creates an exception for unrecognized input.</summary>
    public InvoiceDocumentException()
        : this("The document format is not supported.")
    {
    }

    /// <summary>Creates an exception for unrecognized input.</summary>
    /// <param name="message">The diagnostic.</param>
    public InvoiceDocumentException(string message)
        : this(message, null)
    {
    }

    /// <summary>Creates an exception for unrecognized input.</summary>
    /// <param name="message">The diagnostic.</param>
    /// <param name="innerException">The cause.</param>
    public InvoiceDocumentException(string message, Exception? innerException)
        : this(InvoiceDocumentError.UnsupportedInput, message, innerException)
    {
    }

    /// <summary>Creates an exception for a particular document error.</summary>
    /// <param name="error">The failure category.</param>
    /// <param name="message">The diagnostic.</param>
    /// <param name="innerException">The cause, if any.</param>
    public InvoiceDocumentException(InvoiceDocumentError error, string message, Exception? innerException = null)
        : base(message, innerException) => Error = error;

    /// <summary>The failure category.</summary>
    public InvoiceDocumentError Error { get; }

    /// <summary>For an ambiguous PDF, one name per competing file specification, including duplicates. Otherwise empty.</summary>
    public ValueList<string> CompetingFileNames { get; internal init; } = [];
}
