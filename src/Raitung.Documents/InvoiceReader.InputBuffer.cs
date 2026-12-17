namespace Raitung.Documents;

public static partial class InvoiceReader
{
    // One owned buffer for sync and async uploads. Allow one extra byte to distinguish EOF at the limit
    // from an oversized input, without relying on a declared length or copying the PDF for extraction.
    private sealed class InputBuffer
    {
        private const int ChunkSize = 64 << 10;
        private readonly int _inputLimit;
        private readonly int _xmlLimit;
        private readonly long _declaredLength;
        private byte[] _bytes;
        private int _length;

        internal InputBuffer(Stream input, InvoiceReaderOptions options)
        {
            _inputLimit = options.MaximumInputBytes;
            _xmlLimit = Math.Min(_inputLimit, options.MaximumXmlBytes);
            _declaredLength = input.CanSeek ? input.Length - input.Position : 0;
            if (_declaredLength > _inputLimit)
            {
                throw LimitExceeded();
            }

            var initial = _declaredLength > 0 ? (int)Math.Min(_declaredLength, ChunkSize) : 8192;
            _bytes = new byte[Math.Min(initial, _xmlLimit) + 1];
        }

        internal ReadOnlyMemory<byte> Bytes => _bytes.AsMemory(0, _length);

        internal Memory<byte> Next()
        {
            // With a tiny XML budget a split PDF signature can need more bytes to decide the format.
            var limit = Bytes.Span.StartsWith(PdfSignature) ? _inputLimit : Math.Max(_length, _xmlLimit);
            var available = limit - _length + 1;
            if (_length == _bytes.Length)
            {
                Array.Resize(ref _bytes, Math.Min(_length + available, _length * 2));
            }

            return _bytes.AsMemory(_length, Math.Min(ChunkSize, Math.Min(available, _bytes.Length - _length)));
        }

        internal bool Advance(int count)
        {
            _length += count;
            if (_length > _inputLimit)
            {
                throw LimitExceeded();
            }

            var prefix = Bytes.Span;
            var possiblePdf = prefix.StartsWith(PdfSignature) || (count > 0 && PdfSignature.StartsWith(prefix));
            if (!possiblePdf && (_length > _xmlLimit || _declaredLength > _xmlLimit))
            {
                throw LimitExceeded();
            }

            return count > 0;
        }
    }
}
