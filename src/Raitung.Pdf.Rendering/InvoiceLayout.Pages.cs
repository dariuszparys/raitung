using System.Globalization;
using System.Text;
using Blattkern;

namespace Raitung.Pdf.Rendering;

internal sealed partial class InvoiceLayout
{
    private sealed record Cell(double X, double Width, string Text, bool AlignRight = false, string? Source = null);
    private sealed record Run(double X, string Text, string Source);
    private sealed record LayoutLine(double Size, List<Run> Runs, double SpaceAfter = 0, double? RuleFrom = null);

    private const double TopMargin = 37;
    private int _preparedLines;
    private int _requiredScalars;
    private double ContinuationCapacity => Height - TopMargin - LineHeight(Subheading) - 7 - Bottom;

    private void NewPage()
    {
        _page = _document.AddPage(Width, Height);
        _pageNumber++;
        _top = Height - TopMargin;
        if (_pageNumber > 1)
        {
            Draw(Columns(Subheading, new Cell(Left, Right - Left, _title))[0]);
            _top -= 7;
        }
        var pageNumber = Label("Seite ", "Page ") + _pageNumber.ToString(CultureInfo.InvariantCulture);
        var pageNumberWidth = _document.MeasureText(_font, Body, pageNumber).Advance;
        _page.DrawLine(Left, Bottom - 10, Right, Bottom - 10, 0.45);
        _page.DrawText(_font, Body, pageNumber, Right - pageNumberWidth, Bottom - 24);
    }

