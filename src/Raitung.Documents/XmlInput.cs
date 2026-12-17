namespace Raitung.Documents;

/// <summary>Reads the signature and remaining stream or replays saved XML without making another copy.</summary>
internal sealed class XmlInput(Stream source, ReadOnlyMemory<byte> prefix, int limit, CancellationToken cancellationToken = default) : Stream
{
    private int _consumed;
    private bool? _looksLikeXml = HasXmlSignature(prefix.Span) ? true : null;

    internal static XmlInput FromMemory(ReadOnlyMemory<byte> xml, CancellationToken cancellationToken = default) =>
        new(Stream.Null, xml, xml.Length, cancellationToken);

    internal bool LooksLikeXml => _looksLikeXml == true;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var available = limit - _consumed;
        int count;
        if (_consumed < prefix.Length)
        {
            count = Math.Min(prefix.Length - _consumed, buffer.Length);
            prefix.Span.Slice(_consumed, count).CopyTo(buffer);
        }
        else
        {
            count = source.Read(buffer[..Math.Min(buffer.Length, available + 1)]);
        }

        if (count > available)
        {
            throw new InvoiceDocumentException(InvoiceDocumentError.LimitExceeded, "The invoice XML exceeds the byte limit.");
        }

        // Classify a parser failure by the first non-space byte, allowing UTF byte order marks and wide encodings.
        if (_looksLikeXml is null)
        {
            foreach (var value in buffer[..count])
            {
                if (value is not (9 or 10 or 13 or 32))
                {
                    _looksLikeXml = value == (byte)'<';
                    break;
                }
            }
        }

        _consumed += count;
        return count;
    }

    private static bool HasXmlSignature(ReadOnlySpan<byte> bytes) => bytes is
        [0xef, 0xbb, 0xbf, ..] or [0xfe, 0xff, ..] or [0xff, 0xfe, ..] or
        [0, (byte)'<', ..] or [0, 0, 0, (byte)'<', ..] or [0, 0, 0xfe, 0xff, ..];

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
