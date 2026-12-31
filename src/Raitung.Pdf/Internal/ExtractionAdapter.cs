using System.Runtime.ExceptionServices;
using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Supplies document-scoped file specifications, embedded bytes and XMP from Blattkern.</summary>
internal static class ExtractionAdapter
{
    internal static InvoiceExtractionResult ExtractWithXmp(PdfDocument document) =>
        ExtractWithXmp(document, PdfStreamInput.MaximumAttachmentBytes, CancellationToken.None);

    internal static InvoiceExtractionResult ExtractWithXmp(PdfDocument document, int maximumXmlBytes, CancellationToken cancellationToken) =>
        InvoiceSelection.WithXmp(Describe(document, FilesForXmp(document, cancellationToken), maximumXmlBytes, cancellationToken),
            () => ReadDocumentFileName(document, cancellationToken));

    internal static PdfMetadataReport CheckMetadata(PdfDocument document)
    {
        DeclaredMetadata? declared = null;
        ExceptionDispatchInfo? oversized = null;
        try
        {
            declared = ReadXmp(document, XmpPacket.Declared, CancellationToken.None);
        }
        catch (PdfException exception) when (exception.Code == PdfErrorCode.LimitExceeded)
        {
            // Extraction reads the XMP only when invoices compete, so a single one is reported here too.
            oversized = ExceptionDispatchInfo.Capture(exception);
        }

        var (selection, file) = InvoiceSelection.Select(Describe(document, FilesForXmp(document, CancellationToken.None)),
            () =>
            {
                oversized?.Throw();
                return declared?.DocumentFileName is [var name] ? name : null;
            });
        return MetadataCheck.Run(selection, file, declared);
    }

    private static IEnumerable<InvoiceAttachment> Describe(PdfDocument document, IReadOnlyList<PdfAttachment> files,
        int maximumXmlBytes = PdfStreamInput.MaximumAttachmentBytes, CancellationToken cancellationToken = default)
    {
        // Blattkern combines the tree keys and /AF registration of each indirect specification.
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new InvoiceAttachment(() => LimitedAttachment.Read(document, file.Handle, maximumXmlBytes, cancellationToken))
            {
                NameTreeKeys = [.. file.NameTreeKeys.Select(key => (key.Text, key.Position))],
                UnicodeFileName = file.UnicodeFileName,
                FileName = file.FileName,
                IsAssociatedFile = file.Sources.HasFlag(PdfAttachmentSources.CatalogAf),
                Relationship = Relationship(file.Relationship),
                RelationshipName = file.Relationship,
                // Only a resolved stream header supplies these properties. Their absence is inconclusive.
                IsKnownEmbedded = file.MediaType is not null || file.DeclaredSize.HasValue,
            };
        }
    }

    // A PDF name is a single case-sensitive token. Enum.TryParse also accepts numbers and lists.
    private static AttachmentRelationship? Relationship(string? name) => name switch
    {
        "Alternative" => AttachmentRelationship.Alternative,
        "Data" => AttachmentRelationship.Data,
        "Source" => AttachmentRelationship.Source,
        "Supplement" => AttachmentRelationship.Supplement,
        "Unspecified" => AttachmentRelationship.Unspecified,
        _ => null,
    };

    private static IReadOnlyList<PdfAttachment> FilesForXmp(PdfDocument document, CancellationToken cancellationToken)
    {
        try
        {
            var files = document.ListAttachments(cancellationToken);
            if (files.All(file => file.FileName is not null && file.NameTreeKeys.All(key => key.Text is not null)))
            {
                return files;
            }
        }
        catch (PdfException exception) when (exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            // The specification reader also accepts unsorted name trees.
        }

        // It also decodes PDFDocEncoding aliases that the attachment reader can leave unset.
        return document.ListFileSpecifications(cancellationToken);
    }

    private static string? ReadDocumentFileName(PdfDocument document, CancellationToken cancellationToken) =>
        ReadXmp(document, XmpPacket.DocumentFileName, cancellationToken);

    private static T? ReadXmp<T>(PdfDocument document, Func<Stream, T?> read, CancellationToken cancellationToken)
        where T : class
    {
        using var buffer = new MemoryStream();
        try
        {
            if (!document.TryCopyCatalogXmpTo(buffer, cancellationToken))
            {
                return null;
            }
        }
        catch (PdfException exception) when (exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            return null;
        }

        buffer.Position = 0;
        return read(buffer);
    }

    internal static T Read<T>(byte[] pdf, Func<PdfDocument, T> extract)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return Read(pdf, extract, CancellationToken.None);
    }

    internal static T Read<T>(ReadOnlyMemory<byte> pdf, Func<PdfDocument, T> extract, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var document = PdfDocument.OpenReadOnlyWithEmptyPassword(pdf, cancellationToken);
            var result = extract(document);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (PdfException exception)
        {
            throw Failure(exception);
        }
    }

    internal static HybridPdfException Failure(PdfException exception) => new(
        [exception.Code == PdfErrorCode.ProtectedDocument
            ? Protected(exception)
            : new PdfProblem(PdfProblemKind.Unreadable, $"The PDF cannot be read ({exception.Code}): {exception.Message}")],
        exception);

    /// <summary>Tells a PDF that needs a password from one with unsupported encryption.</summary>
    internal static PdfProblem Protected(PdfException exception) => new(PdfProblemKind.Encrypted, exception.ProtectionReason switch
    {
        PdfProtectionReason.IncorrectPassword => "The PDF is encrypted and needs a password to open.",
        PdfProtectionReason.UnsupportedEncryption =>
            "The PDF is encrypted in a way that cannot be read, such as with a certificate, or its encryption settings are damaged.",
        _ => $"The PDF is protected: {exception.Message}",
    });
}
