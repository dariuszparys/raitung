namespace Raitung.Pdf.Rendering;

/// <summary>Renders Factur-X EN 16931 commercial invoices (380) and credit notes (381) on A4 pages.</summary>
public static class InvoicePdfRenderer
{
    private static readonly Lazy<byte[]> s_font = new(LoadFont);

    /// <summary>Creates a PDF/A-3b document with visible invoice pages and the matching CII XML attachment.</summary>
    /// <param name="invoice">The invoice with its stored line amounts, VAT breakdown and totals.</param>
    /// <param name="options">Display language and metadata timestamp. Defaults to German and the issue date at midnight UTC.</param>
    /// <returns>The complete Factur-X document, with <c>factur-x.xml</c> as its associated alternative.</returns>
    /// <exception cref="InvoicePdfRenderException">The profile, document type, text or layout cannot be rendered, or a required display value is missing.</exception>
    /// <exception cref="HybridPdfException">The hybrid writer could not process the carrier.</exception>
    public static byte[] Render(Invoice invoice, InvoicePdfRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var carrier = RenderCarrier(invoice, options?.Language ?? InvoicePdfLanguage.German);
        var timestamp = options?.Timestamp ?? new DateTimeOffset(invoice.IssueDate, TimeOnly.MinValue, TimeSpan.Zero);
        return HybridPdf.Create(carrier, invoice, new HybridPdfOptions { Timestamp = timestamp });
    }

    internal static byte[] RenderCarrier(Invoice invoice, InvoicePdfLanguage language)
    {
        try
        {
            var display = InvoiceDisplayMapper.Map(invoice, language);
            return InvoiceLayout.Render(display, language, s_font.Value);
        }
        catch (InvoiceDisplayException exception)
        {
            throw new InvoicePdfRenderException(exception.Message, exception);
        }
    }

    private static byte[] LoadFont()
    {
        using var stream = typeof(InvoicePdfRenderer).Assembly.GetManifestResourceStream("Raitung.Pdf.Rendering/Lato-Regular.ttf")
            ?? throw new InvalidOperationException("The bundled Lato Regular font is missing.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
