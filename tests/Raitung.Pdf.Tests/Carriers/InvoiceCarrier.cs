using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Raitung.CodeLists;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>How a rendered carrier prints dates, amounts, VAT identifiers and IBANs.</summary>
public enum CarrierStyle
{
    /// <summary><c>03.12.2026</c>, <c>1.190,00 €</c>, <c>DE123456789</c>, the IBAN in groups of four.</summary>
    German,

    /// <summary><c>3 December 2026</c>, <c>EUR 1,190.00</c>, <c>DE 123 456 789</c>, the IBAN without spaces.</summary>
    English,
}

/// <summary>Where a rendered carrier puts its blocks.</summary>
internal sealed record CarrierLayout
{
    /// <summary>The page of the totals and the payment details; the pages before it hold the rest.</summary>
    public int TotalsPage { get; init; } = 1;

    /// <summary>Appends a page whose only content is an image, as a scanner produces it.</summary>
    public bool ScannedLastPage { get; init; }
}

/// <summary>
/// Renders an invoice as a carrier PDF with QuestPDF, printing the fields the consistency check compares and the lines.
/// Test tooling only. It formats every value itself, not with the production print forms, so that the tests do not
/// check that code against itself.
/// </summary>
/// <remarks>
/// Every value stands in its own block across the full width, one block under the other: the text reader joins all
/// letters of a baseline across the page, so a neighbouring column could change what a value reads as (an address
/// ending in <c>1</c> left of <c>190,00 €</c> would read as <c>1 190,00</c>). The spaces inside a value are
/// no-break spaces, so that QuestPDF cannot wrap there; the reader treats them as any other space. In the lines table
/// a unit stands between the quantity and the amounts, so that no bare number precedes an amount.
/// </remarks>
internal static class InvoiceCarrier
{
    private const char NoBreakSpace = ' ';

