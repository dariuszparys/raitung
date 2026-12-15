using Raitung;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Pdf.Rendering;
using Raitung.Pdf.Rendering.Tests;
using Raitung.Validation;

var output = args.Single();
Directory.CreateDirectory(output);
var german = RendererFixtures.GermanInvoice();
Write("rendered-invoice-de.pdf", german, InvoicePdfRenderer.Render(german));
var longInvoice = RendererFixtures.LongGermanInvoice();
Write("rendered-invoice-de-long.pdf", longInvoice, InvoicePdfRenderer.Render(longInvoice));
var options = new InvoicePdfRenderOptions
{
    Language = InvoicePdfLanguage.English,
    Timestamp = new DateTimeOffset(2026, 12, 4, 17, 15, 30, TimeSpan.Zero),
};
var english = RendererFixtures.EnglishCreditNote();
Write("rendered-credit-note-en.pdf", english, InvoicePdfRenderer.Render(english, options));
var shortCredit = RendererFixtures.ShortEnglishCreditNote();
Write("rendered-credit-note-en-short.pdf", shortCredit, InvoicePdfRenderer.Render(shortCredit, options));

void Write(string name, Invoice invoice, byte[] pdf)
{
    var attachment = HybridPdf.Extract(pdf);
    if (attachment is not { IsAssociatedFile: true, FileName: "factur-x.xml", Relationship: AttachmentRelationship.Alternative }
        || !attachment.Xml.Span.SequenceEqual(CiiWriter.ToBytes(invoice)))
    {
        throw new InvalidDataException($"{name}: the associated invoice differs from the original CII.");
    }

    var validation = new InvoiceValidator().ValidatePdf(pdf);
    if (!validation.IsValid)
    {
        throw new InvalidDataException($"{name}: {validation}: {string.Join(", ", validation.Findings)}");
    }

    var consistency = HybridPdf.CheckConsistency(pdf);
    if (!consistency.IsConsistent || consistency.Findings.Count > 0)
    {
        throw new InvalidDataException($"{name}: {consistency.Status}: {string.Join(", ", consistency.Findings)}");
    }

    File.WriteAllBytes(Path.Combine(output, name), pdf);
}
