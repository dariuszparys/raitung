using System.Globalization;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Raitung.Pdf.Rendering.Tests;

// Inspect the serialized page with a different PDF implementation. Never use the renderer's rows or measurements
// as expected output: a misplaced amount could otherwise pass both the layout and its own oracle.
public sealed class InvoiceLayoutTests
{
    [Fact]
    public void German_invoice_fits_one_A4_page_with_a_buyer_address_and_distinct_totals()
    {
        var pdf = InvoicePdfRenderer.Render(RendererFixtures.GermanInvoice());
        var page = Assert.Single(ReadPages(pdf));
        var buyer = SingleRun(page, "Beispielbüro AG");
        var seller = SingleRun(page, "Musterwerk GmbH");
        Assert.True(buyer.Left < seller.Left && buyer.Baseline > 600);
        Assert.InRange(SingleRun(page, "80331 München").Left, buyer.Left - 1, buyer.Left + 1);
        Assert.Contains(page, run => run.Text == "Rechnung");
        AssertValue(page, "Lieferdatum", "07.12.2026");
        var item = RowAt(page, SingleRun(page, "A1"));
        Assert.Contains("Büromöbel", item);
        Assert.Contains("10 C62", item);
        Assert.Contains("120,00 EUR", item);
        Assert.Contains("1.200,00 EUR", item);
        AssertValue(page, "Bruttobetrag", "1.428,00 EUR");
        AssertValue(page, "Bereits gezahlt", "100,00 EUR");
        AssertValue(page, "Zahlbetrag", "1.328,00 EUR");
    }

    [Fact]
    public void Credit_note_positions_each_line_and_its_amounts_in_order_with_repeated_headers()
    {
        var invoice = RendererFixtures.EnglishCreditNote();
        var pages = ReadPages(InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions { Language = InvoicePdfLanguage.English }));
        Assert.True(pages.Count > 1);
        var all = pages.SelectMany(page => page).ToArray();
        Assert.Equal(invoice.Lines.Select(line => line.Id), all.Where(run => invoice.Lines.Any(line => line.Id == run.Text)).Select(run => run.Text));
        double? priceRight = null;
        double? netRight = null;
        foreach (var line in invoice.Lines)
        {
            var id = SingleRun(all, line.Id);
            var page = pages[id.Page - 1];
            var row = RowAt(page, id);
            var price = line.Price.NetPrice.ToString("N3", CultureInfo.InvariantCulture) + " GBP";
            var amount = Money(line.NetAmount);
            Assert.Contains(line.Item.Name, row);
            Assert.Contains("-2 C62", row);
            Assert.Contains(price, row);
            Assert.Contains(line.VatCategoryCode!, row);
            Assert.Contains(line.VatRate!.Value.ToString(CultureInfo.InvariantCulture) + " %", row);
            Assert.Contains(amount, row);
            var cells = page.Where(run => run.Baseline == id.Baseline).ToArray();
            var unitPrice = SingleRun(cells, price);
            var net = SingleRun(cells, amount);
            Assert.True(id.Left < unitPrice.Left && unitPrice.Right < net.Left);
            priceRight ??= unitPrice.Right;
            netRight ??= net.Right;
            Assert.InRange(unitPrice.Right, priceRight.Value - 0.02, priceRight.Value + 0.02);
            Assert.InRange(net.Right, netRight.Value - 0.02, netRight.Value + 0.02);
        }

        var firstItem = SingleRun(all, invoice.Lines[0].Id);
        var lastItem = SingleRun(all, invoice.Lines[^1].Id);
        for (var n = firstItem.Page; n <= lastItem.Page; n++)
        {
            var page = pages[n - 1];
            var header = SingleRun(page, "Unit price");
            var row = RowAt(page, header);
            foreach (var name in new[] { "Line", "Item", "Quantity", "VAT", "Net" })
            {
                Assert.Contains(name, row);
            }
            Assert.All(page.Where(run => invoice.Lines.Any(line => line.Id == run.Text)),
                id => Assert.True(header.Baseline > id.Baseline));
        }

        var lineNine = SingleRun(all, "L09");
        var lineTen = SingleRun(all, "L10");
        Assert.True(lineTen.Page > lineNine.Page);
        // Recover the descriptions in painting order. Ignore the repeated headers, continuation labels and page
        // furniture between fragments. Verify every word, including the first and last record at the break.
        var fragments = all.SkipWhile(run => run != lineNine).TakeWhile(run => run != lineTen)
            .SelectMany(run => run.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(word => word is "Inspection" or "record" or "for" or "the" or "returned" or "component." ||
                (word.Length == 3 && word.All(char.IsAsciiDigit)));
        var expected = invoice.Lines[8].Item.Description!.Split(['\n', ' '], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, fragments);

        foreach (var vat in invoice.VatBreakdown)
        {
            var basis = SingleRun(all, Money(vat.TaxableAmount!.Value));
            var row = RowAt(pages[basis.Page - 1], basis);
            Assert.Contains(vat.CategoryCode!, row);
            Assert.Contains(vat.Rate!.Value.ToString(CultureInfo.InvariantCulture) + " %", row);
            Assert.Contains(Money(vat.TaxAmount!.Value), row);
        }

        var accountValues = all.Where(run => invoice.PaymentInstructions!.CreditTransfers.Any(account =>
            run.Text == account.Iban || run.Text == account.AccountName)).Select(run => run.Text);
        Assert.Equal(["DE02120300000000202051", "Northern receipts", "DE75512108001245126199", "Southern receipts"], accountValues);
        AssertValue(all, "Gross total", Money(invoice.Totals.TaxInclusiveTotal));
        AssertValue(all, "Prepaid amount", Money(invoice.Totals.PrepaidAmount!.Value));
        AssertValue(all, "Rounding amount", Money(invoice.Totals.RoundingAmount!.Value));
        AssertValue(all, "Amount due", Money(invoice.Totals.AmountDue));
    }

