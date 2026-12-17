using System.IO.Compression;
using System.Text;
using Raitung.Pdf;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Ubl;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Documents.Tests;

public sealed class LimitsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Arrays_and_streams_count_the_input_and_decoded_XML_independently(bool hybrid)
    {
        byte[] xml = [.. Fixtures.Read("cii/simple.xml"), .. Encoding.UTF8.GetBytes(new string(' ', 32000))];
        var input = hybrid ? Compressed(xml) : xml;
        if (hybrid)
        {
            Assert.True(input.Length < xml.Length);
        }

        var exact = new InvoiceReaderOptions { MaximumInputBytes = input.Length, MaximumXmlBytes = xml.Length };
        var array = InvoiceReader.Open(input, exact);
        Assert.Equal(xml, array.Xml.ToArray());
        using var forward = new ShortReadStream(input);
        Assert.Equal(array.ReadInvoice(), InvoiceReader.Open(forward, exact).ReadInvoice());
        Assert.Equal(input.Length, forward.BytesRead);
        Assert.True(forward.CanRead);
        using var asyncOnly = new AsyncInput(input);
        var streamed = await InvoiceReader.OpenAsync(asyncOnly, exact, TestContext.Current.CancellationToken);
        Assert.Equal(xml, streamed.Xml.ToArray());
        Assert.Equal(array.AttachmentName, streamed.AttachmentName);
        Assert.Equal(input.Length, asyncOnly.BytesRead);
        Assert.True(asyncOnly.CanRead);

        await Reject(input, exact with { MaximumInputBytes = input.Length - 1 });
        await Reject(input, exact with { MaximumXmlBytes = xml.Length - 1 });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8192)]
    [InlineData(8193)]
    public async Task A_forward_only_read_stops_at_the_first_excess_byte(int maximum)
    {
        var input = new byte[maximum + 1000];
        input[0] = (byte)'<';
        foreach (var options in new[]
        {
            new InvoiceReaderOptions { MaximumInputBytes = maximum },
            new InvoiceReaderOptions { MaximumXmlBytes = maximum },
        })
        {
            using var source = new ShortReadStream(input);
            AssertLimit(() => InvoiceReader.Open(source, options));
            Assert.Equal(maximum + 1, source.BytesRead);
            using var asyncOnly = new AsyncInput(input);
            var error = await Assert.ThrowsAsync<InvoiceDocumentException>(() =>
                InvoiceReader.OpenAsync(asyncOnly, options, TestContext.Current.CancellationToken));
            Assert.Equal(InvoiceDocumentError.LimitExceeded, error.Error);
            Assert.Equal(maximum + 1, asyncOnly.BytesRead);
            Assert.True(asyncOnly.CanRead);
        }
    }

    [Fact]
    public async Task The_remaining_length_excludes_bytes_before_the_cursor()
    {
        var xml = Fixtures.Read("ubl/credit-note.xml");
        var options = new InvoiceReaderOptions { MaximumInputBytes = xml.Length };
        using var source = new MemoryStream([1, 2, .. xml]) { Position = 2 };
        var document = await InvoiceReader.OpenAsync(source, options, TestContext.Current.CancellationToken);
        Assert.Equal(xml, document.Xml.ToArray());
        Assert.Equal(source.Length, source.Position);
        Assert.True(source.CanRead);
        source.Position = 1;
        AssertLimit(() => InvoiceReader.Open(source, options));
        Assert.Equal(1, source.Position);
    }

    [Fact]
    public async Task Cancellation_before_the_first_read_leaves_the_cursor_untouched()
    {
        using var input = new AsyncInput(Fixtures.Read("cii/simple.xml"));
        var token = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InvoiceReader.OpenAsync(input, cancellationToken: token));
        Assert.Equal(token, error.CancellationToken);
        Assert.Equal(0, input.Reads);
        Assert.True(input.CanRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_during_a_read_never_returns_a_document_even_if_the_source_ignores_it(bool atEnd)
    {
        using var stop = new CancellationTokenSource();
        using var input = new AsyncInput("%PDF-1.7"u8.ToArray(), read =>
        {
            if (read == (atEnd ? 3 : 1))
            {
                stop.Cancel();
            }
        });
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InvoiceReader.OpenAsync(input, cancellationToken: stop.Token));
        Assert.Equal(stop.Token, input.LastToken);
        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.Equal(atEnd ? 3 : 1, input.Reads);
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task Interrupted_stream_IO_is_not_reported_as_malformed_XML()
    {
        using var input = new AsyncInput(Fixtures.Read("cii/simple.xml"), read =>
        {
            if (read == 2)
            {
                throw new IOException("Upload interrupted.");
            }
        });
        await Assert.ThrowsAsync<IOException>(() => InvoiceReader.OpenAsync(input, cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(input.CanRead);
    }

    [Fact]
    public void The_XML_ceiling_cannot_hide_a_PDF_signature_or_change_the_XMP_selection()
    {
        var minimal = Encoding.UTF8.GetBytes($"<Invoice xmlns='{UblNamespaces.Invoice}'/>");
        var input = Fixtures.TwoInvoices(Fixtures.Read("cii/simple.xml"), minimal);
        var options = new InvoiceReaderOptions { MaximumXmlBytes = minimal.Length };
        Assert.Equal(minimal, InvoiceReader.Open(input, options).Xml.ToArray());
        using var forward = new ShortReadStream(input);
        var error = Assert.Throws<InvoiceDocumentException>(() => InvoiceReader.Open(forward, options with { MaximumXmlBytes = 1 }));
        Assert.Equal(InvoiceDocumentError.LimitExceeded, error.Error);
        Assert.True(Assert.IsType<HybridPdfException>(error.InnerException).IsLimitExceeded);
        Assert.Equal(input.Length, forward.BytesRead);
    }

    [Fact]
    public void Configurable_limits_cannot_raise_the_fixed_PDF_reader_ceilings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InvoiceReaderOptions { MaximumInputBytes = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new InvoiceReaderOptions { MaximumInputBytes = (512 << 20) + 1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new InvoiceReaderOptions { MaximumXmlBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new InvoiceReaderOptions { MaximumXmlBytes = (64 << 20) + 1 });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void XML_nesting_is_bounded_even_inside_or_after_BT_24(bool insideIdentifier)
    {
        byte[] Nested(int levels)
        {
            var count = levels - (insideIdentifier ? 2 : 1);
            var nested = string.Concat(Enumerable.Repeat("<a>", count)) + string.Concat(Enumerable.Repeat("</a>", count));
            var id = $"<c:CustomizationID>{(insideIdentifier ? nested : "known")}</c:CustomizationID>";
            return Encoding.UTF8.GetBytes($"<Invoice xmlns='{UblNamespaces.Invoice}' xmlns:c='{UblNamespaces.Cbc}'>{id}{(insideIdentifier ? "" : nested)}</Invoice>");
        }

        Assert.Equal(InvoiceXmlSyntax.UblInvoice, InvoiceReader.Open(Nested(256)).Syntax);
        AssertLimit(() => InvoiceReader.Open(Nested(257)));
        AssertLimit(() => InvoiceReader.Detect(Nested(257)));
    }

    [Fact]
    public async Task A_pending_read_can_be_cancelled_by_the_caller()
    {
        using var stop = new CancellationTokenSource();
        using var input = new PendingInput();
        var pending = InvoiceReader.OpenAsync(input, cancellationToken: stop.Token);
        Assert.False(pending.IsCompleted);
        Assert.Equal(stop.Token, input.Token);
        await stop.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task Async_defaults_accept_a_non_seekable_invoice_and_reject_a_null_source()
    {
        var xml = Fixtures.Read("ubl/simple.xml");
        using var input = new ShortReadStream(xml);
        var opened = await InvoiceReader.OpenAsync(input, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(xml, opened.Xml.ToArray());
        Assert.Equal(xml.Length, input.BytesRead);
        Assert.True(input.CanRead);
        await Assert.ThrowsAsync<ArgumentNullException>("input", () =>
            InvoiceReader.OpenAsync(null!, cancellationToken: TestContext.Current.CancellationToken));
    }

    private sealed class PendingInput : MemoryStream
    {
        internal CancellationToken Token { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    private static async Task Reject(byte[] input, InvoiceReaderOptions options)
    {
        AssertLimit(() => InvoiceReader.Open(input, options));
        using var memory = new MemoryStream(input);
        AssertLimit(() => InvoiceReader.Open(memory, options));
        Assert.True(memory.CanRead);
        using var forward = new ShortReadStream(input);
        AssertLimit(() => InvoiceReader.Open(forward, options));
        Assert.True(forward.CanRead);
        using var source = new AsyncInput(input);
        var error = await Assert.ThrowsAsync<InvoiceDocumentException>(() =>
            InvoiceReader.OpenAsync(source, options, TestContext.Current.CancellationToken));
        Assert.Equal(InvoiceDocumentError.LimitExceeded, error.Error);
        Assert.True(source.CanRead);
    }

    private static void AssertLimit(Action action) =>
        Assert.Equal(InvoiceDocumentError.LimitExceeded, Assert.Throws<InvoiceDocumentException>(action).Error);

    private static byte[] Compressed(byte[] xml) => CarrierPatch.Apply(Fixtures.Read("carrier.pdf"), patch =>
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(xml);
        }

        // Deliberately understate the size. Only decoded bytes can establish the limit.
        var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile)
            .With("Filter", NameToken.Create("FlateDecode"))
            .With("Params", DictionaryToken.Empty.With(NameToken.Size, new NumericToken(5)));
        var stream = patch.Builder.AddObject(new StreamToken(header, compressed.ToArray()));
        var specification = InvoiceAttachments.FileSpecification(patch, "factur-x.xml", null)
            .With(NameToken.Ef, DictionaryToken.Empty.With(NameToken.F, stream));
        var file = patch.Builder.AddObject(specification);
        patch.ChangeCatalog(catalog => catalog.With(NameToken.Af, new ArrayToken([file])));
    });

    private sealed class AsyncInput(byte[] bytes, Action<int>? onRead = null) : Stream
    {
        public int Reads { get; private set; }
        public int BytesRead { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public override bool CanRead => !_disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        private bool _disposed;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            LastToken = cancellationToken;
            await Task.Yield();
            var count = Math.Min(4, Math.Min(bytes.Length - BytesRead, buffer.Length));
            bytes.AsMemory(BytesRead, count).CopyTo(buffer);
            BytesRead += count;
            onRead?.Invoke(++Reads);
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Async only");
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            base.Dispose(disposing);
        }
    }
}
