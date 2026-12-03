using Balsoft.Hive.EInvoice;
using Balsoft.Hive.EInvoice.Pdf;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

// Usage: Tools questpdf <output.pdf>
//        Tools migradoc <output.pdf>
//        Tools balsoft <carrier.pdf> <invoice.xml> <output.pdf>
switch (args)
{
    case ["questpdf", var output]:
        QuestPdfCarrier(output);
        return 0;
    case ["migradoc", var output]:
        MigraDocCarrier(output);
        return 0;
    case ["balsoft", var carrier, var xml, var output]:
        var options = new HybridPdfOptions
        {
            Timestamp = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero),
            Log = Console.WriteLine,
        };
        File.WriteAllBytes(output, HybridPdf.Create(File.ReadAllBytes(carrier), File.ReadAllBytes(xml), InvoiceProfile.EN16931, options));
        return 0;
    default:
        Console.Error.WriteLine("usage: Tools questpdf|migradoc <output.pdf> | balsoft <carrier.pdf> <invoice.xml> <output.pdf>");
        return 2;
}

static void QuestPdfCarrier(string output)
{
    // The Community licence covers evaluation; QuestPDF is not a dependency of the library.
    QuestPDF.Settings.License = LicenseType.Community;

    QuestPDF.Fluent.Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(20, QuestPDF.Infrastructure.Unit.Millimetre);
        page.DefaultTextStyle(style => style.FontSize(10));
        page.Content().Column(column =>
        {
            column.Spacing(8);
            column.Item().Text("Rechnung RE-2026-0001").FontSize(18).Bold();
            column.Item().Text("Beispiel AG, Beispielweg 2, 80331 München");
            column.Item().Text("Muster Software GmbH, Musterstraße 1, 10115 Berlin, USt-IdNr. DE123456789");
            column.Item().Text("Rechnungsdatum: 03.12.2026 · Leistungsdatum: 30.11.2026 · Fällig am: 02.01.2027");
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(30);
                    columns.RelativeColumn();
                    columns.ConstantColumn(60);
                    columns.ConstantColumn(80);
                    columns.ConstantColumn(80);
                });
                foreach (var header in new[] { "Pos.", "Bezeichnung", "Menge", "Einzelpreis", "Betrag" })
                {
                    table.Cell().BorderBottom(0.5f).Padding(3).Text(header).Bold();
                }

                foreach (var cell in new[] { "1", "Beratung Softwarearchitektur", "10 Std.", "100,00 €", "1.000,00 €" })
                {
                    table.Cell().Padding(3).Text(cell);
                }
            });
            column.Item().AlignRight().Text("Nettobetrag 1.000,00 €");
            column.Item().AlignRight().Text("Umsatzsteuer 19 % 190,00 €");
            column.Item().AlignRight().Text("Rechnungsbetrag 1.190,00 €").Bold();
            column.Item().Text("Zahlbar per Überweisung auf IBAN DE02 1203 0000 0000 2020 51. Testdokument mit erfundenen Angaben.").FontSize(8);
        });
    })).GeneratePdf(output);
}

static void MigraDocCarrier(string output)
{
    GlobalFontSettings.FontResolver = new FileFontResolver();

    var document = new MigraDoc.DocumentObjectModel.Document();
    document.Info.Title = "Rechnung RE-2026-0001";
    document.Styles["Normal"]!.Font.Name = "Arial";
    document.Styles["Normal"]!.Font.Size = 10;

    var section = document.AddSection();
    var title = section.AddParagraph("Rechnung RE-2026-0001");
    title.Format.Font.Size = 18;
    title.Format.Font.Bold = true;
    title.Format.SpaceAfter = "8mm";
    section.AddParagraph("Beispiel AG, Beispielweg 2, 80331 München");
    section.AddParagraph("Muster Software GmbH, Musterstraße 1, 10115 Berlin, USt-IdNr. DE123456789");
    section.AddParagraph("Rechnungsdatum: 03.12.2026 · Leistungsdatum: 30.11.2026 · Fällig am: 02.01.2027").Format.SpaceAfter = "6mm";

    var table = section.AddTable();
    foreach (var width in new[] { "1.2cm", "7cm", "2.2cm", "3cm", "3cm" })
    {
        table.AddColumn(width);
    }

    var header = table.AddRow();
    header.Format.Font.Bold = true;
    header.Borders.Bottom.Width = 0.5;
    var headers = new[] { "Pos.", "Bezeichnung", "Menge", "Einzelpreis", "Betrag" };
    var cells = new[] { "1", "Beratung Softwarearchitektur", "10 Std.", "100,00 €", "1.000,00 €" };
    var row = table.AddRow();
    for (var i = 0; i < headers.Length; i++)
    {
        header.Cells[i].AddParagraph(headers[i]);
        row.Cells[i].AddParagraph(cells[i]);
    }

    section.AddParagraph("Nettobetrag 1.000,00 €").Format.Alignment = ParagraphAlignment.Right;
    section.AddParagraph("Umsatzsteuer 19 % 190,00 €").Format.Alignment = ParagraphAlignment.Right;
    var total = section.AddParagraph("Rechnungsbetrag 1.190,00 €");
    total.Format.Alignment = ParagraphAlignment.Right;
    total.Format.Font.Bold = true;
    section.AddParagraph("Zahlbar per Überweisung auf IBAN DE02 1203 0000 0000 2020 51. Testdokument mit erfundenen Angaben.").Format.Font.Size = 8;

    var renderer = new PdfDocumentRenderer { Document = document };
    renderer.RenderDocument();
    renderer.PdfDocument.Save(output);
}

/// <summary>PDFsharp has no access to system fonts outside Windows; this hands it Arial from the macOS font folder.</summary>
internal sealed class FileFontResolver : IFontResolver
{
    private const string FontFolder = "/System/Library/Fonts/Supplemental";

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        => new(bold ? "Arial#Bold" : "Arial#Regular");

    public byte[]? GetFont(string faceName)
        => File.ReadAllBytes(Path.Combine(FontFolder, faceName == "Arial#Bold" ? "Arial Bold.ttf" : "Arial.ttf"));
}
