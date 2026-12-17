using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Stops a decoded PDF attachment before writing past the caller's XML budget.</summary>
internal sealed class LimitedAttachment(int limit) : MemoryStream
{
    internal static ReadOnlyMemory<byte>? Read(PdfDocument document, PdfAttachmentHandle handle, int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (maximumBytes == PdfStreamInput.MaximumAttachmentBytes)
        {
            return document.ReadEmbeddedFile(handle, cancellationToken);
        }

        using var buffer = new LimitedAttachment(maximumBytes);
        try
        {
            document.CopyAttachmentTo(handle, buffer, cancellationToken);
            return buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        }
        catch (PdfException exception) when (buffer.Length == 0 &&
            exception.Code is PdfErrorCode.MalformedPdf or PdfErrorCode.UnsupportedFeature)
        {
            // CopyAttachmentTo needs a single stream. ReadEmbeddedFile also understands external
            // specifications (null) and separate /UF and /F payloads (Unicode first). The engine
            // retains its own 64 MiB ceiling for this fallback.
            var payload = document.ReadEmbeddedFile(handle, cancellationToken);
            return payload?.Length > maximumBytes ? throw LimitExceeded() : payload;
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        CheckLength(count);
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        CheckLength(buffer.Length);
        base.Write(buffer);
    }

    public override void WriteByte(byte value)
    {
        CheckLength(1);
        base.WriteByte(value);
    }

    private void CheckLength(int count)
    {
        if (count > limit - Position)
        {
            throw LimitExceeded();
        }

        // MemoryStream normally doubles capacity when growing.
        if (Position + count > Capacity && Math.Max(256, Capacity * 2) > limit)
        {
            Capacity = limit;
        }
    }

    private static PdfException LimitExceeded() =>
        new(PdfErrorCode.LimitExceeded, "The decoded invoice attachment exceeds the XML byte limit.");
}
