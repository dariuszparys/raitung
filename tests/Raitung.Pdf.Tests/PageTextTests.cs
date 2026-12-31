using Blattkern;
using Raitung.Pdf.Internal;
using Raitung.Pdf.Tests.Carriers;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

/// <summary>The visible text of a PDF as lines per page, and the judgement whether it can be trusted.</summary>
public sealed class PageTextTests(ITestOutputHelper output)
{
    private static readonly PdfPageBounds s_a4 = new(0, 0, 595, 842);

    [Fact]
    public void Lines_of_a_rendered_carrier_contain_its_invoice_number_and_amount()
    {
        var text = Read(CarrierFactory.Simple());

        Assert.Equal(TextReadability.Readable, text.Readability);
        var page = Assert.Single(text.Pages);
        Assert.Contains(page.Lines, x => x.Contains("RE-2026-1000", StringComparison.Ordinal));
        Assert.Contains(page.Lines, x => x.Contains("1.140,00", StringComparison.Ordinal));
        Assert.Equal("Rechnung RE-2026-1000 - Seite 1 von 1", page.Lines[0]);
        Assert.Empty(text.ImageOnlyPages);
        Assert.Empty(text.UnreadablePages);
    }

    [Fact]
    public void Three_page_carrier_reports_three_pages_with_text()
    {
        var text = Read(CarrierFactory.PagesImagesTransparency());

        Assert.Equal(TextReadability.Readable, text.Readability);
        Assert.Equal([1, 2, 3], text.Pages.Select(x => x.Number));
        Assert.All(text.Pages, page =>
        {
            Assert.True(page.Images > 0);
            Assert.True(page.VisibleLetters > 0);
            Assert.Contains($"Seite {page.Number} von 3", page.Lines[0], StringComparison.Ordinal);
        });
        Assert.Empty(text.ImageOnlyPages);
    }

    [Fact]
    public void Image_only_page_gives_no_text_and_is_recorded()
    {
        var text = Read(CarrierFactory.ImageOnly());

        Assert.Equal(TextReadability.NoText, text.Readability);
        Assert.Equal(0, text.VisibleLetters);
        Assert.Equal([1], text.ImageOnlyPages);
        Assert.Equal(1, text.Pages[0].Images);
    }

    [Fact]
    public void Text_in_rendering_mode_3_gives_no_text()
    {
        var text = Read(CarrierFactory.InvisibleText(CarrierFactory.Simple()));

        Assert.Equal(TextReadability.NoText, text.Readability);
        Assert.Equal(0, text.VisibleLetters);
        Assert.Empty(text.Pages[0].Lines);
        Assert.Empty(text.ImageOnlyPages);
    }

