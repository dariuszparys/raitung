using System.Text;
using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>
/// Reads the visible text of a PDF as lines per page and judges whether it can be trusted. A person sees letters, not
/// the order in which the content stream draws them, so the lines are built from the letters' positions.
/// </summary>
/// <remarks>
/// A letter is visible when it is drawn (its rendering mode is neither <see cref="PdfTextRenderingMode.Neither"/> nor
/// <see cref="PdfTextRenderingMode.NeitherClip"/>, as in the text layer of a scan), its text is not white space, it runs
/// horizontally, and its baseline starts inside the page's crop box. Text that is present but not readable by a
/// person, such as white text on white, is still read.
/// </remarks>
internal static class PageTextReader
{
    // Not a legal XML character, so an unmapped glyph can never equal part of an invoice field.
    internal const char UnmappedGlyph = '\uFFFF';

    /// <summary>Below this number of visible letters in the document, the result is <see cref="TextReadability.NoText"/>.</summary>
    public const int MinimumVisibleLetters = 20;

    /// <summary>
    /// When more than this percentage of the visible letters is unreliable, the result is
    /// <see cref="TextReadability.UnreliableText"/>.
    /// </summary>
    public const int UnreliableLetterPercent = 10;

    /// <summary>
    /// Letters whose baselines differ by at most this fraction of the font size are on one line. Lines are at least
    /// a font size apart, so they do not merge; small offsets between fonts on one line stay together.
    /// </summary>
    public const double BaselineTolerance = 0.2;

    /// <summary>
    /// A gap between two letters of a line wider than this fraction of the font size is a word gap and becomes one
    /// space. It lies below the width of a space (0.243 of the font size in Lato Bold) and above kerning, which
    /// moves letters closer together.
    /// </summary>
    public const double WordGap = 0.15;

    /// <summary>Reads every page of an opened PDF.</summary>
    public static DocumentText Read(PdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Keep the positions of glyphs with invalid ToUnicode text. ReadPage still rejects page errors
        // and checks each glyph's visibility before treating it as a gap in the comparison.
        IReadOnlyList<PdfPageEvidence> evidence;
        try
        {
            evidence = document.ReadPageEvidence(allowInvalidToUnicodeText: true);
        }
        catch (PdfException exception) when (exception.ProtectionReason == PdfProtectionReason.ExtractionNotPermitted)
        {
            return new DocumentText([], TextReadability.NotPermitted);
        }

        return Read(evidence.Count, number => evidence[number - 1]);
    }

    /// <summary>
    /// Reads pages 1 to <paramref name="pageCount"/>. A page whose content cannot be read is recorded as such, and the
    /// next page is read.
    /// </summary>
    internal static DocumentText Read(int pageCount, Func<int, PdfPageEvidence> getPage)
    {
        ArgumentNullException.ThrowIfNull(getPage);
        var pages = new PageText[pageCount];
        for (var number = 1; number <= pageCount; number++)
        {
            pages[number - 1] = ReadPage(number, getPage);
        }

        var readability = Classify(
            pages.Sum(x => x.VisibleLetters),
            pages.Sum(x => x.UnreliableLetters),
            pages.Any(x => !x.IsReadable));
        return new DocumentText([.. pages], readability);
    }

    /// <summary>
    /// Judges the text of a document. The order of the checks decides when several apply: a page that was not read
    /// at all comes first, and with too few letters a share of unreliable ones says little.
    /// </summary>
    internal static TextReadability Classify(int visibleLetters, int unreliableLetters, bool anyPageUnreadable)
    {
        if (anyPageUnreadable)
        {
            return TextReadability.PageNotReadable;
        }

        if (visibleLetters < MinimumVisibleLetters)
        {
            return TextReadability.NoText;
        }

        // In integers, so that exactly the threshold is not above it.
        return (long)unreliableLetters * 100 > (long)visibleLetters * UnreliableLetterPercent
            ? TextReadability.UnreliableText
            : TextReadability.Readable;
    }

    /// <summary>Whether a letter is visible on a page with the given crop box, in the coordinates of the letter.</summary>
    internal static bool IsVisible(string? value, PdfTextRenderingMode mode, PdfGlyphOrientation orientation, PdfPagePoint start, PdfPageBounds cropBox)
        => !string.IsNullOrWhiteSpace(value) && IsOnPage(mode, orientation, start, cropBox);

    private static bool IsOnPage(PdfTextRenderingMode mode, PdfGlyphOrientation orientation, PdfPagePoint start, PdfPageBounds cropBox)
        => mode is not (PdfTextRenderingMode.Neither or PdfTextRenderingMode.NeitherClip)
            && orientation == PdfGlyphOrientation.Horizontal
            && start.X >= Math.Min(cropBox.Left, cropBox.Right)
            && start.X <= Math.Max(cropBox.Left, cropBox.Right)
            && start.Y >= Math.Min(cropBox.Bottom, cropBox.Top)
            && start.Y <= Math.Max(cropBox.Bottom, cropBox.Top);

