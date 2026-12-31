using System.Text;

namespace Raitung.Pdf.Internal;

/// <summary>Whether the visible text of a document can be compared with its invoice, and if not, why.</summary>
internal enum TextReadability
{
    /// <summary>Enough visible letters, and few enough of them unreliable.</summary>
    Readable,

    /// <summary>Fewer visible letters than <see cref="PageTextReader.MinimumVisibleLetters"/>.</summary>
    NoText,

    /// <summary>More than <see cref="PageTextReader.UnreliableLetterPercent"/> % of the visible letters are unreliable.</summary>
    UnreliableText,

    /// <summary>A page's content could not be read.</summary>
    PageNotReadable,

    /// <summary>The PDF does not permit copying its text, so no page was read.</summary>
    NotPermitted,
}

/// <summary>A letter as the line building sees it: its text, where it starts and ends on its baseline, and its size.</summary>
/// <param name="Value">The letter's text.</param>
/// <param name="StartX">The x coordinate of the start of its baseline.</param>
/// <param name="EndX">The x coordinate of the end of its baseline.</param>
/// <param name="BaselineY">The y coordinate of its baseline; larger is higher on the page.</param>
/// <param name="Size">The font size in points, the unit of the tolerances.</param>
/// <param name="Sequence">Its position in the page's content, the last tie-break of the sort.</param>
internal readonly record struct PlacedLetter(string Value, double StartX, double EndX, double BaselineY, double Size, int Sequence);

/// <summary>The visible text of one page.</summary>
/// <param name="Number">The 1-based page number.</param>
/// <param name="Lines">The lines from top to bottom, normalised with <see cref="TextNormalization.Normalize"/>.</param>
/// <param name="VisibleLetters">The number of visible letters.</param>
/// <param name="UnreliableLetters">The number of visible letters whose text cannot be trusted.</param>
/// <param name="Images">The number of images on the page.</param>
/// <param name="IsReadable"><see langword="false"/> when the page's content could not be read.</param>
internal sealed record PageText(int Number, ValueList<string> Lines, int VisibleLetters, int UnreliableLetters, int Images, bool IsReadable)
{
    /// <summary>Indices of lines separated from the preceding line by a column or a vertical gap.</summary>
    public ValueList<int> BlockStarts { get; init; } = [];

    /// <summary>Joins neighbouring lines for BT-1. A space can occur inside an identifier, a newline cannot.</summary>
    public string TextForInvoiceNumber()
    {
        var text = new StringBuilder();
        var block = 0;
        for (var i = 0; i < Lines.Count; i++)
        {
            if (block < BlockStarts.Count && i == BlockStarts[block])
            {
                text.Append('\n');
                block++;
            }
            else if (i > 0)
            {
                text.Append(' ');
            }
            text.Append(Lines[i].AsSpan().Trim(' '));
        }
        return text.ToString();
    }

    /// <summary>A drawn, visible glyph on this page has no Unicode mapping.</summary>
    public bool HasUnmappedGlyphs { get; init; }

    /// <summary>A page with at least one image and no visible letter, such as a scan.</summary>
    public bool IsImageOnly => IsReadable && Images > 0 && VisibleLetters == 0;
}

/// <summary>The visible text of a document, page by page, and whether it can be trusted.</summary>
/// <param name="Pages">Every page, in order.</param>
/// <param name="Readability">The judgement over all pages.</param>
internal sealed record DocumentText(ValueList<PageText> Pages, TextReadability Readability)
{
    /// <summary>The number of visible letters in the document.</summary>
    public int VisibleLetters => Pages.Sum(x => x.VisibleLetters);

    /// <summary>The numbers of the image-only pages.</summary>
    public ValueList<int> ImageOnlyPages => [.. Pages.Where(x => x.IsImageOnly).Select(x => x.Number)];

    /// <summary>The numbers of the pages whose content could not be read.</summary>
    public ValueList<int> UnreadablePages => [.. Pages.Where(x => !x.IsReadable).Select(x => x.Number)];

    /// <summary>Pages with gaps in visible text. Every field search shares this coverage information.</summary>
    public ValueList<int> UnresolvedGlyphPages { get; } = [.. Pages.Where(x => x.HasUnmappedGlyphs).Select(x => x.Number)];
}
