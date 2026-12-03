using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>A PDF opened for reading, with the parser's own exceptions turned into <see cref="PdfProblem"/>s.</summary>
internal sealed class Carrier : IDisposable
{
    private Carrier(byte[] bytes, PdfDocument document)
    {
        Bytes = bytes;
        Document = document;
        Objects = new PdfObjects(document);
    }

    public byte[] Bytes { get; }

    public PdfDocument Document { get; }

    public PdfObjects Objects { get; }

    /// <summary>Opens the PDF.</summary>
    /// <exception cref="HybridPdfException">The bytes are not a readable PDF, or it needs a password.</exception>
    public static Carrier Open(byte[] bytes)
    {
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(bytes, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new HybridPdfException([new PdfProblem(PdfProblemKind.Encrypted, "The PDF is encrypted and needs a password to open.")], exception);
        }
#pragma warning disable CA1031 // The parser throws many exception types for input that is not a PDF.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            throw new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable, $"The bytes are not a readable PDF: {exception.Message}")], exception);
        }

        return new Carrier(bytes, document);
    }

    public void Dispose() => Document.Dispose();
}
