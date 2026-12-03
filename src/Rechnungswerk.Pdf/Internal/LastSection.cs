using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.CrossReference;
using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>
/// The cross-reference section the file's last <c>startxref</c> points to: an update chains to it with <c>/Prev</c>
/// and repeats its trailer.
/// </summary>
internal sealed record LastSection(long Offset, bool IsStream, DictionaryToken Dictionary)
{
    /// <summary>
    /// Finds the section, or returns <see langword="null"/> when the file's own pointer does not lead to the section the
    /// parser used (the parser then had to search the file, and an update could not chain to it reliably).
    /// </summary>
    public static LastSection? Find(byte[] bytes, PdfDocument document)
    {
        var offset = FindStartXref(bytes);
        if (offset is not { } start || start < 0 || start >= bytes.Length)
        {
            return null;
        }

        var position = (int)start;
        while (position < bytes.Length && IsWhitespace(bytes[position]))
        {
            position++;
        }

        bool isStream;
        if (StartsWith(bytes, position, "xref"))
        {
            isStream = false;
        }
        else if (IsObjectHeader(bytes, position))
        {
            isStream = true;
        }
        else
        {
            return null;
        }

        foreach (var part in document.Structure.CrossReferenceTable.Parts)
        {
            if (part.Offset == start && (part.Type == CrossReferenceType.Stream) == isStream)
            {
                return new LastSection(start, isStream, part.Dictionary);
            }
        }

        return null;
    }

    private static long? FindStartXref(byte[] bytes)
    {
        var keyword = "startxref"u8;
        var at = bytes.AsSpan().LastIndexOf(keyword);
        if (at < 0)
        {
            return null;
        }

        var position = at + keyword.Length;
        while (position < bytes.Length && IsWhitespace(bytes[position]))
        {
            position++;
        }

        long value = 0;
        var digits = 0;
        while (position < bytes.Length && bytes[position] is >= (byte)'0' and <= (byte)'9' && digits < 18)
        {
            value = (value * 10) + (bytes[position] - '0');
            position++;
            digits++;
        }

        return digits > 0 ? value : null;
    }

    private static bool IsObjectHeader(byte[] bytes, int position)
    {
        // "<number> <generation> obj"
        for (var part = 0; part < 2; part++)
        {
            var digits = 0;
            while (position < bytes.Length && bytes[position] is >= (byte)'0' and <= (byte)'9')
            {
                position++;
                digits++;
            }

            if (digits == 0 || position >= bytes.Length || !IsWhitespace(bytes[position]))
            {
                return false;
            }

            while (position < bytes.Length && IsWhitespace(bytes[position]))
            {
                position++;
            }
        }

        return StartsWith(bytes, position, "obj");
    }

    private static bool StartsWith(byte[] bytes, int position, string text)
        => position + text.Length <= bytes.Length && bytes.AsSpan(position, text.Length).SequenceEqual(Encoding.ASCII.GetBytes(text));

    private static bool IsWhitespace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;
}