    [Fact]
    public void A_long_unbroken_item_description_wraps_without_losing_or_duplicating_characters()
    {
        const string marker = "QZ";
        var token = string.Concat(Enumerable.Repeat(marker, 160));
        var invoice = RendererFixtures.GermanInvoice();
        var line = invoice.Lines[0];
        var bytes = InvoicePdfRenderer.Render(invoice with { Lines = [line with { Item = line.Item with { Description = token } }] });
        var fragments = ReadPages(bytes).SelectMany(page => page).Select(run => run.Text)
            .Where(text => text.Length > 0 && text.All(c => marker.Contains(c, StringComparison.Ordinal))).ToList();
        Assert.True(fragments.Count > 1);
        Assert.Equal(token, string.Concat(fragments));
    }

    [Fact]
    public void Long_identifiers_continue_in_their_column_and_wide_prices_keep_their_precision()
    {
        var source = RendererFixtures.GermanInvoice();
        var id = new string('W', 620);
        var line = source.Lines[0] with { Id = id, Price = new PriceDetails { NetPrice = 123456789012345.123456m } };
        var pages = ReadPages(InvoicePdfRenderer.Render(source with { Lines = [line] }));
        var fragments = pages.SelectMany(page => page).Where(run => run.Text.All(c => c == 'W')).ToArray();
        Assert.True(fragments[^1].Page > fragments[0].Page);
        Assert.Equal(id, string.Concat(fragments.Select(run => run.Text)));
        Assert.All(fragments, run => Assert.Equal(fragments[0].Left, run.Left));
        Assert.Contains(pages[0], run => run.Text == "Position 1");
        Assert.Contains(pages[1], run => run.Text == "Position 1 (Fortsetzung)");
        AssertValue(pages.SelectMany(page => page), "Einzelpreis (netto)", "123.456.789.012.345,123456 EUR");
    }

    [Theory]
    [InlineData(38, 1)]
    [InlineData(39, 2)]
    public void The_last_fitting_row_stays_on_the_page_and_one_more_baseline_moves_it_whole(int count, int expectedPage)
    {
        var source = RendererFixtures.GermanInvoice();
        var line = source.Lines[0];
        var description = string.Join("\n", Enumerable.Repeat("Boundary", count));
        var invoice = source with { Lines = [line with { Item = line.Item with { Description = description } }] };
        var runs = ReadPages(InvoicePdfRenderer.Render(invoice)).SelectMany(page => page).ToArray();
        Assert.Equal(expectedPage, SingleRun(runs, line.Id).Page);
        Assert.Equal(Enumerable.Repeat(expectedPage, count), runs.Where(run => run.Text == "Boundary").Select(run => run.Page));
    }

    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture) + " GBP";

    private static Run SingleRun(IEnumerable<Run> runs, string text) => Assert.Single(runs, run => run.Text == text);

    private static string RowAt(IEnumerable<Run> runs, Run anchor) => string.Join(" ", runs
        .Where(run => run.Page == anchor.Page && run.Baseline == anchor.Baseline).OrderBy(run => run.Left).Select(run => run.Text));

    private static void AssertValue(IEnumerable<Run> runs, string label, string value)
    {
        var field = SingleRun(runs, label);
        Assert.Contains(value, RowAt(runs, field), StringComparison.Ordinal);
    }

    private static List<Run[]> ReadPages(byte[] bytes)
    {
        using var pdf = PdfDocument.Open(bytes);
        var pages = new List<Run[]>();
        foreach (var page in pdf.GetPages())
        {
            Assert.InRange(page.Width, 595.25, 595.31);
            Assert.InRange(page.Height, 841.86, 841.92);
            var runs = page.Letters.GroupBy(letter => letter.TextSequence)
                .Select(group => ReadRun(page.Number, [.. group])).ToArray();
            Assert.NotEmpty(runs);
            for (var i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                Assert.InRange(run.Left, 0, page.Width);
                Assert.InRange(run.Right, run.Left, page.Width);
                Assert.InRange(run.Bottom, 0, page.Height);
                Assert.InRange(run.Top, run.Bottom, page.Height);
                foreach (var previous in runs.Take(i))
                {
                    var overlapX = Math.Min(run.Right, previous.Right) - Math.Max(run.Left, previous.Left);
                    var overlapY = Math.Min(run.Top, previous.Top) - Math.Max(run.Bottom, previous.Bottom);
                    Assert.True(overlapX < 0.1 || overlapY < 0.1,
                        FormattableString.Invariant($"Page {page.Number}: '{run.Text}' overlaps '{previous.Text}' ({overlapX:F2} by {overlapY:F2} pt)."));
                }
            }
            pages.Add(runs);
        }
        return pages;
    }

    private static Run ReadRun(int page, Letter[] letters)
    {
        var ink = letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).ToArray();
        return new Run(page, string.Concat(letters.Select(letter => letter.Value)), letters[0].StartBaseLine.X,
            letters[^1].EndBaseLine.X, letters[0].StartBaseLine.Y,
            ink.Length == 0 ? letters[0].StartBaseLine.Y : ink.Min(letter => letter.BoundingBox.Bottom),
            ink.Length == 0 ? letters[0].StartBaseLine.Y : ink.Max(letter => letter.BoundingBox.Top));
    }

    private sealed record Run(int Page, string Text, double Left, double Right, double Baseline, double Bottom, double Top);
}
