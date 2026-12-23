using System.Buffers;
using System.Text;
using Raitung.Cii;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class CiiWriterTests
{
    [Theory]
    [InlineData("a\vb")]
    [InlineData("\v")]
    [InlineData("\f ")]
    [InlineData("\0")]
    public void Invalid_note_text_is_rejected_even_when_it_looks_like_white_space(string text)
    {
        var invoice = TestInvoices.Simple() with { Notes = [new Note { Text = text }] };

        AssertFailure<ArgumentException>(invoice, "IncludedNote/Content");
    }

    [Fact]
    public void An_unpaired_surrogate_is_not_replaced()
    {
        var invoice = TestInvoices.Simple() with { BuyerReference = "bad\uD800" };

        AssertFailure<ArgumentException>(invoice, "BuyerReference");
    }

    [Theory]
    [InlineData("H\vR")]
    [InlineData("\v")]
    public void An_invalid_attribute_value_is_rejected(string unit)
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Lines = [invoice.Lines[0] with { UnitCode = unit }] };

        AssertFailure<ArgumentException>(invoice, "BilledQuantity/@unitCode");
    }

    [Fact]
    public void Text_is_checked_even_if_its_parent_will_be_omitted()
    {
        var invoice = TestInvoices.Simple();
        var line = invoice.Lines[0];
        var item = line.Item with { Classifications = [new ItemClassification { ListId = "\v" }] };

        AssertFailure<ArgumentException>(invoice with { Lines = [line with { Item = item }] }, "ClassCode/@listID");
        AssertFailure<ArgumentException>(invoice with { PaymentInstructions = new PaymentInstructions { TypeText = "a\vb" } }, "BT-82");
        AssertFailure<ArgumentException>(invoice with { VatBreakdown = [], VatPointDateCode = "5\v" }, "BT-8");
    }

    [Fact]
    public void A_discount_needs_a_gross_price()
    {
        var invoice = TestInvoices.Simple();
        var line = invoice.Lines[0];
        invoice = invoice with { Lines = [line with { Price = line.Price with { PriceDiscount = 1m } }] };

        var error = AssertFailure<InvalidOperationException>(invoice, "BT-147");
        Assert.Contains("BT-148", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Several_preceding_invoices_do_not_fit_an_XRechnung_and_the_error_keeps_their_numbers_private()
    {
        var invoice = XRechnungInvoice.Prepare(TestInvoices.Simple()) with
        {
            PrecedingInvoices = [new PrecedingInvoiceReference { Number = "SECRET-1" }, new PrecedingInvoiceReference { Number = "SECRET-2" }],
        };

        var error = AssertFailure<InvalidOperationException>(invoice, "BG-3");
        Assert.Contains("UBL", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Extended_pricing_failures_do_not_touch_a_forward_only_stream()
    {
        var invoice = TestInvoices.Adjustments();
        var fee = invoice.LogisticsServiceCharges[0];
        using var forward = new ForwardOnlyStream();
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiWriter.Write(invoice, forward, (FacturXRelease)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiWriter.ToBytes(invoice, (FacturXRelease)999));
        Assert.Throws<InvalidOperationException>(() => CiiWriter.Write(invoice, forward));
        foreach (var invalid in new[]
        {
            invoice with { LogisticsServiceCharges = [fee with { Description = " " }] },
            invoice with { LogisticsServiceCharges = [fee with { Taxes = [] }] },
            invoice with { LogisticsServiceCharges = [fee with { Taxes = [fee.Taxes[0] with { CategoryCode = "" }] }] },
            invoice with { Charges = [invoice.Charges[0] with { VatCategoryCode = "  " }] },
            invoice with { Allowances = [invoice.Allowances[0] with { VatCategoryCode = null }] },
        })
        {
            Assert.Throws<InvalidOperationException>(() => CiiWriter.Write(invalid, forward, FacturXRelease.V110));
        }

        var bad = invoice with { LogisticsServiceCharges = [fee with { Description = "\v" }] };
        Assert.Throws<ArgumentException>(() => CiiWriter.Write(bad, forward, FacturXRelease.V110));
        Assert.True(forward.CanWrite);
        Assert.Equal(0, forward.Writes);
        Assert.Equal(0, forward.Flushes);
        CiiWriter.Write(invoice, forward, FacturXRelease.V110);
        Assert.Equal(CiiWriter.ToBytes(invoice, FacturXRelease.V110), forward.Bytes);
    }

    [Fact]
    public void A_failure_after_a_large_attachment_leaves_no_partial_invoice()
    {
        var invoice = WithAttachment();
        invoice = invoice with { Totals = invoice.Totals with { VatTotalInAccountingCurrency = 10m } };

        AssertFailure<InvalidOperationException>(invoice, "BT-111");
    }

    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void Write_matches_ToBytes_and_leaves_the_destination_open(string name)
    {
        var invoice = TestInvoices.Generated[name]();
        var expected = CiiWriter.ToBytes(invoice);
        using var forward = new ForwardOnlyStream();
        CiiWriter.Write(invoice, forward);
        Assert.True(forward.CanWrite);
        Assert.True(forward.Flushes > 0);
        Assert.Equal(expected, forward.Bytes);

        using var existing = new MemoryStream();
        existing.Write("prefix"u8);
        CiiWriter.Write(invoice, existing);
        Assert.True(existing.CanWrite);
        Assert.Equal(expected.Length + 6, existing.Position);
        Assert.Equal([.. "prefix"u8, .. expected], existing.ToArray());
    }

    [Fact]
    public void A_large_attachment_slice_is_encoded_exactly_once_without_line_breaks()
    {
        var invoice = WithAttachment();
        var attachment = invoice.SupportingDocuments[0].Attachment!;
        using var output = new MemoryStream();
        CiiWriter.Write(invoice, output);
        var bytes = output.ToArray();
        Assert.Equal(CiiWriter.ToBytes(invoice), bytes);
        Assert.Contains($">{Convert.ToBase64String(attachment.Content.Span)}</ram:AttachmentBinaryObject>",
            Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(invoice, CiiReader.Read(bytes));
    }

    [Fact]
    public void An_attachment_without_an_accessible_array_gives_identical_bytes()
    {
        var invoice = WithAttachment();
        var document = invoice.SupportingDocuments[0];
        var attachment = document.Attachment!;
        using var memory = new OpaqueMemory(attachment.Content.ToArray());
        var other = invoice with
        {
            SupportingDocuments = [document with { Attachment = attachment with { Content = memory.Memory } }],
        };

        Assert.Equal(CiiWriter.ToBytes(invoice), CiiWriter.ToBytes(other));
    }

    [Fact]
    public void A_destination_error_can_leave_an_accepted_prefix_and_propagates_unchanged()
    {
        var failure = new IOException("Destination full.");
        using var output = new ForwardOnlyStream(failure);
        var invoice = TestInvoices.Simple();

        Assert.Same(failure, Assert.Throws<IOException>(() => CiiWriter.Write(invoice, output)));
        Assert.True(output.CanWrite);
        Assert.Equal(CiiWriter.ToBytes(invoice)[..3], output.Bytes);
    }

    private static Invoice WithAttachment()
    {
        var bytes = new byte[128 * 1024 + 1];
        bytes[1] = 123;
        bytes[^2] = 255;
        return TestInvoices.Simple() with
        {
            SupportingDocuments =
            [
                new SupportingDocument
                {
                    Reference = "A",
                    Attachment = new Attachment { Content = bytes.AsMemory(1, bytes.Length - 2), MimeCode = "application/pdf", FileName = "a.pdf" },
                },
            ],
        };
    }

    private static T AssertFailure<T>(Invoice invoice, string field) where T : Exception
    {
        using var existing = new MemoryStream();
        existing.Write("existing"u8);
        existing.Position = 3;
        var error = Assert.Throws<T>(() => CiiWriter.Write(invoice, existing));
        Assert.True(existing.CanWrite);
        Assert.Equal(3, existing.Position);
        Assert.Equal("existing"u8.ToArray(), existing.ToArray());

        using var forward = new ForwardOnlyStream();
        Assert.Throws<T>(() => CiiWriter.Write(invoice, forward));
        Assert.True(forward.CanWrite);
        Assert.Equal(0, forward.Writes);
        Assert.Equal(0, forward.Flushes);
        Assert.Empty(forward.Bytes);

        Assert.Contains(field, error.Message, StringComparison.Ordinal);
        Assert.Equal(error.Message, Assert.Throws<T>(() => CiiWriter.ToBytes(invoice)).Message);
        return error;
    }

    private sealed class OpaqueMemory(byte[] bytes) : MemoryManager<byte>
    {
        public override Span<byte> GetSpan() => bytes;
        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
        public override void Unpin() => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { }
    }

    private sealed class ForwardOnlyStream(IOException? failure = null) : Stream
    {
        private bool _closed;
        public List<byte> Bytes { get; } = [];
        public int Writes { get; private set; }
        public int Flushes { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_closed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => Flushes++;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writes++;
            if (failure is not null)
            {
                Bytes.AddRange(buffer[..3]);
                throw failure;
            }

            Bytes.AddRange(buffer);
        }

        protected override void Dispose(bool disposing)
        {
            _closed = true;
            base.Dispose(disposing);
        }
    }
}
