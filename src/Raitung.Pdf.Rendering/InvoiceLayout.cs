using Blattkern;

namespace Raitung.Pdf.Rendering;

/// <summary>The A4 template consumes the same display projection for both languages and both document types.</summary>
internal sealed partial class InvoiceLayout
{
    // ISO A4 in PDF points. Positions below are measured from the left and bottom of the sheet.
    private const double Width = 210 * 72 / 25.4;
    private const double Height = 297 * 72 / 25.4;
    private const double Millimetre = 72 / 25.4;
    private const double Left = 20 * Millimetre;
    private const double Right = Width - 42;
    private const double Bottom = 51;
    private const double Body = 9;
    private const double Subheading = 11;
    private const double Title = 20;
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
                or "Totals" or "Payee" or "PaymentInstructions") && !IsDeliveryDateOnly(group))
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
        WriteTotals(root);
        WritePayment(root);
    }

    private void WriteTotals(DisplayRow root)
    {
        var totals = root.Children.Single(row => row.Property == "Totals");
        _source = totals.Source;
        var lineNet = Field(totals, "LineNetTotal");
        var net = Field(totals, "TaxExclusiveTotal");
        var sameNet = lineNet.Value == net.Value && root.Children.All(row => row.Property is not ("Allowances" or "Charges"));
        const double totalLeft = 252;
        const double valueX = 428;
        var lines = new List<LayoutLine>();
        foreach (var field in totals.Fields)
        {
            if (field.Property == "LineNetTotal" && sameNet)
            {
                continue;
            }

            var isBalance = field.Property == "AmountDue";
            var size = isBalance ? Subheading : Body;
            var wide = Wrap(field.Value, size, Right - valueX).Skip(1).Any();
            var x = wide ? Left : totalLeft;
            var valueLeft = wide ? totalLeft : valueX;
            var row = Columns(size, new(x, valueLeft - x - Gutter, field.Label),
                new(valueLeft, Right - valueLeft, field.Value, true, field.Source));
            if (isBalance)
            {
                row[0] = row[0] with { RuleFrom = x };
            }
            lines.AddRange(row);
        }
        WriteSection(totals.Label, lines, totalLeft);
    }

    private void WriteDocumentHeader(DisplayRow root)
    {
        var buyer = root.Children.Single(row => row.Property == "Buyer");
        var seller = root.Children.Single(row => row.Property == "Seller");
        var buyerAddress = buyer.Children.Single(row => row.Property == "Address");
        var sellerAddress = seller.Children.Single(row => row.Property == "Address");
        WriteLetterhead(seller, sellerAddress, buyer, buyerAddress);
        WriteSubject(root);

        var references = root.Fields.Where(field => field.Property is not ("Number" or "IssueDate" or "CurrencyCode"
            or "PaymentTerms" or "PaymentDueDate")).SelectMany(field => FieldLines(field)).ToList();
        if (references.Count > 0)
        {
            WriteSection(Label("Belegangaben", "Document details"), references);
        }

        // Tax and contact details belong to the buyer, but are outside the postal address.
        var buyerDetails = buyer.Fields.Where(field => field.Property != "Name").SelectMany(field => FieldLines(field)).ToList();
        foreach (var child in buyer.Children.Where(row => row.Property != "Address"))
        {
            buyerDetails.AddRange(Columns(Body, new Cell(Left, Right - Left, child.Label)));
            AddGroupFields(buyerDetails, child, Left + Gutter);
        }
        if (buyerDetails.Count > 0)
        {
            WriteSection(Label("Kundendaten", "Customer details"), buyerDetails);
        }
    }

    private void WriteLetterhead(DisplayRow seller, DisplayRow sellerAddress, DisplayRow buyer, DisplayRow buyerAddress)
    {
        // Form-B-style window at (20, 45) mm from the top left. The text is inset 5 mm. Only the return
        // address and postal destination occupy the window. Company details use the separate right column.
        const double postalX = 25 * Millimetre;
        const double postalWidth = 77 * Millimetre;
        const double senderX = 340;
        const double senderWidth = Right - senderX;
        const double returnSize = 7;
        const double windowTop = Height - 46 * Millimetre;
        const double windowBottom = Height - 89 * Millimetre;

        var senderName = Field(seller, "Name");
        var recipient = Field(buyer, "Name");
        var sender = Columns(18, new Cell(senderX, senderWidth, senderName.Value, Source: senderName.Source));
        sender[^1] = sender[^1] with { SpaceAfter = 4 };
        foreach (var (value, source) in PostalLines(sellerAddress, omitDomesticGermany: false, uppercaseCountry: false))
        {
            sender.AddRange(Columns(Body, new Cell(senderX, senderWidth, value, Source: source)));
        }
        sender[^1] = sender[^1] with { SpaceAfter = 4 };
        foreach (var field in seller.Fields.Where(field => field.Property != "Name"))
        {
            sender.AddRange(Columns(Body, new Cell(senderX, senderWidth, field.Label + "  " + field.Value, Source: field.Source)));
        }
        foreach (var child in seller.Children.Where(row => row.Property != "Address"))
        {
            sender.AddRange(Columns(Body, new Cell(senderX, senderWidth, child.Label)));
            foreach (var field in child.Fields)
            {
                sender.AddRange(Columns(Body, new Cell(senderX, senderWidth, field.Label + "  " + field.Value, Source: field.Source)));
            }
        }

        var domesticGermany = Field(sellerAddress, "CountryCode").Value == "DE";
        var destination = PostalLines(buyerAddress, domesticGermany, uppercaseCountry: true)
            .Prepend((Value: recipient.Value, Source: recipient.Source)).ToArray();
        var normalLineLimit = (int)((windowTop - windowBottom) / LineHeight(Subheading));
        var needsSmallerType = destination.SelectMany(part => Wrap(part.Value, Subheading, postalWidth)).Skip(normalLineLimit).Any();
        var addressSize = needsSmallerType ? Body : Subheading;
        var postal = new List<LayoutLine>();
        foreach (var (value, source) in destination)
        {
            postal.AddRange(Columns(addressSize, new Cell(postalX, postalWidth, value, Source: source)));
        }

        // Keep short addresses on their usual baseline. Lift taller blocks until the last line clears
        // the lower edge. An address taller than the whole window continues from the top at body size.
        var normalTop = Height - 61 * Millimetre + Metrics(addressSize).Ascent;
        var recipientTop = Math.Min(windowTop, Math.Max(normalTop, windowBottom + BlockHeight(postal)));
        var postalTop = recipientTop;
        if (recipientTop <= windowTop - LineHeight(returnSize)
            && ReturnAddress(senderName.Value, sellerAddress, returnSize, postalWidth) is { } returnAddress)
        {
            postalTop = windowTop;
            var line = Columns(returnSize, new Cell(postalX, postalWidth, returnAddress, Source: senderName.Source))[0];
            postal.Insert(0, line with { SpaceAfter = postalTop - LineHeight(returnSize) - recipientTop });
        }
        DrawLetterColumns(postal, postalTop, sender, _top);
        _top = Math.Min(_top - 14, Height - 94 * Millimetre);
    }

    // This optional duplicate has exactly one postal line. The letterhead keeps the full seller details.
    private string? ReturnAddress(string name, DisplayRow address, double size, double width)
    {
        if (Wrap(name, size, width).Skip(1).Any())
        {
            return null;
        }
        var result = name;
        var street = address.Fields.FirstOrDefault(field => field.Property == "Line1")?.Value;
        foreach (var part in new[] { street, PostalLocality(address) })
        {
            if (!string.IsNullOrEmpty(part))
            {
                var candidate = result + " · " + part;
                if (!Wrap(candidate, size, width).Skip(1).Any())
                {
                    result = candidate;
                }
            }
        }
        return result;
    }

    private IEnumerable<(string Value, string Source)> PostalLines(DisplayRow address, bool omitDomesticGermany, bool uppercaseCountry)
    {
        for (var index = 0; index < address.Fields.Count; index++)
        {
            var field = address.Fields[index];
            if (field.Property == "CountryCode")
            {
                if (field.Value == "DE" && omitDomesticGermany)
                {
                    continue;
                }
                var country = field.Value switch
                {
                    "DE" => Label("Deutschland", "Germany"),
                    "AT" => Label("Österreich", "Austria"),
                    "CH" => Label("Schweiz", "Switzerland"),
                    _ => field.Value,
                };
                yield return (uppercaseCountry ? country.ToUpperInvariant() : country, field.Source);
            }
            else if (field.Property == "PostCode")
            {
                yield return (PostalLocality(address), field.Source);
            }
            else if (field.Property != "City" || address.Fields.All(item => item.Property != "PostCode"))
            {
                yield return (field.Value, field.Source);
            }
        }
    }

    private static string PostalLocality(DisplayRow address) =>
        string.Join(" ", address.Fields.Where(field => field.Property is "PostCode" or "City").Select(field => field.Value));

    private void WriteSubject(DisplayRow root)
    {
        var number = Field(root, "Number");
        var date = Field(root, "IssueDate");
        var titleWidth = _document.MeasureText(_font, Title, _title).Advance + 2;
        var numberX = Left + titleWidth + Gutter;
        // An ordinary number shares the subject line with the document type. Give a long BT-1 its own
        // full-width line at a legible size and preserve it across line breaks when necessary.
        if (Wrap(number.Value, Title, Right - numberX).Skip(1).Any())
        {
            var title = Columns(Title, new Cell(Left, Right - Left, _title));
            var size = Wrap(number.Value, Subheading, Right - Left).Skip(1).Any() ? Body : Subheading;
            var numberLines = Columns(size, new Cell(Left, Right - Left, number.Value, Source: number.Source));
            var numberHeight = BlockHeight(numberLines);
            KeepTogether(BlockHeight(title) + numberHeight);
            DrawBlock(title);
            // Even if the title and number together exceed a page, the number alone may fit.
            KeepTogether(numberHeight);
            DrawBlock(numberLines);
        }
        else
        {
            DrawBlock(Columns(Title, new(Left, titleWidth, _title), new(numberX, Right - numberX, number.Value, Source: number.Source)));
        }
        _top -= 4;
        var metadata = new List<Cell>
        {
            new(Left, 79, date.Label), new(141, 96, date.Value, Source: date.Source),
        };
        if (root.Children.FirstOrDefault(IsDeliveryDateOnly) is { } delivery)
        {
            var field = delivery.Fields[0];
            metadata.Add(new(287, 72, field.Label));
            metadata.Add(new(363, Right - 363, field.Value, Source: field.Source));
        }
        DrawBlock(Columns(Body, [.. metadata]));
        _top -= 8;

        void KeepTogether(double height)
        {
            if (height > _top - Bottom && height <= ContinuationCapacity)
            {
                NewPage();
            }
        }
    }

    private static bool IsDeliveryDateOnly(DisplayRow row) => row.Property == "Delivery" && row.Children.Count == 0
        && row.Fields.Count == 1 && row.Fields[0].Property == "ActualDeliveryDate";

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
