using Blattkern;

namespace Raitung.Pdf.Rendering;

/// <summary>The A4 template consumes the same display projection for both languages and both document types.</summary>
internal sealed partial class InvoiceLayout
{
    // ISO A4 in PDF points. Positions below are measured from the left and bottom of the sheet.
    private const double Width = 210 * 72 / 25.4;
    private const double Height = 297 * 72 / 25.4;
    private const double Left = 54;
    private const double Right = Width - 42;
    private const double Bottom = 51;
    private const double Body = 9;
    private const double Subheading = 11;
    private const double Title = 24;
    private const double Gutter = 10;
    private readonly PdfDocumentBuilder _document = new();
    private readonly PdfFontHandle _font;
    private readonly InvoicePdfLanguage _language;
    private readonly Dictionary<(int Scalar, double Size), double> _advances = [];
    private readonly Dictionary<double, PdfTextMetrics> _metrics = [];
    private readonly string _title;
    private readonly int _maximumDocumentLines;
    private PdfPageBuilder _page = null!;
    private double _top;
    private int _pageNumber;
    private string _source = nameof(Invoice);

    private InvoiceLayout(DisplayRow root, InvoicePdfLanguage language, byte[] fontBytes)
    {
        _title = root.Label;
        _language = language;
        _font = _document.RegisterFont(fontBytes);
        // Even a page containing only body lines cannot use more than the full height of the A4 sheet.
        // Blattkern accepts at most 256 pages. This generous bound also covers blank lines, which draw no glyphs.
        _maximumDocumentLines = 256 * (int)Math.Ceiling(Height / LineHeight(Body));
    }

    internal static byte[] Render(DisplayRow root, InvoicePdfLanguage language, byte[] fontBytes)
    {
        var layout = new InvoiceLayout(root, language, fontBytes);
        try
        {
            layout.Write(root);
            return layout._document.Finish();
        }
        catch (PdfException exception)
        {
            throw new InvoicePdfRenderException($"Cannot render {layout._source}. {exception.Message}", exception);
        }
    }

    private void Write(DisplayRow root)
    {
        // Check the original fields before composing cells (for example quantity with unit). A failure must identify
        // the contributing invoice property, including the index of the line or payment account.
        ValidateFields(root);
        NewPage();
        WriteDocumentHeader(root);
        foreach (var group in root.Children)
        {
            if (group.Property is not ("Buyer" or "Seller" or "Lines" or "Allowances" or "Charges" or "VatBreakdown"
                or "Totals" or "Payee" or "PaymentInstructions"))
            {
                WriteGroup(group);
            }
        }

        WriteItems(root);
        foreach (var adjustment in root.Children.Where(row => row.Property is "Allowances" or "Charges"))
        {
            WriteGroup(adjustment);
        }

        WriteVat(root);
        var paymentFields = root.Fields.Where(field => field.Property is "PaymentTerms" or "PaymentDueDate").ToList();
        if (paymentFields.Count > 0)
        {
            WriteSection(Label("Zahlung", "Payment"), paymentFields.SelectMany(field => FieldLines(field)).ToList());
        }

        foreach (var payment in root.Children.Where(row => row.Property is "Payee" or "PaymentInstructions"))
        {
            WriteGroup(payment);
        }

        var totals = root.Children.Single(row => row.Property == "Totals");
        _source = totals.Source;
        var totalLines = new List<LayoutLine>();
        foreach (var field in totals.Fields)
        {
            _source = field.Source;
            var size = field.Property == "AmountDue" ? Subheading : Body;
            totalLines.AddRange(Columns(size, new(Left, 270, field.Label), new(Left + 280, Right - Left - 280, field.Value, true)));
        }
        WriteSection(totals.Label, totalLines);
    }