    private void WriteSection(string heading, List<LayoutLine> lines, double headingX = Left)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var headingHeight = LineHeight(Subheading) + 6;
        var required = headingHeight + BlockHeight(lines);
        var available = _top - Bottom;
        if (available < headingHeight + RowHeight(lines[0]) || (required > available && required <= ContinuationCapacity))
        {
            NewPage();
        }
        DrawHeading(heading, headingX);
        DrawBlock(lines, () => DrawHeading(heading + Label(" (Fortsetzung)", " (continued)"), headingX));
        _top -= 4;
    }

    private void DrawHeading(string heading, double x = Left)
    {
        _top -= 4;
        Draw(Columns(Subheading, new Cell(x, Right - x, heading))[0]);
        _top -= 2;
    }

    private void Rule()
    {
        _page.DrawLine(Left, _top, Right, _top, 0.6);
        _top -= 4;
    }

    private void DrawBlock(List<LayoutLine> lines, Action? onContinuation = null)
    {
        foreach (var line in lines)
        {
            if (_top - RowHeight(line) < Bottom)
            {
                NewPage();
                onContinuation?.Invoke();
                if (_top - RowHeight(line) < Bottom)
                {
                    throw new InvoicePdfRenderException($"A line at {_source} cannot fit below its continuation header on a fresh page.");
                }
            }
            Draw(line);
        }
    }

    // Both columns have their own vertical origin. A long address or company history can continue without
    // moving the recipient out of the first page's window or drawing on the other column.
    private void DrawLetterColumns(List<LayoutLine> postal, double postalTop, List<LayoutLine> sender, double senderTop)
    {
        var recipientIndex = 0;
        var senderIndex = 0;
        while (true)
        {
            postalTop = DrawColumn(postal, ref recipientIndex, postalTop);
            senderTop = DrawColumn(sender, ref senderIndex, senderTop);
            if (recipientIndex == postal.Count && senderIndex == sender.Count)
            {
                _top = Math.Min(postalTop, senderTop);
                return;
            }
            NewPage();
            postalTop = senderTop = _top;
        }

        double DrawColumn(List<LayoutLine> lines, ref int index, double top)
        {
            _top = top;
            while (index < lines.Count && _top - RowHeight(lines[index]) >= Bottom)
            {
                Draw(lines[index++]);
            }
            return _top;
        }
    }

    private void Draw(LayoutLine line)
    {
        if (line.RuleFrom is { } x)
        {
            _top -= 2;
            _page.DrawLine(x, _top, Right, _top, 0.6);
            _top -= 5;
        }
        var metrics = Metrics(line.Size);
        var baseline = _top - metrics.Ascent;
        foreach (var run in line.Runs)
        {
            _source = run.Source;
            _page.DrawText(_font, line.Size, run.Text, run.X, baseline);
        }
        _top -= LineHeight(line.Size) + line.SpaceAfter;
    }

    private double BlockHeight(List<LayoutLine> lines) => lines.Sum(RowHeight);
    private double RowHeight(LayoutLine line) => LineHeight(line.Size) + line.SpaceAfter + (line.RuleFrom.HasValue ? 7 : 0);
    private double LineHeight(double size)
    {
        var metrics = Metrics(size);
        return metrics.Ascent - metrics.Descent + 2;
    }

    private PdfTextMetrics Metrics(double size)
    {
        if (!_metrics.TryGetValue(size, out var metrics))
        {
            _metrics[size] = metrics = _document.MeasureText(_font, size, "");
        }
        return metrics;
    }

    // One grid row may consume several physical lines. Each column wraps independently, and monetary columns
    // use the actual measured advance to share a right edge.
    private List<LayoutLine> Columns(double size, params Cell[] cells)
    {
        var lines = new List<LayoutLine>();
        foreach (var cell in cells)
        {
            _source = cell.Source ?? _source;
            var index = 0;
            foreach (var text in Wrap(cell.Text, size, cell.Width))
            {
                if (index == lines.Count)
                {
                    // The two party columns prepare their lines separately and then share baselines. All other
                    // prepared lines occupy their own baseline. This cap also bounds lists built from many fields.
                    if (index >= _maximumDocumentLines || ++_preparedLines > _maximumDocumentLines * 2)
                    {
                        throw new InvoicePdfRenderException($"The page writer cannot fit the prepared lines at {_source} into 256 A4 pages.");
                    }
                    lines.Add(new(size, []));
                }
                if (text.Length != 0)
                {
                    var x = cell.AlignRight ? cell.X + cell.Width - _document.MeasureText(_font, size, text).Advance : cell.X;
                    lines[index].Runs.Add(new(x, text, _source));
                }
                index++;
            }
        }
        return lines;
    }

    private IEnumerable<string> Wrap(string text, double size, double width)
    {
        // Keep explicit paragraph breaks, including empty lines. Break at an ordinary space when possible;
        // inside long identifiers fall back to a glyph boundary and preserve every character.
        var start = 0;
        while (true)
        {
            var end = start;
            var breakAt = -1;
            var advance = 0d;
            while (end < text.Length && text[end] is not ('\r' or '\n'))
            {
                var glyphWidth = Advance(text, end, size, out var length);
                if (advance + glyphWidth > width)
                {
                    break;
                }
                advance += glyphWidth;
                if (text[end] == ' ')
                {
                    breakAt = end;
                }
                end += length;
            }
            if (end == text.Length)
            {
                yield return text[start..];
                yield break;
            }
            if (text[end] is '\r' or '\n')
            {
                yield return text[start..end];
                start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
            }
            else if (text[end] == ' ')
            {
                yield return text[start..end];
                start = end + 1;
            }
            else if (breakAt > start)
            {
                yield return text[start..breakAt];
                start = breakAt + 1;
            }
            else if (end > start)
            {
                yield return text[start..end];
                start = end;
            }
            else
            {
                throw new InvoicePdfRenderException($"A character at {_source} cannot fit within its {width.ToString(CultureInfo.InvariantCulture)} pt column.");
            }
        }
    }

    private void ValidateFields(DisplayRow group)
    {
        foreach (var field in group.Fields)
        {
            _source = field.Source;
            // Every supported glyph has one UTF-16 code unit. Each physical line can additionally consume up to
            // two source code units (CRLF). Avoid allocating a wrapped copy of an impossibly large input.
            if (field.Value.Length > 250_000 + 2 * _maximumDocumentLines)
            {
                throw new InvoicePdfRenderException($"The field at {field.Source} exceeds the text and page capacity of the PDF writer.");
            }
            for (var index = 0; index < field.Value.Length;)
            {
                if (field.Value[index] is '\r' or '\n')
                {
                    index++;
                    continue;
                }
                Advance(field.Value, index, Body, out var length);
                // Only count scalars that must actually be drawn. A space can serve as a wrap point.
                if (field.Value[index] != ' ' && ++_requiredScalars > 250_000)
                {
                    throw new InvoicePdfRenderException($"The invoice exceeds the PDF writer's 250,000 drawn Unicode scalars at {field.Source}.");
                }
                index += length;
            }
        }
        foreach (var child in group.Children)
        {
            ValidateFields(child);
        }
    }

    private double Advance(string text, int index, double size, out int length)
    {
        if (!Rune.TryGetRuneAt(text, index, out var rune))
        {
            throw new InvoicePdfRenderException($"Malformed UTF-16 code unit U+{(int)text[index]:X4} at {_source}.");
        }
        length = rune.Utf16SequenceLength;
        var key = (rune.Value, size);
        if (!_advances.TryGetValue(key, out var advance))
        {
            try
            {
                _advances[key] = advance = _document.MeasureText(_font, size, rune.ToString()).Advance;
            }
            catch (PdfTextException exception)
            {
                throw new InvoicePdfRenderException($"Cannot render U+{exception.Value:X4} at {_source}. {exception.Reason}.", exception);
            }
        }
        return advance;
    }
}
