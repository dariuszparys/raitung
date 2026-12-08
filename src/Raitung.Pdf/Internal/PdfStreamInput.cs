using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Reads the stream overloads' input into memory, refusing input above a size limit before buffering it.</summary>
internal static class PdfStreamInput
{
    /// <summary>The largest PDF read from a stream: 512 MiB.</summary>
    internal const int MaximumPdfBytes = 512 << 20;

    /// <summary>The largest invoice XML read from a stream: 64 MiB.</summary>
    internal const int MaximumAttachmentBytes = 64 << 20;

    // Raitung's HybridPdf fast path leaves a MemoryStream at offset zero. ValidatePdf consumes it.
    internal static byte[] Read(Stream stream, int maximumBytes, bool preserveMemoryPosition = true)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.CanSeek && stream.Length - stream.Position > maximumBytes)
        {
            throw Limit(maximumBytes);
        }

        if (preserveMemoryPosition && stream is MemoryStream { Position: 0 } memory)
        {
            return memory.ToArray();
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, maximumBytes - buffer.Length + 1))) != 0)
        {
            if (count > maximumBytes - buffer.Length)
            {
                throw Limit(maximumBytes);
            }

            buffer.Write(chunk, 0, count);
        }

        return buffer.ToArray();
    }

    private static HybridPdfException Limit(int limit)
    {
        var cause = new PdfException(PdfErrorCode.LimitExceeded, $"The input stream exceeds the {limit}-byte limit.");
        return new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable, cause.Message)], cause);
    }
}