    private static readonly DateTimeOffset s_created = new(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1));

    private static readonly string[] s_englishMonths =
    [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December",
    ];

    static InvoiceCarrier() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>Renders <paramref name="printed"/> in the given style.</summary>
    public static byte[] Render(Invoice printed, CarrierStyle style, CarrierLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(printed);
        layout ??= new CarrierLayout();
        var german = style == CarrierStyle.German;
        var creditNote = printed.TypeCode == InvoiceTypeCodes.CreditNote;
        var currency = printed.CurrencyCode;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(20, Unit.Millimetre);
                page.DefaultTextStyle(text => text.FontSize(10));
                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    column.Item().Text(german ? (creditNote ? "Gutschrift" : "Rechnung") : (creditNote ? "Credit note" : "Invoice"))
                        .FontSize(16).Bold();

                    column.Item().Text(Party(printed.Seller));
                    if (printed.Seller.VatIdentifier is { } sellerVat)
                    {
                        column.Item().Text((german ? "USt-IdNr.: " : "VAT ID: ") + VatId(sellerVat, style));
                    }

                    column.Item().Text((german ? "An: " : "To: ") + Party(printed.Buyer));
                    if (printed.Buyer.VatIdentifier is { } buyerVat)
                    {
                        column.Item().Text((german ? "USt-IdNr. des Käufers: " : "Buyer VAT ID: ") + VatId(buyerVat, style));
                    }

                    column.Item().Text((german ? "Rechnungsnummer: " : "Invoice number: ") + printed.Number);
                    column.Item().Text((german ? "Rechnungsdatum: " : "Invoice date: ") + Date(printed.IssueDate, style));
                    if (printed.PaymentDueDate is { } due)
                    {
                        column.Item().Text((german ? "Fällig am: " : "Due date: ") + Date(due, style));
                    }

                    if (printed.Lines.Count > 0)
                    {
                        column.Item().PaddingVertical(6).Table(table => Lines(table, printed, style));
                    }

                    for (var number = 2; number <= layout.TotalsPage; number++)
                    {
                        column.Item().PageBreak();
                        if (number < layout.TotalsPage)
                        {
                            var target = layout.TotalsPage.ToString(CultureInfo.InvariantCulture);
                            column.Item().Text(german ? $"Fortsetzung auf Seite {target}." : $"Continued on page {target}.");
                        }
                    }

                    var totals = printed.Totals;
                    column.Item().Text((german ? "Nettobetrag: " : "Net total: ") + Amount(totals.TaxExclusiveTotal, currency, style));
                    if (totals.VatTotal is { } vat)
                    {
                        column.Item().Text((german ? "Umsatzsteuer: " : "VAT: ") + Amount(vat, currency, style));
                    }

                    column.Item().Text((german ? "Gesamtbetrag: " : "Total: ") + Amount(totals.TaxInclusiveTotal, currency, style)).Bold();
                    column.Item().Text((german ? "Zahlbetrag: " : "Amount due: ") + Amount(totals.AmountDue, currency, style));

                    foreach (var transfer in printed.PaymentInstructions?.CreditTransfers ?? [])
                    {
                        if (transfer.Iban is { } iban)
                        {
                            column.Item().Text("IBAN: " + Iban(iban, style));
                        }
                    }

                    column.Item().Text(german ? "Testdokument mit erfundenen Angaben." : "Test document with invented data.").FontSize(8);
                });
            });

            if (layout.ScannedLastPage)
            {
                var image = Png.Gradient(64, 32);
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(20, Unit.Millimetre);
                    page.Content().Width(160).Image(image);
                });
            }
        });

        return document
            .WithMetadata(new DocumentMetadata
            {
                Title = $"{(german ? "Rechnung" : "Invoice")} {printed.Number}",
                Author = printed.Seller.Name ?? string.Empty,
                Creator = "Raitung test carriers",
                CreationDate = s_created,
                ModifiedDate = s_created,
            })
            .GeneratePdf();
    }

    /// <summary>An amount as the style prints it, with its currency: <c>1.190,00 €</c> or <c>EUR 1,190.00</c>.</summary>
    public static string Amount(decimal value, string currency, CarrierStyle style, string pattern = "#,##0.00")
    {
        var number = Number(value, style, pattern);
        return style == CarrierStyle.German
            ? number + NoBreakSpace + (currency == "EUR" ? "€" : currency)
            : currency + NoBreakSpace + number;
    }

    /// <summary>A date as the style prints it: <c>03.12.2026</c> or <c>3 December 2026</c>.</summary>
    public static string Date(DateOnly value, CarrierStyle style) => style == CarrierStyle.German
        ? value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
        : string.Join(
            NoBreakSpace,
            value.Day.ToString(CultureInfo.InvariantCulture),
            s_englishMonths[value.Month - 1],
            value.Year.ToString(CultureInfo.InvariantCulture));

    /// <summary>A VAT identifier as the style prints it: unchanged, or the prefix and then groups of three.</summary>
    public static string VatId(string value, CarrierStyle style)
        => style == CarrierStyle.German ? value : string.Join(NoBreakSpace, [value[..2], .. Groups(value[2..], 3)]);

    /// <summary>An IBAN as the style prints it: in groups of four, or unchanged.</summary>
    public static string Iban(string value, CarrierStyle style)
        => style == CarrierStyle.German ? string.Join(NoBreakSpace, Groups(value, 4)) : value;

    private static void Lines(TableDescriptor table, Invoice printed, CarrierStyle style)
    {
        var german = style == CarrierStyle.German;
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(28);
            columns.RelativeColumn();
            columns.ConstantColumn(40);
            columns.ConstantColumn(36);
            columns.ConstantColumn(80);
            columns.ConstantColumn(80);
            columns.ConstantColumn(36);
        });

        string[] header = german
            ? ["Pos.", "Bezeichnung", "Menge", "Einheit", "Einzelpreis", "Betrag", "USt."]
            : ["No.", "Item", "Qty", "Unit", "Price", "Amount", "VAT"];
        foreach (var title in header)
        {
            table.Cell().Text(title).FontSize(9).Bold();
        }

        foreach (var line in printed.Lines)
        {
            table.Cell().Text(line.Id).FontSize(9);
            table.Cell().Text(line.Item.Name).FontSize(9);
            table.Cell().AlignRight().Text(Number(line.Quantity!.Value, style, "#,##0.####")).FontSize(9);
            table.Cell().PaddingLeft(4).Text(line.UnitCode ?? "-").FontSize(9);
            table.Cell().AlignRight().Text(Amount(line.Price.NetPrice!.Value, printed.CurrencyCode, style, "#,##0.00##")).FontSize(9);
            table.Cell().AlignRight().Text(Amount(line.NetAmount!.Value, printed.CurrencyCode, style)).FontSize(9);
            table.Cell().AlignRight().Text(line.VatRate is { } rate ? Number(rate, style, "0.##") + (german ? $"{NoBreakSpace}%" : "%") : "-").FontSize(9);
        }
    }

    private static string Party(Party party)
    {
        var address = party.Address;
        string?[] parts = [party.Name, address?.Line1, string.Join(' ', new[] { address?.PostCode, address?.City }.Where(x => !string.IsNullOrEmpty(x)))];
        return string.Join(", ", parts.Where(x => !string.IsNullOrEmpty(x)));
    }

    private static string Number(decimal value, CarrierStyle style, string pattern)
    {
        var text = Math.Abs(value).ToString(pattern, CultureInfo.InvariantCulture);
        if (style == CarrierStyle.German)
        {
            text = string.Concat(text.Select(c => c switch { '.' => ',', ',' => '.', _ => c }));
        }

        return value < 0 ? "-" + text : text;
    }

    private static IEnumerable<string> Groups(string value, int size)
    {
        for (var start = 0; start < value.Length; start += size)
        {
            yield return value.Substring(start, Math.Min(size, value.Length - start));
        }
    }
}
