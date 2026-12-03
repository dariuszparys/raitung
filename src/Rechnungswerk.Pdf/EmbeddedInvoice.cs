using Rechnungswerk.Cii;

namespace Rechnungswerk.Pdf;

/// <summary>The invoice XML found in a hybrid PDF.</summary>
public sealed record EmbeddedInvoice
{
    /// <summary>The attachment's file name as the PDF states it, for example <c>factur-x.xml</c>.</summary>
    public required string FileName { get; init; }

    /// <summary>The XML as embedded, with its stream filters decoded.</summary>
    public required ReadOnlyMemory<byte> Xml { get; init; }

    /// <summary>The attachment's <c>/AFRelationship</c>, or <see langword="null"/> when it has none or an unknown one.</summary>
    public AttachmentRelationship? Relationship { get; init; }

    /// <summary>Tells whether the document catalog lists the attachment as an associated file (<c>/AF</c>).</summary>
    public bool IsAssociatedFile { get; init; }

    /// <summary>Reads the XML into the model with <see cref="CiiReader"/>.</summary>
    /// <returns>The invoice.</returns>
    /// <exception cref="InvoiceReadException">
    /// The XML is not a CII invoice the reader understands; ZUGFeRD 1.0 XML, for example, is extracted but not read.
    /// </exception>
    public Invoice ReadInvoice() => CiiReader.Read(Xml.ToArray());
}
