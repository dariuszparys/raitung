using Raitung.Pdf;

namespace Raitung.Documents;

public static partial class InvoiceReader
{
    private const int MaximumInputBytes = 512 << 20;

    /// <summary>Opens a standalone invoice or selects its XML from a PDF using <see cref="HybridPdf.ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="input">The document bytes. The caller can reuse the array after this call.</param>
    /// <remarks>PDFs are limited to 512 MiB and standalone or decoded XML to 64 MiB. PDF parser limits also apply.</remarks>
    /// <returns>The original XML and its metadata. Reading a model and validating the XML are separate operations.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(byte[] input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var pdf = input.AsSpan().StartsWith(PdfSignature);
        CheckSize(input.Length, pdf);
        return pdf ? OpenPdf(input) : OpenXml(input.AsSpan().ToArray(), null);
    }

    /// <summary>Opens a document using the same selection and limits as <see cref="Open(byte[])"/>.</summary>
    /// <param name="input">Read from the current position through EOF on success. Never closed or rewound.</param>
    /// <returns>The original XML and its metadata, independent of the lifetime of the stream.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var buffer = new byte[8192];
        var length = input.ReadAtLeast(buffer.AsSpan(0, PdfSignature.Length), PdfSignature.Length, throwOnEndOfStream: false);
        var pdf = buffer.AsSpan(0, length).SequenceEqual(PdfSignature);
        var maximum = pdf ? MaximumInputBytes : MaximumXmlBytes;
        if (input.CanSeek && input.Length - input.Position > maximum - length)
        {
            throw LimitExceeded();
        }

        using var bytes = new MemoryStream();
        bytes.Write(buffer, 0, length);
        int count;
        while ((count = input.Read(buffer, 0, Math.Min(buffer.Length, maximum - length + 1))) != 0)
        {
            length += count;
            CheckSize(length, pdf);
            bytes.Write(buffer, 0, count);
        }

        return pdf ? OpenPdf(bytes.ToArray()) : OpenXml(bytes.GetBuffer().AsMemory(0, length), null);
    }

    private static void CheckSize(int length, bool pdf)
    {
        if (length > (pdf ? MaximumInputBytes : MaximumXmlBytes))
        {
            throw LimitExceeded();
        }
    }

    private static InvoiceDocumentException LimitExceeded() =>
        new(InvoiceDocumentError.LimitExceeded, "The incoming document exceeds the byte limit.");

    private static InvoiceDocument OpenPdf(byte[] pdf)
    {
        InvoiceExtractionResult selection;
        try
        {
            selection = HybridPdf.ExtractWithXmp(pdf);
        }
        catch (HybridPdfException exception)
        {
            var error = exception.IsLimitExceeded ? InvoiceDocumentError.LimitExceeded : InvoiceDocumentError.UnreadablePdf;
            throw new InvoiceDocumentException(error, "The PDF invoice could not be extracted.", exception);
        }

        if (selection.CompetingFileNames.Count > 0)
        {
            throw new InvoiceDocumentException(InvoiceDocumentError.AmbiguousInvoice, "The PDF has multiple competing invoice attachments.")
            {
                CompetingFileNames = selection.CompetingFileNames,
            };
        }

        var invoice = selection.Invoice ?? throw new InvoiceDocumentException(
            InvoiceDocumentError.MissingInvoice, "The PDF has no invoice attachment.");
        return OpenXml(invoice.Xml, invoice.FileName);
    }

    private static InvoiceDocument OpenXml(ReadOnlyMemory<byte> xml, string? attachmentName)
    {
        using var stream = XmlInput.FromMemory(xml);
        var (syntax, identifier) = DetectXml(stream);
        return new InvoiceDocument(syntax, identifier, attachmentName, xml);
    }
}
