using UglyToad.PdfPig;

namespace Raitung.Pdf.Rendering.Tests;

public sealed class InvoiceNumberLayoutTests
{
    [Fact]
    public void An_invoice_number_wider_than_its_column_is_found_as_one_visible_value()
    {
        const string number = "INV-2026-EUROPE-NORTH-WAREHOUSE-DELIVERY-004713";
        var invoice = RendererFixtures.GermanInvoice() with { Number = number };
        var pdf = InvoicePdfRenderer.Render(invoice);
        var report = HybridPdf.CheckConsistency(pdf);
        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(PdfConsistencyOutcome.Found, Assert.Single(report.Checks, check => check.Term == "BT-1").Outcome);

        using var document = PdfDocument.Open(pdf);
        var page = Assert.Single(document.GetPages(TestContext.Current.CancellationToken));
        var run = Assert.Single(page.Letters.GroupBy(letter => letter.TextSequence),
            letters => string.Concat(letters.Select(letter => letter.Value)) == number);
        Assert.True(run.Last().EndBaseLine.X - run.First().StartBaseLine.X > 205);
    }

    [Fact]
    public void An_invoice_number_wider_than_the_printable_page_is_wrapped_and_preserved()
    {
        var number = new string('W', 220);
        var pdf = InvoicePdfRenderer.Render(RendererFixtures.GermanInvoice() with { Number = number });
        using var document = PdfDocument.Open(pdf);
        var parts = document.GetPages(TestContext.Current.CancellationToken).SelectMany(page => page.Letters.GroupBy(letter => letter.TextSequence))
            .Select(letters => string.Concat(letters.Select(letter => letter.Value)))
            .Where(text => text.Length > 0 && text.All(character => character == 'W')).ToArray();

        Assert.True(parts.Length > 1);
        Assert.Equal(number, string.Concat(parts));
    }
}
