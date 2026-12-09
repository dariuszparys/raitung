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
    public void The_consistency_check_finds_the_complete_invoice_number_across_multiple_baselines()
    {
        var number = string.Concat(Enumerable.Repeat("QXZZQ", 58));
        var pdf = InvoicePdfRenderer.Render(RendererFixtures.GermanInvoice() with { Number = number });
        using var document = PdfDocument.Open(pdf);
        var lines = document.GetPage(1, TestContext.Current.CancellationToken).Letters.GroupBy(letter => letter.StartBaseLine.Y)
            .OrderByDescending(line => line.Key)
            .Select(line => string.Concat(line.OrderBy(letter => letter.StartBaseLine.X).Select(letter => letter.Value)))
            .Where(text => text.All(c => c is 'Q' or 'X' or 'Z')).ToArray();
        Assert.True(lines.Length >= 3);
        Assert.Equal(number, string.Concat(lines));

        var report = HybridPdf.CheckConsistency(pdf);
        var check = Assert.Single(report.Checks, item => item.Term == "BT-1");
        Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome);
        Assert.Equal(1, check.Page);
        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
    }

    [Fact]
    public void A_wrapped_invoice_number_moves_to_the_next_page_when_the_letterhead_fills_the_first()
    {
        var source = RendererFixtures.GermanInvoice();
        var invoice = source with
        {
            Number = new string('Q', 125),
            Seller = source.Seller with { AdditionalLegalInformation = string.Join('\n', Enumerable.Repeat("Register", 48)) },
        };

        var pdf = InvoicePdfRenderer.Render(invoice);
        var report = HybridPdf.CheckConsistency(pdf);

        var number = Assert.Single(report.Checks, check => check.Term == "BT-1");
        Assert.Equal(PdfConsistencyOutcome.Found, number.Outcome);
        Assert.Equal(2, number.Page);
        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
    }
}