    [Fact]
    public void Text_without_a_Unicode_mapping_gives_unreliable_text()
    {
        var text = Read(CarrierFactory.WithoutUnicodeMapping(CarrierFactory.Simple()));

        var page = Assert.Single(text.Pages);
        output.WriteLine($"{text.Readability}: {page.UnreliableLetters} of {page.VisibleLetters} visible letters unreliable");
        foreach (var line in page.Lines)
        {
            output.WriteLine(Escape(line));
        }

        Assert.Equal(TextReadability.UnreliableText, text.Readability);
        Assert.DoesNotContain(page.Lines, x => x.Contains("RE-2026-1000", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_outside_the_crop_box_is_not_read()
    {
        // The heading's baseline is at y = 767.5 and the text starts at x = 56.7; the crop box's lower-left corner is
        // not at the origin, so this also shows that letters and crop box use the same coordinates.
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var page = patch.FirstPage();
            var dictionary = (DictionaryToken)patch.Get(page)!;
            patch.Builder.ReplaceObject(page, dictionary.With(
                "CropBox",
                new ArrayToken([new NumericToken(10), new NumericToken(100), new NumericToken(595), new NumericToken(760)])));
        });

        var lines = Read(pdf).Pages[0].Lines;

        Assert.Equal(4, lines.Count);
        Assert.StartsWith("Muster Software GmbH", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Text_turned_by_the_page_rotation_is_not_read()
    {
        // Rotated by /Rotate 90, the horizontal text of the page runs vertically for the reader.
        var pdf = CarrierPatch.Apply(CarrierFactory.Simple(), patch =>
        {
            var page = patch.FirstPage();
            var dictionary = (DictionaryToken)patch.Get(page)!;
            patch.Builder.ReplaceObject(page, dictionary.With("Rotate", new NumericToken(90)));
        });

        var text = Read(pdf);

        Assert.Equal(TextReadability.NoText, text.Readability);
        Assert.Equal(0, text.VisibleLetters);
    }

    [Fact]
    public void Same_carrier_gives_equal_text()
        => Assert.Equal(Read(CarrierFactory.PagesImagesTransparency()), Read(CarrierFactory.PagesImagesTransparency()));

    [Fact]
    public void Text_is_read_from_character_names_on_a_page_box_with_indirect_numbers()
    {
        var text = Read(CarrierFactory.NamedCharacters());

        Assert.Equal(TextReadability.Readable, text.Readability);
        Assert.Equal(["Société Exemple, remise de 20 %"], Assert.Single(text.Pages).Lines);
        Assert.Empty(text.UnresolvedGlyphPages);
    }

    [Fact]
    public void Page_that_cannot_be_read_is_reported_and_the_others_are_read()
    {
        using var carrier = PdfDocument.Open(CarrierFactory.PagesImagesTransparency(), TestContext.Current.CancellationToken);

        var pages = carrier.ReadPageEvidence(TestContext.Current.CancellationToken);
        var text = PageTextReader.Read(3, number => number == 2
            ? new PdfPageEvidence(2, default, 0, [], 0, PdfErrorCode.MalformedPdf)
            : pages[number - 1]);

        Assert.Equal(TextReadability.PageNotReadable, text.Readability);
        Assert.Equal([2], text.UnreadablePages);
        Assert.Empty(text.Pages[1].Lines);
        Assert.False(text.Pages[1].IsImageOnly);
        Assert.NotEmpty(text.Pages[0].Lines);
        Assert.NotEmpty(text.Pages[2].Lines);
    }

    [Fact]
    public void Null_carrier_is_rejected() => Assert.Throws<ArgumentNullException>(() => PageTextReader.Read(null!));

    [Theory]
    [InlineData(0, 0, false, "NoText")]
    [InlineData(19, 0, false, "NoText")]
    [InlineData(20, 0, false, "Readable")]
    [InlineData(20, 2, false, "Readable")]
    [InlineData(20, 3, false, "UnreliableText")]
    [InlineData(100, 10, false, "Readable")]
    [InlineData(100, 11, false, "UnreliableText")]
    [InlineData(10, 10, false, "NoText")]
    [InlineData(100, 0, true, "PageNotReadable")]
    [InlineData(0, 0, true, "PageNotReadable")]
    [InlineData(100, 100, true, "PageNotReadable")]
    public void Readability_follows_the_thresholds_and_their_order(int visible, int unreliable, bool unreadable, string expected)
        => Assert.Equal(expected, PageTextReader.Classify(visible, unreliable, unreadable).ToString());

    [Fact]
    public void Thresholds_are_the_specified_ones()
    {
        Assert.Equal(20, PageTextReader.MinimumVisibleLetters);
        Assert.Equal(10, PageTextReader.UnreliableLetterPercent);
    }

    [Theory]
    [InlineData("\u0000", true)]
    [InlineData("\u0002", true)]
    [InlineData("\u001F", true)]
    [InlineData("\uFFFD", true)]
    [InlineData("\uE000", true)]
    [InlineData("\uF8FF", true)]
    [InlineData("f\u0002", true)]
    [InlineData("A", false)]
    [InlineData("€", false)]
    [InlineData(" ", false)]
    [InlineData("\u007F", false)]
    [InlineData("\uD7FF", false)]
    [InlineData("\uF900", false)]
    [InlineData("fi", false)]
    public void Control_replacement_and_private_use_characters_are_unreliable(string value, bool expected)
        => Assert.Equal(expected, PageTextReader.IsUnreliable(value));

    public static TheoryData<string, PdfTextRenderingMode, PdfGlyphOrientation, double, double, bool> VisibilityCases => new()
    {
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 100, true },
        { "A", PdfTextRenderingMode.Stroke, PdfGlyphOrientation.Horizontal, 100, 100, true },
        { "A", PdfTextRenderingMode.FillClip, PdfGlyphOrientation.Horizontal, 100, 100, true },
        { "A", PdfTextRenderingMode.Neither, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { "A", PdfTextRenderingMode.NeitherClip, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { "", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { " ", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { "\u00A0", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { "\t", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Rotate90, 100, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Rotate180, 100, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Rotate270, 100, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Other, 100, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, -0.1, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 595.1, 100, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, 842.1, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 100, -0.1, false },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 0, 0, true },
        { "A", PdfTextRenderingMode.Fill, PdfGlyphOrientation.Horizontal, 595, 842, true },
    };

    [Theory]
    [MemberData(nameof(VisibilityCases))]
    public void Letter_is_visible_when_drawn_not_blank_horizontal_and_inside_the_crop_box(
        string value, PdfTextRenderingMode mode, PdfGlyphOrientation orientation, double x, double y, bool expected)
        => Assert.Equal(expected, PageTextReader.IsVisible(value, mode, orientation, new PdfPagePoint(x, y), s_a4));

    [Theory]
    [InlineData(PdfTextRenderingMode.Fill, 100, true)]
    [InlineData(PdfTextRenderingMode.Neither, 100, false)]
    [InlineData(PdfTextRenderingMode.NeitherClip, 100, false)]
    [InlineData(PdfTextRenderingMode.Fill, -10, false)]
    public void Only_visible_unmapped_glyphs_affect_readability(PdfTextRenderingMode mode, double x, bool expected)
    {
        var glyph = new PdfPageGlyph("\uFFFD", new(x, 100), new(x + 5, 100), 10, mode, PdfGlyphOrientation.Horizontal, 0)
        {
            HasUnicodeMapping = false,
        };
        var text = PageTextReader.Read(1, _ => new PdfPageEvidence(1, s_a4, 0, [glyph], 0, null));

        var page = Assert.Single(text.Pages);
        Assert.Equal(expected, page.HasUnmappedGlyphs);
        Assert.Equal(expected ? 1 : 0, page.UnreliableLetters);
    }

    [Fact]
    public void Letters_are_ordered_by_position_not_by_sequence()
    {
        var letters = Word("ab", x: 0, y: 700).Reverse().Select((x, index) => x with { Sequence = index });

        Assert.Equal(["ab"], PageTextReader.BuildLines(letters));
    }

    [Fact]
    public void Lines_run_from_top_to_bottom()
    {
        var letters = Word("Bottom", x: 0, y: 680).Concat(Word("Top", x: 0, y: 700, sequence: 10));

        Assert.Equal(["Top", "Bottom"], PageTextReader.BuildLines(letters));
    }

    [Theory]
    [InlineData(1.9, 1)]
    [InlineData(2.0, 1)]
    [InlineData(2.1, 2)]
    public void Baselines_within_the_tolerance_form_one_line(double offset, int expectedLines)
    {
        // The font size is 10, so the tolerance is 2.
        var letters = Word("ab", x: 0, y: 700).Concat(Word("cd", x: 20, y: 700 - offset, sequence: 10));

        Assert.Equal(expectedLines, PageTextReader.BuildLines(letters).Count);
    }

    [Theory]
    [InlineData(-0.6, "abcd")]
    [InlineData(0, "abcd")]
    [InlineData(1.4, "abcd")]
    [InlineData(1.6, "ab cd")]
    [InlineData(50, "ab cd")]
    public void Gap_wider_than_a_word_gap_becomes_one_space(double gap, string expected)
    {
        // The font size is 10, so the word gap is 1.5; each letter is 5 wide.
        var letters = Word("ab", x: 0, y: 700).Concat(Word("cd", x: 10 + gap, y: 700, sequence: 10));

        Assert.Equal([expected], PageTextReader.BuildLines(letters));
    }

    [Fact]
    public void Glyph_drawn_over_a_wider_one_opens_no_gap()
    {
        // A separate accent (1 to 3) over a letter (0 to 5), followed by the next letter at 5.
        var letters = new[]
        {
            new PlacedLetter("a", 0, 5, 700, 10, 0),
            new PlacedLetter("\u00B4", 1, 3, 700, 10, 1),
            new PlacedLetter("b", 5, 10, 700, 10, 2),
        };

        Assert.Equal(["a\u00B4b"], PageTextReader.BuildLines(letters));
    }

    [Fact]
    public void Lines_are_normalised()
    {
        var letters = Word("RE", x: 0, y: 700).Concat(Word("\u20132026", x: 10, y: 700, sequence: 10));

        Assert.Equal(["RE-2026"], PageTextReader.BuildLines(letters));
    }

    [Fact]
    public void Order_of_the_letters_does_not_change_the_lines()
    {
        var letters = Word("Rechnung", x: 0, y: 700)
            .Concat(Word("RE-2026-1000", x: 45, y: 700.5, sequence: 20))
            .Concat(Word("1.140,00", x: 0, y: 680, sequence: 40))
            .ToList();
        var expected = PageTextReader.BuildLines(letters);

        Assert.Equal(["Rechnung RE-2026-1000", "1.140,00"], expected);
        Assert.Equal(expected, PageTextReader.BuildLines(Enumerable.Reverse(letters)));
        Assert.Equal(expected, PageTextReader.BuildLines(letters.OrderBy(x => x.Value, StringComparer.Ordinal).ThenBy(x => x.StartX)));
    }

    private static DocumentText Read(byte[] pdf)
    {
        using var carrier = PdfDocument.Open(pdf);
        return PageTextReader.Read(carrier);
    }

    /// <summary>Letters of size 10, each 5 wide, without gaps.</summary>
    private static IEnumerable<PlacedLetter> Word(string text, double x, double y, int sequence = 0)
        => text.Select((c, index) => new PlacedLetter(c.ToString(), x + (index * 5), x + (index * 5) + 5, y, 10, sequence + index));

    /// <summary>The line with its unreliable characters written as escapes, so that the test output shows them.</summary>
    private static string Escape(string line)
        => string.Concat(line.Select(c => PageTextReader.IsUnreliable(c.ToString()) ? $"\\u{(int)c:X4}" : c.ToString()));
}
