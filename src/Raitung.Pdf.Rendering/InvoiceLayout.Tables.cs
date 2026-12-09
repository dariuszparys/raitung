using System.Globalization;

namespace Raitung.Pdf.Rendering;

internal sealed partial class InvoiceLayout
{
    private void WriteItems(DisplayRow root)
    {
        var header = Columns(Body,
            new(Left, 39, Label("Pos.", "Line")), new(101, 153, Label("Artikel", "Item")),
            new(261, 62, Label("Menge", "Quantity"), true), new(329, 77, Label("Einzelpreis", "Unit price"), true),
            new(412, 51, Label("USt.", "VAT"), true), new(469, Right - 469, Label("Netto", "Net"), true));
        var heading = Label("Rechnungspositionen", "Line items");
        var first = true;
        var index = 0;
        foreach (var item in root.Children.Where(row => row.Property == "Lines"))
        {
            _source = item.Source;
            var id = Field(item, "Id").Value;
            var lines = ItemLines(item, id);
            var ordinal = (++index).ToString(CultureInfo.InvariantCulture);
            var continuation = Label($"Position {ordinal} (Fortsetzung)", $"Line {ordinal} (continued)");
            // A very long identifier can itself fill pages. Its full text is in the first column and its ordinal
            // identifies every fragment, including the ones before the identifier finishes.
            var identifierFits = id.Length < 150 && !id.Contains('\r') && !id.Contains('\n')
                && _document.MeasureText(_font, Body, continuation + "   " + id).Advance < Right - Left - 0.01;
            if (identifierFits)
            {
                continuation += "   " + id;
            }
            else
            {
                var identity = Label($"Position {ordinal}", $"Line {ordinal}");
                lines.InsertRange(0, Columns(Body, new Cell(Left, Right - Left, identity)));
            }
            TableRow(heading, header, lines, continuation, first);
            first = false;
        }
    }

    private List<LayoutLine> ItemLines(DisplayRow item, string id)
    {
        var fields = item.Fields;
        var cells = new List<Cell>
        {
            new(Left, 39, id, Source: Field(item, "Id").Source),
            new(101, 153, Field(item, "Item.Name").Value, Source: Field(item, "Item.Name").Source),
        };
        var overflow = new List<DisplayField>();
        AddNumberCell(261, 62, "Quantity", "UnitCode");
        AddNumberCell(329, 77, "Price.NetPrice");
        AddNumberCell(412, 51, "VatCategoryCode", "VatRate");
        AddNumberCell(469, Right - 469, "NetAmount");
        var lines = Columns(Body, [.. cells]);
        if (fields.FirstOrDefault(field => field.Property == "Item.Description") is { } description)
        {
            lines.AddRange(Columns(Body, new Cell(101, Right - 101, description.Value, Source: description.Source)));
        }

        foreach (var field in overflow)
        {
            lines.AddRange(FieldLines(field, 101));
        }
        foreach (var field in fields)
        {
            if (field.Property is not ("Id" or "Item.Name" or "Item.Description" or "Quantity" or "UnitCode"
                or "Price.NetPrice" or "VatCategoryCode" or "VatRate" or "NetAmount"))
            {
                lines.AddRange(FieldLines(field, 101));
            }
        }
        foreach (var child in item.Children)
        {
            lines.AddRange(Columns(Body, new Cell(101, Right - 101, child.Label)));
            AddGroupFields(lines, child, 101 + Gutter);
        }
        return lines;

        void AddNumberCell(double x, double width, string property, string? suffixProperty = null)
        {
            var value = Field(item, property);
            var suffix = suffixProperty is null ? null : fields.FirstOrDefault(field => field.Property == suffixProperty);
            var text = suffix is null ? value.Value : value.Value + " " + suffix.Value;
            // Keep a number with all its digits and currency. An unusually wide value gets a labeled full-width
            // detail on this item instead of spilling into a neighbouring column or splitting a monetary amount.
            if (text.Length < 150 && !text.Contains('\r') && !text.Contains('\n')
                && _document.MeasureText(_font, Body, text).Advance <= width)
            {
                cells.Add(new(x, width, text, true));
                return;
            }
            overflow.Add(value);
            if (suffix is not null)
            {
                overflow.Add(suffix);
            }
        }
    }

    private void WriteVat(DisplayRow root)
    {
        var header = Columns(Body, new(Left, 100, Label("Kategorie", "Category")), new(166, 68, Label("Satz", "Rate"), true),
            new(245, 160, Label("Bemessungsgrundlage", "Taxable amount"), true), new(416, Right - 416, Label("Steuerbetrag", "Tax amount"), true));
        var first = true;
        foreach (var vat in root.Children.Where(row => row.Property == "VatBreakdown"))
        {
            _source = vat.Source;
            var rate = vat.Fields.FirstOrDefault(field => field.Property == "Rate")?.Value ?? "";
            var amount = Field(vat, "TaxableAmount").Value;
            var tax = Field(vat, "TaxAmount").Value;
            var lines = Columns(Body, new(Left, 100, Field(vat, "CategoryCode").Value), new(166, 68, rate, true),
                new(245, 160, amount, true), new(416, Right - 416, tax, true));
            foreach (var field in vat.Fields.Where(field => field.Property is "ExemptionReason" or "ExemptionReasonCode"))
            {
                lines.AddRange(FieldLines(field));
            }
            var continuation = Label("Steuerposition (Fortsetzung)", "VAT row (continued)");
            TableRow(vat.Label, header, lines, continuation, first);
            first = false;
        }
    }

    private void TableRow(string heading, List<LayoutLine> header, List<LayoutLine> lines, string continuation, bool first)
    {
        // Keep ordinary rows together. Rows taller than a fresh page begin wherever there is space and consume
        // at least one physical line per fragment. A fresh header and the item identity precede the next fragment.
        var headerHeight = LineHeight(Subheading) + BlockHeight(header) + 10;
        var required = BlockHeight(lines);
        var available = _top - Bottom - (first ? headerHeight : 0);
        if (available < LineHeight(lines[0].Size) || (required > available && required <= ContinuationCapacity - headerHeight))
        {
            NewPage();
            first = true;
        }
        if (first)
        {
            DrawTableHeader();
        }
        DrawBlock(lines, () =>
        {
            DrawTableHeader();
            foreach (var marker in Columns(Body, new Cell(Left, Right - Left, continuation)))
            {
                Draw(marker);
            }
        });
        _top -= 4;

        void DrawTableHeader()
        {
            DrawHeading(heading);
            foreach (var line in header)
            {
                Draw(line);
            }
            Rule();
        }
    }
}