    private void WriteDocumentHeader(DisplayRow root)
    {
        // The left column starts in the recipient address window. Identity and address precede the other party data.
        var number = Field(root, "Number");
        var date = Field(root, "IssueDate");
        var currency = Field(root, "CurrencyCode");
        const double numberWidth = 205;
        if (Wrap(number.Value, Subheading, numberWidth).Skip(1).Any())
        {
            // BT-1 is compared on one visible line. Use the full printable width before wrapping it. At body
            // size even longer numbers remain readable; a number wider than that must continue on another line.
            var size = Wrap(number.Value, Subheading, Right - Left).Skip(1).Any() ? Body : Subheading;
            DrawBlock(Columns(Body, new Cell(Left, Right - Left, number.Label)));
            DrawBlock(Columns(size, new Cell(Left, Right - Left, number.Value, Source: number.Source)));
            DrawBlock(Columns(Body, new(Left, numberWidth, date.Label), new(275, Right - 275, currency.Label)));
            DrawBlock(Columns(Subheading, new(Left, numberWidth, date.Value, Source: date.Source),
                new(275, Right - 275, currency.Value, Source: currency.Source)));
        }
        else
        {
            DrawBlock(Columns(Body, new(Left, numberWidth, number.Label), new(275, 130, date.Label), new(425, Right - 425, currency.Label)));
            DrawBlock(Columns(Subheading, new(Left, numberWidth, number.Value, Source: number.Source),
                new(275, 130, date.Value, Source: date.Source), new(425, Right - 425, currency.Value, Source: currency.Source)));
        }
        _top = Math.Min(_top - 8, Height - 126);

        var buyer = root.Children.Single(row => row.Property == "Buyer");
        var seller = root.Children.Single(row => row.Property == "Seller");
        const double sellerX = 315;
        const double buyerWidth = sellerX - Left - 22;
        const double sellerWidth = Right - sellerX;
        DrawBlock(Columns(Subheading, new(Left, buyerWidth, buyer.Label), new(sellerX, sellerWidth, seller.Label)));
        var buyerLines = PartyLines(buyer, Left, buyerWidth);
        var sellerLines = PartyLines(seller, sellerX, sellerWidth);
        var partyLines = new List<LayoutLine>();
        for (var i = 0; i < Math.Max(buyerLines.Count, sellerLines.Count); i++)
        {
            var runs = new List<Run>();
            if (i < buyerLines.Count)
            {
                runs.AddRange(buyerLines[i].Runs);
            }
            if (i < sellerLines.Count)
            {
                runs.AddRange(sellerLines[i].Runs);
            }
            partyLines.Add(new(Body, runs));
        }
        DrawBlock(partyLines);
        _top -= 6;

        var references = root.Fields.Where(field => field.Property is not ("Number" or "IssueDate" or "CurrencyCode"
            or "PaymentTerms" or "PaymentDueDate")).SelectMany(field => FieldLines(field)).ToList();
        if (references.Count > 0)
        {
            WriteSection(Label("Belegangaben", "Document details"), references);
        }
    }

    private List<LayoutLine> PartyLines(DisplayRow party, double x, double width)
    {
        var lines = new List<LayoutLine>();
        void Add(string text, string source) => lines.AddRange(Columns(Body, new Cell(x, width, text, Source: source)));
        var name = Field(party, "Name");
        Add(name.Value, name.Source);
        var address = party.Children.Single(row => row.Property == "Address");
        foreach (var field in address.Fields)
        {
            // The common postal form joins the postcode and city, keeping an absent postcode or city valid.
            if (field.Property == "PostCode" && address.Fields.FirstOrDefault(item => item.Property == "City") is { } city)
            {
                Add(field.Value + " " + city.Value, field.Source);
            }
            else if (field.Property != "City" || address.Fields.All(item => item.Property != "PostCode"))
            {
                Add(field.Value, field.Source);
            }
        }
        foreach (var field in party.Fields.Where(field => field.Property != "Name"))
        {
            Add(field.Label + "  " + field.Value, field.Source);
        }
        foreach (var child in party.Children.Where(child => child.Property != "Address"))
        {
            Add(child.Label, child.Source);
            foreach (var field in child.Fields)
            {
                Add(field.Label + "  " + field.Value, field.Source);
            }
        }
        return lines;
    }

    private void WriteGroup(DisplayRow group)
    {
        _source = group.Source;
        var lines = new List<LayoutLine>();
        AddGroupFields(lines, group, Left);
        WriteSection(group.Label, lines);
    }

    private void AddGroupFields(List<LayoutLine> lines, DisplayRow group, double x)
    {
        foreach (var field in group.Fields)
        {
            lines.AddRange(FieldLines(field, x));
        }
        foreach (var child in group.Children)
        {
            lines.AddRange(Columns(Body, new Cell(x, Right - x, child.Label)));
            AddGroupFields(lines, child, x + Gutter);
        }
    }

    private List<LayoutLine> FieldLines(DisplayField field, double x = Left)
    {
        const double valueX = 254;
        return Columns(Body, new(x, valueX - x - Gutter, field.Label), new(valueX, Right - valueX, field.Value, Source: field.Source));
    }

    private static DisplayField Field(DisplayRow row, string property) => row.Fields.First(field => field.Property == property);
    private string Label(string german, string english) => _language == InvoicePdfLanguage.German ? german : english;
}
