namespace Raitung.Pdf.Internal;

/// <summary>
/// One file specification in an open document. All aliases share this instance. Two specifications
/// with identical names and content still have distinct identities; <see cref="InvoiceSelection"/> compares their content.
/// </summary>
internal sealed class InvoiceAttachment(Func<ReadOnlyMemory<byte>?> readEmbeddedFile)
{
    internal IReadOnlyList<(string? Text, int Position)> NameTreeKeys { get; init; } = [];
    internal string? UnicodeFileName { get; init; }
    internal string? FileName { get; init; }
    internal bool IsAssociatedFile { get; init; }
    internal AttachmentRelationship? Relationship { get; init; }

    /// <summary>The PDF name of the relationship as written, also when it is not a known one.</summary>
    internal string? RelationshipName { get; init; }

    /// <summary>The name-tree keys, <c>/UF</c> and <c>/F</c>, trimmed.</summary>
    internal IEnumerable<string> Names =>
        NameTreeKeys.Select(key => key.Text).Append(UnicodeFileName).Append(FileName).OfType<string>().Select(name => name.Trim());

    /// <summary>True when the reader can confirm an embedded stream without decoding it.</summary>
    internal bool IsKnownEmbedded { get; init; }

    /// <summary>
    /// Readers must enforce the decoded byte limit while reading. Null means no embedded stream.
    /// Never follow an external reference or convert a decoding failure to a missing file.
    /// </summary>
    internal ReadOnlyMemory<byte>? ReadPayload()
    {
        var bytes = readEmbeddedFile();
        if (IsKnownEmbedded && bytes is null)
        {
            throw new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable, "The embedded file could not be read.")]);
        }

        if (bytes is { Length: > PdfStreamInput.MaximumAttachmentBytes })
        {
            throw new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable, "The embedded file exceeds the decoded size limit.")]);
        }

        return bytes;
    }
}