    /// <summary>
    /// Whether a letter's text cannot be trusted: one of its characters is a control character (below U+0020), the
    /// replacement character U+FFFD or a private-use character (U+E000 to U+F8FF). One such character makes the whole
    /// letter unreliable.
    /// </summary>
    internal static bool IsUnreliable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        foreach (var c in value)
        {
            if (c < '\u0020' || c == '\uFFFD' || c is >= '\uE000' and <= '\uF8FF')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds the lines of a page from its visible letters: letters on one baseline form a line, from left to right,
    /// with one space at each word gap. The lines run from top to bottom and are normalised.
    /// </summary>
    internal static ValueList<string> BuildLines(IEnumerable<PlacedLetter> letters, List<int>? blockStarts = null,
        ILookup<double, PlacedLetter>? writtenSpaces = null)
    {
        ArgumentNullException.ThrowIfNull(letters);

        // OrderBy is a stable sort; the sequence makes the order total, so the same letters give the same lines.
        var ordered = letters
            .OrderByDescending(x => x.BaselineY)
            .ThenBy(x => x.StartX)
            .ThenBy(x => x.Sequence)
            .ToList();

        var lines = new List<string>();
        var line = new List<PlacedLetter>();
        TextRunBounds? previousEnd = null;
        foreach (var letter in ordered)
        {
            if (line.Count > 0)
            {
                var first = line[0];
                if (first.BaselineY - letter.BaselineY > BaselineTolerance * Math.Max(first.Size, letter.Size))
                {
                    FinishLine();
                    line.Clear();
                }
            }

            line.Add(letter);
        }

        if (line.Count > 0)
        {
            FinishLine();
        }

        return [.. lines];

        void FinishLine()
        {
            IEnumerable<PlacedLetter> contents = line;
            if (writtenSpaces is not null)
            {
                contents = contents.Concat(line.Select(glyph => glyph.BaselineY).Distinct().SelectMany(y => writtenSpaces[y]));
            }
            lines.Add(Join(contents, line[0].BaselineY, out var firstRun, out var lastRun));
            if (previousEnd is { } above && !above.CanWrapTo(firstRun))
            {
                blockStarts?.Add(lines.Count - 1);
            }
            previousEnd = lastRun;
        }
    }

    private readonly record struct TextRunBounds(double Left, double Right, double Baseline, double Size)
    {
        // A wrap returns to the same horizontal area on the next baseline. Allow double-spaced text.
        public bool CanWrapTo(TextRunBounds next) =>
            Baseline - next.Baseline <= 2 * Math.Max(Size, next.Size) && Left < next.Right && next.Left < Right;
    }

    private static string Join(IEnumerable<PlacedLetter> line, double baseline, out TextRunBounds firstRun, out TextRunBounds lastRun)
    {
        var builder = new StringBuilder();
        PlacedLetter? previous = null;

        // The gap is measured from the right-most end so far, so that a narrow glyph drawn over a wider one, such as a
        // separate accent, does not open a gap inside a word.
        TextRunBounds? first = null;
        var end = double.NegativeInfinity;
        var spaceEnd = end;
        var spaces = 0;
        var left = double.PositiveInfinity;
        var size = 0d;
        foreach (var letter in line.OrderBy(x => x.StartX).ThenBy(x => x.Sequence))
        {
            if (string.IsNullOrWhiteSpace(letter.Value))
            {
                // One written word space can bridge adjacent words. Padding, an em space or a space
                // positioned in a table gutter cannot extend the text run from the left-hand cell.
                spaces += letter.Value.Length;
                if (Math.Abs(letter.StartX - end) <= WordGap * letter.Size && letter.EndX - letter.StartX <= letter.Size / 2)
                {
                    spaceEnd = Math.Max(spaceEnd, letter.EndX);
                }
                continue;
            }

            if (previous is { } before)
            {
                var gap = letter.StartX - end;
                var wordGap = WordGap * Math.Max(before.Size, letter.Size);
                if (gap > wordGap)
                {
                    builder.Append(' ');
                    // Across baselines, only join runs touching the break. An inferred space between
                    // separately positioned words can be the gap between adjacent table cells.
                    if (spaces != 1 || Math.Abs(letter.StartX - spaceEnd) > wordGap)
                    {
                        first ??= new(left, end, baseline, size);
                        left = letter.StartX;
                        size = 0;
                    }
                }
            }

            builder.Append(letter.Value);
            previous = letter;
            end = Math.Max(end, letter.EndX);
            spaceEnd = end;
            spaces = 0;
            left = Math.Min(left, letter.StartX);
            size = Math.Max(size, letter.Size);
        }

        lastRun = new(left, end, baseline, size);
        firstRun = first ?? lastRun;
        return TextNormalization.Normalize(builder.ToString());
    }

    private static PageText ReadPage(int number, Func<int, PdfPageEvidence> getPage)
    {
        var page = getPage(number);
        if (page.Error is not null)
        {
            return new PageText(number, [], 0, 0, 0, IsReadable: false);
        }

        var visible = new List<PlacedLetter>();
        var writtenSpaces = new List<PlacedLetter>();
        var unreliable = 0;
        var hasUnmappedGlyphs = false;
        foreach (var glyph in page.Glyphs)
        {
            if (!IsOnPage(glyph.RenderingMode, glyph.Orientation, glyph.Start, page.CropBox))
            {
                continue;
            }

            var value = glyph.HasUnicodeMapping ? glyph.Unicode : UnmappedGlyph.ToString();
            var letter = new PlacedLetter(value, glyph.Start.X, glyph.End.X, glyph.Start.Y, glyph.PointSize, glyph.Sequence);
            if (string.IsNullOrWhiteSpace(value))
            {
                if (value.Length > 0)
                {
                    writtenSpaces.Add(letter);
                }
                continue;
            }

            visible.Add(letter);
            hasUnmappedGlyphs |= !glyph.HasUnicodeMapping;
            if (!glyph.HasUnicodeMapping || IsUnreliable(glyph.Unicode))
            {
                unreliable++;
            }
        }

        var blockStarts = new List<int>();
        var lines = BuildLines(visible, blockStarts, writtenSpaces.ToLookup(glyph => glyph.BaselineY));
        return new PageText(number, lines, visible.Count, unreliable, page.ImageCount, IsReadable: true)
        {
            BlockStarts = [.. blockStarts],
            HasUnmappedGlyphs = hasUnmappedGlyphs,
        };
    }
}
