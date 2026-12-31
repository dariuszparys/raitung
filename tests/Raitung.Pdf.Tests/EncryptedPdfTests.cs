using System.Text;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

/// <summary>Reading invoices from encrypted PDFs, which many senders protect without a password to open them.</summary>
public sealed class EncryptedPdfTests
{
    private static readonly byte[] s_hybrid = HybridPdf.Create(
        InvoiceCarrier.Render(TestInvoices.Simple(), CarrierStyle.German), TestInvoices.Simple());

    [Theory]
    [InlineData(40)]
    [InlineData(128)]
    [InlineData(256)]
    public void An_invoice_that_opens_without_a_password_is_read_like_the_original(int bits)
    {
        var pdf = CarrierFactory.EncryptWithoutPassword(s_hybrid, bits);

        Assert.Equal(HybridPdf.Extract(s_hybrid)!.Xml, HybridPdf.Extract(pdf)!.Xml);
        Assert.Equal(HybridPdf.CheckConsistency(s_hybrid), HybridPdf.CheckConsistency(pdf));
        Assert.Equal(HybridPdf.CheckMetadata(s_hybrid), HybridPdf.CheckMetadata(pdf));
        Assert.Contains(HybridPdf.Check(pdf), p => p.Kind == PdfProblemKind.Encrypted);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(128)]
    [InlineData(256)]
    public void A_pdf_that_forbids_copying_text_gives_its_invoice_but_no_comparison(int bits)
    {
        var pdf = CarrierFactory.EncryptWithoutPassword(s_hybrid, bits, allowCopying: false);

        Assert.Equal(HybridPdf.Extract(s_hybrid)!.Xml, HybridPdf.Extract(pdf)!.Xml);
        Assert.Equal(PdfMetadataStatus.Consistent, HybridPdf.CheckMetadata(pdf).Status);
        var check = HybridPdf.CheckConsistencyWithXmp(pdf);
        Assert.Equal("factur-x.xml", check.AttachmentName);
        Assert.Equal(PdfConsistencyStatus.NotCheckable, check.Report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.TextExtractionNotPermitted, check.Report.NotCheckableReason);
        Assert.Equal(["The PDF does not permit copying its text."], check.Report.Notices);
        Assert.Empty(check.Report.Checks);
    }

    [Fact]
    public void A_missing_invoice_comes_before_the_copy_permission()
    {
        var pdf = CarrierFactory.EncryptWithoutPassword(CarrierFactory.Simple(), 256, allowCopying: false);

        Assert.Equal(PdfConsistencyNotCheckableReason.NoInvoice, HybridPdf.CheckConsistency(pdf).NotCheckableReason);
    }

    [Fact]
    public void The_message_tells_a_needed_password_from_unsupported_encryption()
    {
        var locked = CarrierFactory.Encrypt(s_hybrid, userPassword: "secret");
        // Another security handler. No password would help. The name keeps its length, so the offsets stay valid.
        var foreign = Replace(CarrierFactory.EncryptWithoutPassword(s_hybrid, 256), "/Filter /Standard", "/Filter /Strange1");

        AssertRefused(locked, "The PDF is encrypted and needs a password to open.");
        AssertRefused(foreign, "The PDF is encrypted in a way that cannot be read, such as with a certificate, or its encryption settings are damaged.");
    }

    private static void AssertRefused(byte[] pdf, string message)
    {
        var expected = new PdfProblem(PdfProblemKind.Encrypted, message);
        Assert.Equal([expected], Assert.Throws<HybridPdfException>(() => HybridPdf.Extract(pdf)).Problems);
        Assert.Equal([expected], Assert.Throws<HybridPdfException>(() => HybridPdf.CheckConsistency(pdf)).Problems);
        Assert.Equal([expected], HybridPdf.Check(pdf));
        Assert.Equal([expected], Assert.Throws<HybridPdfException>(() => HybridPdf.Create(pdf, TestInvoices.Simple())).Problems);
    }

    private static byte[] Replace(byte[] pdf, string value, string replacement)
    {
        Assert.Equal(value.Length, replacement.Length);
        var copy = pdf.ToArray();
        var at = copy.AsSpan().IndexOf(Encoding.ASCII.GetBytes(value));
        Assert.True(at >= 0, $"The PDF has no '{value}'.");
        Encoding.ASCII.GetBytes(replacement).CopyTo(copy, at);
        return copy;
    }
}
