using Raitung.Pdf;

namespace Raitung.Documents;

public static partial class InvoiceReader
{
    /// <summary>Opens a standalone invoice or selects its XML from a PDF using <see cref="HybridPdf.ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="input">The document bytes. The caller can reuse the array after this call.</param>
    /// <remarks>PDFs are limited to 512 MiB, XML to 64 MiB and nesting to 256 elements. PDF parser limits also apply.</remarks>
    /// <returns>The original XML and its metadata. Reading a model and validating the XML are separate operations.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(byte[] input) => Open(input, null);

    /// <summary>Opens a document with caller-supplied byte limits.</summary>
    /// <param name="input">The bytes described by <see cref="Open(byte[])"/>.</param>
    /// <param name="options">The limits, or <see langword="null"/> for the defaults.</param>
    /// <returns>The original XML and its metadata.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(byte[] input, InvoiceReaderOptions? options)
    {
        ArgumentNullException.ThrowIfNull(input);
        options ??= InvoiceReaderOptions.Default;
        var pdf = input.AsSpan().StartsWith(PdfSignature);
        if (input.Length > options.MaximumInputBytes || (!pdf && input.Length > options.MaximumXmlBytes))
        {
            throw LimitExceeded();
        }

        return OpenContent(pdf ? input : input.AsSpan().ToArray(), options, CancellationToken.None);
    }

    /// <summary>Opens a document using the same selection and limits as <see cref="Open(byte[])"/>.</summary>
    /// <param name="input">Read from the current position through EOF on success. Never closed or rewound.</param>
    /// <returns>The original XML and its metadata, independent of the lifetime of the stream.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(Stream input) => Open(input, null);

    /// <summary>Opens a document from a stream with caller-supplied byte limits.</summary>
    /// <param name="input">Read from the current position through EOF on success. Never closed or rewound.</param>
    /// <param name="options">The limits, or <see langword="null"/> for the defaults.</param>
    /// <returns>The original XML and its metadata.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    public static InvoiceDocument Open(Stream input, InvoiceReaderOptions? options)
    {
        ArgumentNullException.ThrowIfNull(input);
        options ??= InvoiceReaderOptions.Default;
        var buffer = new InputBuffer(input, options);
        while (buffer.Advance(input.Read(buffer.Next().Span))) { }

        return OpenContent(buffer.Bytes, options, CancellationToken.None);
    }

    /// <summary>Reads an invoice asynchronously, then extracts and inspects its XML in memory.</summary>
    /// <remarks>Input and XML sizes and the 256-element nesting limit are inclusive. No partial XML is returned.</remarks>
    /// <param name="input">Read from the current position through EOF on success. Never closed or rewound.</param>
    /// <param name="options">The limits, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">
    /// Passed to stream reads and PDF operations and checked between reads, during XML scanning and before returning.
    /// A stream that ignores cancellation must finish its current read first.
    /// </param>
    /// <returns>The original XML and its metadata.</returns>
    /// <exception cref="InvoiceDocumentException">The input is unsupported, malformed, too large or lacks a unique invoice.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. The stream may have advanced.</exception>
    public static async Task<InvoiceDocument> OpenAsync(Stream input, InvoiceReaderOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= InvoiceReaderOptions.Default;
        var buffer = new InputBuffer(input, options);
        while (true)
        {
            var count = await input.ReadAsync(buffer.Next(), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!buffer.Advance(count))
            {
                break;
            }
        }

        return OpenContent(buffer.Bytes, options, cancellationToken);
    }

    private static InvoiceDocumentException LimitExceeded() =>
        new(InvoiceDocumentError.LimitExceeded, "The incoming document exceeds the byte limit.");

    private static InvoiceDocument OpenContent(ReadOnlyMemory<byte> input, InvoiceReaderOptions options, CancellationToken cancellationToken)
    {
        var invoice = input.Span.StartsWith(PdfSignature) ? Extract(input, options.MaximumXmlBytes, cancellationToken) : null;
        var xml = invoice?.Xml ?? input;
        using var stream = XmlInput.FromMemory(xml, cancellationToken);
        var (syntax, identifier) = DetectXml(stream);
        cancellationToken.ThrowIfCancellationRequested();
        return new InvoiceDocument(syntax, identifier, invoice?.FileName, xml);
    }

    private static EmbeddedInvoice Extract(ReadOnlyMemory<byte> pdf, int maximumXmlBytes, CancellationToken cancellationToken)
    {
        InvoiceExtractionResult selection;
        try
        {
            selection = HybridPdf.ExtractWithXmp(pdf, maximumXmlBytes, cancellationToken);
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

        return selection.Invoice ?? throw new InvoiceDocumentException(
            InvoiceDocumentError.MissingInvoice, "The PDF has no invoice attachment.");
    }
}
