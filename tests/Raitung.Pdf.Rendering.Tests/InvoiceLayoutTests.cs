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
        AssertAddressWindowAndSubject(page, "Rechnung", "RE-2026-1209", "09.12.2026");
        AssertValue(page, "Lieferdatum", "07.12.2026");
        var item = RowAt(page, SingleRun(page, "A1"));
        Assert.Contains("Büromöbel", item);
        Assert.Contains("10 Stück", item);
        Assert.Contains("19 %", item);
        Assert.Contains("120,00 EUR", item);
        Assert.Contains("1.200,00 EUR", item);
        AssertValue(page, "Zahlungsart", "SEPA-Überweisung");
        Assert.DoesNotContain(page, run => run.Text == "Summe der Positionsnettobeträge");
        AssertValue(page, "Nettobetrag", "1.200,00 EUR");
        AssertPrintOrder(SingleRun(page, "A1"), SingleRun(page, "Steuerpflichtig (S)"),
            SingleRun(page, "Bruttobetrag"), SingleRun(page, "Zahlbetrag"), SingleRun(page, "DE02 1203 0000 0000 2020 51"));
        AssertValue(page, "Bruttobetrag", "1.428,00 EUR");
        AssertValue(page, "Bereits gezahlt", "100,00 EUR");
        AssertValue(page, "Zahlbetrag", "1.328,00 EUR");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_sender_address_keeps_the_recipient_on_its_postal_baseline(bool longName)
    {
        var invoice = RendererFixtures.GermanInvoice();
        const string recipient = "Beispielbüro AG";
        var reference = SingleRun(ReadPages(InvoicePdfRenderer.Render(invoice))[0], recipient);
        var name = longName ? new string('W', 140) : invoice.Seller.Name;
        var street = new string('Q', 220);
        var seller = invoice.Seller with { Name = name, Address = invoice.Seller.Address! with { Line1 = street } };
        var firstPage = ReadPages(InvoicePdfRenderer.Render(invoice with { Seller = seller }))[0];
        var buyer = SingleRun(firstPage, recipient);
        Assert.Equal(reference.Baseline, buyer.Baseline);
        Assert.Equal(reference.Left, buyer.Left);

        var returnLines = firstPage.Where(run => run.Left == buyer.Left && run.Baseline > buyer.Baseline).ToArray();
        if (longName)
        {
            Assert.Empty(returnLines);
            Assert.Equal(name, string.Concat(firstPage.Where(run => run.Text.All(c => c == 'W')).Select(run => run.Text)));
        }
        else
        {
            Assert.Equal("Musterwerk GmbH · 10115 Berlin", Assert.Single(returnLines).Text);
        }
        Assert.Equal(street, string.Concat(firstPage.Where(run => run.Text.All(c => c == 'Q')).Select(run => run.Text)));
    }

    [Fact]
    public void Credit_note_positions_each_line_and_its_amounts_in_order_with_repeated_headers()
    {
        var invoice = RendererFixtures.EnglishCreditNote();
        var pages = ReadPages(InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions { Language = InvoicePdfLanguage.English }));
        Assert.True(pages.Count > 1);
        var all = pages.SelectMany(page => page).ToArray();
        AssertAddressWindowAndSubject(pages[0], "Credit note", "CN-2026-1209", "9 December 2026");
        Assert.Equal(invoice.Lines.Select(line => line.Id), all.Where(run => invoice.Lines.Any(line => line.Id == run.Text)).Select(run => run.Text));
        double? priceRight = null;
        double? netRight = null;
        foreach (var line in invoice.Lines)
        {
            var id = SingleRun(all, line.Id);
            var page = pages[id.Page - 1];
            var row = RowAt(page, id);
            var price = line.Price.NetPrice!.Value.ToString("N3", CultureInfo.InvariantCulture) + " GBP";
            var amount = Money(line.NetAmount!.Value);
            Assert.Contains(line.Item.Name, row);
            Assert.Contains("-2 pcs", row);
            Assert.Contains(price, row);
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
            var header = SingleRun(page, "Net unit price");
            var row = RowAt(page, header);
            foreach (var name in new[] { "Line", "Item", "Quantity", "VAT", "Net amount" })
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
            Assert.Contains("Taxable (S)", row);
            Assert.Contains(vat.Rate!.Value.ToString(CultureInfo.InvariantCulture) + " %", row);
            Assert.Contains(Money(vat.TaxAmount!.Value), row);
        }

        var firstIban = SingleRun(all, "DE02 1203 0000 0000 2020 51");
        var secondIban = SingleRun(all, "DE75 5121 0800 1245 1261 99");
        AssertPrintOrder(SingleRun(all, "Bank account 1"), firstIban, SingleRun(all, "Northern receipts"),
            SingleRun(all, "Bank account 2"), secondIban, SingleRun(all, "Southern receipts"));
        AssertValue(all, "Payment method", "Bank transfer");
        AssertValue(all, "Sum of line net amounts", Money(invoice.Totals.LineNetTotal!.Value));
        AssertValue(all, "Net total", Money(invoice.Totals.TaxExclusiveTotal));
        AssertPrintOrder(lastItem, SingleRun(all, Money(invoice.VatBreakdown[0].TaxableAmount!.Value)),
            SingleRun(all, "Gross total"), SingleRun(all, "Amount due"), firstIban, secondIban);
        AssertValue(all, "Gross total", Money(invoice.Totals.TaxInclusiveTotal));
        AssertValue(all, "Prepaid amount", Money(invoice.Totals.PrepaidAmount!.Value));
        AssertValue(all, "Rounding amount", Money(invoice.Totals.RoundingAmount!.Value));
        AssertValue(all, "Amount due", Money(invoice.Totals.AmountDue));
    }

    [Theory]
    [InlineData("1200.001", "1.200,001 EUR")]
    [InlineData("1200.0000", "1.200,0000 EUR")]
    public void Separate_net_subtotals_preserve_distinct_values_and_visible_decimal_precision(
        string lineTotal, string expected)
    {
        var source = RendererFixtures.GermanInvoice();
        var invoice = source with
        {
            Totals = source.Totals with { LineNetTotal = decimal.Parse(lineTotal, CultureInfo.InvariantCulture) },
        };
        var runs = ReadPages(InvoicePdfRenderer.Render(invoice)).SelectMany(page => page).ToArray();
        AssertValue(runs, "Summe der Positionsnettobeträge", expected);
        AssertValue(runs, "Nettobetrag", "1.200,00 EUR");
    }

    [Theory]
    [InlineData(InvoicePdfLanguage.German, "SCHWEIZ")]
    [InlineData(InvoicePdfLanguage.English, "SWITZERLAND")]
    public void The_international_postal_address_ends_with_the_destination_on_its_own_line(
        InvoicePdfLanguage language, string destination)
    {
        var source = RendererFixtures.GermanInvoice();
        var buyer = source.Buyer with
        {
            Address = source.Buyer.Address! with { PostCode = "8001", City = "Zürich", CountryCode = "CH" },
        };
        var pdf = InvoicePdfRenderer.Render(source with { Buyer = buyer }, new InvoicePdfRenderOptions { Language = language });
        var page = ReadPages(pdf)[0];
        var town = SingleRun(page, "8001 Zürich");
        var country = SingleRun(page, destination);
        AssertPrintOrder(town, country);
        Assert.InRange(town.Baseline - country.Baseline, 8, 18);
        Assert.Equal(town.Left, country.Left);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_complete_wrapped_recipient_address_fits_in_the_first_page_window(int nameLines)
    {
        const string namePart = "Gemeinschaftspraxis-Musterhausen";
        const double ptPerMm = 72 / 25.4;
        var source = RendererFixtures.GermanInvoice();
        var buyer = source.Buyer with
        {
            Name = string.Join(" ", Enumerable.Repeat(namePart, nameLines)),
            Address = new PostalAddress
            {
                Line1 = "Einkauf", Line2 = "Gebäude A", Line3 = "Beispielweg 5", PostCode = "8001",
                City = "Zürich", CountrySubdivision = "Kanton Zürich", CountryCode = "CH",
            },
        };
        var page = ReadPages(InvoicePdfRenderer.Render(source with { Buyer = buyer }))[0];
        string[] expected = [.. Enumerable.Repeat(namePart, nameLines), "Einkauf", "Gebäude A", "Beispielweg 5",
            "8001 Zürich", "Kanton Zürich", "SCHWEIZ"];
        var runs = page.Where(run => expected.Contains(run.Text)).ToArray();
        Assert.Equal(expected, runs.Select(run => run.Text));
        AssertPrintOrder(runs);
        Assert.All(runs, run =>
        {
            Assert.InRange(run.Left / ptPerMm, 20, 105);
            Assert.InRange(run.Right / ptPerMm, 20, 105);
            Assert.InRange(297 - run.Top / ptPerMm, 45, 90);
            Assert.InRange(297 - run.Bottom / ptPerMm, 45, 90);
        });
    }

    [Theory]
    [InlineData(InvoicePdfLanguage.German, "HUR", "10 Std.", "58", "Zahlungsart", "SEPA-Überweisung")]
    [InlineData(InvoicePdfLanguage.English, "HUR", "10 h", "58", "Payment method", "SEPA credit transfer")]
    [InlineData(InvoicePdfLanguage.German, "XBX", "10 XBX", "42", "Zahlungsart", "42")]
    [InlineData(InvoicePdfLanguage.English, "XBX", "10 XBX", "42", "Payment method", "42")]
    public void Printed_units_and_payment_means_use_the_readers_language_and_preserve_unmapped_codes(
        InvoicePdfLanguage language, string unit, string quantity, string method, string label, string payment)
    {
        var source = RendererFixtures.GermanInvoice();
        var invoice = source with
        {
            Lines = [source.Lines[0] with { UnitCode = unit }],
            PaymentInstructions = source.PaymentInstructions! with { TypeCode = method },
        };
        var pdf = InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions { Language = language });
        var all = ReadPages(pdf).SelectMany(page => page).ToArray();
        Assert.Contains(quantity, RowAt(all, SingleRun(all, invoice.Lines[0].Id)), StringComparison.Ordinal);
        AssertValue(all, label, payment);
        var embedded = HybridPdf.Extract(pdf)!.ReadInvoice();
        Assert.Equal(unit, embedded.Lines[0].UnitCode);
        Assert.Equal(method, embedded.PaymentInstructions!.TypeCode);
    }

    [Fact]
    public void Existing_IBAN_spacing_and_proprietary_account_identifiers_keep_the_supplied_text()
    {
        var source = RendererFixtures.GermanInvoice();
        const string iban = "DE02 12030000 0000 2020 51";
        const string accountId = "REF123456789";
        var invoice = source with
        {
            PaymentInstructions = source.PaymentInstructions! with
            {
                TypeCode = "30",
                CreditTransfers = [new CreditTransfer { Iban = iban }, new CreditTransfer { ProprietaryId = accountId }],
            },
        };
        var pdf = InvoicePdfRenderer.Render(invoice);
        var all = ReadPages(pdf).SelectMany(page => page).ToArray();
        AssertPrintOrder(SingleRun(all, "Bankverbindung 1"), SingleRun(all, iban),
            SingleRun(all, "Bankverbindung 2"), SingleRun(all, accountId));
        var embedded = HybridPdf.Extract(pdf)!.ReadInvoice();
        Assert.Equal(iban, embedded.PaymentInstructions!.CreditTransfers[0].Iban);
        Assert.Equal(accountId, embedded.PaymentInstructions.CreditTransfers[1].ProprietaryId);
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
    [InlineData(33, 1)]
    [InlineData(34, 2)]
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

    private static void AssertAddressWindowAndSubject(Run[] page, string title, string number, string issueDate)
    {
        const double ptPerMm = 72 / 25.4;
        const double height = 297 * ptPerMm;
        var seller = SingleRun(page, "Musterwerk GmbH");
        var returnAddress = Assert.Single(page, run =>
            run.Text.Contains("Musterwerk GmbH", StringComparison.Ordinal) &&
            run.Text.Contains("Musterstraße 4", StringComparison.Ordinal) &&
            run.Text.Contains("10115 Berlin", StringComparison.Ordinal));
        var buyer = SingleRun(page, "Beispielbüro AG");
        var street = SingleRun(page, "Beispielweg 5");
        var town = SingleRun(page, "80331 München");
        Assert.True(seller.Left > 105 * ptPerMm);
        Assert.InRange((height - returnAddress.Baseline) / ptPerMm, 45, 54);
        Assert.InRange((height - buyer.Baseline) / ptPerMm, 55, 66);
        foreach (var line in new[] { returnAddress, buyer, street, town })
        {
            Assert.InRange(line.Left / ptPerMm, 20, 26);
            Assert.True(line.Right <= 105 * ptPerMm);
            Assert.True((height - line.Bottom) / ptPerMm < 90);
        }
        Assert.Equal(buyer.Left, street.Left);
        Assert.Equal(buyer.Left, town.Left);
        var subject = SingleRun(page, title);
        AssertPrintOrder(seller, returnAddress, buyer, street, town, subject);
        var documentNumber = SingleRun(page, number);
        Assert.Equal(subject.Baseline, documentNumber.Baseline);
        Assert.True(subject.Right < documentNumber.Left);
        AssertPrintOrder(subject, SingleRun(page, issueDate));
        Assert.DoesNotContain(page, run => run.Text == "DE" && run.Left < 105 * ptPerMm &&
            run.Baseline < buyer.Baseline && run.Baseline > subject.Baseline);
    }

    private static void AssertPrintOrder(params Run[] runs)
    {
        for (var i = 1; i < runs.Length; i++)
        {
            var earlier = runs[i - 1];
            var later = runs[i];
            Assert.True(earlier.Page < later.Page || (earlier.Page == later.Page && earlier.Baseline > later.Baseline),
                $"'{earlier.Text}' must appear above '{later.Text}' or on an earlier page.");
        }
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
