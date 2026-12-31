using System.IO.Compression;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>Carriers whose text cannot be read: a scan, text that is not drawn, and fonts without a Unicode mapping.</summary>
internal static partial class CarrierFactory
{
    public const string LatoName = "Lato-Regular";

    public static byte[]? ResolveLato(string name) => name switch
    {
        LatoName or "Lato" => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Lato-Regular.ttf")),
        "Lato-Bold" or "Lato,Bold" => ReadLatoBold(),
        _ => null,
    };

    // Reuse the full face shipped with the pinned QuestPDF test package. No installed fonts are needed.
    private static byte[] ReadLatoBold()
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "questpdf_fonts_lato.br"));
        using var archive = new BrotliStream(file, CompressionMode.Decompress);
        using var reader = new BinaryReader(archive);
        var header = "QUESTPDF-ARCHIVE\u0001"u8;
        if (!reader.ReadBytes(header.Length).AsSpan().SequenceEqual(header))
        {
            throw new InvalidDataException("Unknown QuestPDF font archive format.");
        }

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var bytes = reader.ReadBytes(reader.ReadInt32());
            if (name == "Lato-Bold.ttf")
            {
                return bytes;
            }
        }

        throw new InvalidDataException("QuestPDF's font archive has no Lato-Bold.ttf.");
    }

    /// <summary>One line in a font whose character names are the only source of its text, on a page box with indirect numbers.</summary>
    public static byte[] NamedCharacters()
    {
        const string content = "BT /F0 12 Tf 72 720 Td (Soci\\001t\\001 Exemple, remise de 20 \\002) Tj ET";
        return ClassicPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 6 0 R 7 0 R] /Resources << /Font << /F0 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 1 /LastChar 126 "
                + $"/Widths [{string.Join(' ', Enumerable.Repeat(556, 126))}] "
                + "/Encoding << /BaseEncoding /WinAnsiEncoding /Differences [1 /eacute /percent] >> >>",
            FormattableString.Invariant($"<< /Length {content.Length} >>\nstream\n{content}\nendstream"),
            "595",
            "842",
        ]);
    }

    /// <summary>A placeholder page followed by one visible A per face, as in issue #71.</summary>
    public static byte[] TrueTypePair(string regular = "Lato", string bold = "Lato,Bold", double boldWidth = 694.5,
        string? differences = null, string? boldDescriptorName = null)
    {
        const string winAnsi = "/WinAnsiEncoding";
        const string content = "BT 0 Tr /F0 24 Tf 72 720 Td (A) Tj /F1 24 Tf (A) Tj ET";
        return ClassicPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F0 5 0 R /F1 7 0 R >> >> /Contents 9 0 R >>",
            Font(regular, 6, 677, winAnsi),
            Descriptor(regular),
            Font(bold, 8, boldWidth, differences is null ? winAnsi : $"<< /BaseEncoding /WinAnsiEncoding /Differences [{differences}] >>"),
            Descriptor(boldDescriptorName ?? bold),
            FormattableString.Invariant($"<< /Length {content.Length} >>\nstream\n{content}\nendstream"),
        ]);

        static string Font(string name, int descriptor, double width, string encoding) =>
            FormattableString.Invariant($"<< /Type /Font /Subtype /TrueType /BaseFont /{name} /FontDescriptor {descriptor} 0 R /Encoding {encoding} /FirstChar 65 /LastChar 65 /Widths [{width}] >>");

        static string Descriptor(string name) =>
            $"<< /Type /FontDescriptor /FontName /{name} /Flags 32 /Ascent 957 /Descent -239 /ItalicAngle 0 /FontBBox [0 0 0 0] /CapHeight 0 /StemV 0 >>";
    }

    /// <summary>The invoice number is printed only in the unembedded font.</summary>
    public static byte[] UnembeddedTrueType() => WithTrueTypeNumber(
        InvoiceCarrier.Render(TestInvoices.Simple() with { Number = "" }, CarrierStyle.German));

    public static byte[] WithTrueTypeNumber(byte[] carrier, string baseFont = LatoName, int zeroWidth = 580) =>
        CarrierPatch.Apply(carrier, patch =>
        {
            // Lato Regular advances in PDF text units for WinAnsi codes 45 ('-') to 82 ('R').
            double[] widths = [371.5, 236, 452, zeroWidth, 580, 580, 580, 580, 580, 580, 580, 580, 580,
                250, 261.5, 580, 580, 580, 447.5, 836.5, 677, 646.5, 668, 760.5, 577.5, 565.5, 730.5,
                763.5, 280, 422.5, 662.5, 513.5, 928.5, 763.5, 800.5, 600.5, 800.5, 626.5];
            var font = patch.Builder.AddObject(DictionaryToken.Empty.With("Type", NameToken.Font)
                .With("Subtype", NameToken.Create("TrueType")).With("BaseFont", NameToken.Create(baseFont))
                .With("Encoding", NameToken.Create("WinAnsiEncoding")).With("FirstChar", new NumericToken(45))
                .With("LastChar", new NumericToken(82)).With("Widths", new ArrayToken(widths.Select(w => new NumericToken(w)).ToArray())));

            var resourceName = $"InvoiceFont{font.Data.ObjectNumber}";
            patch.AppendToFirstPage($"q BT /{resourceName} 16 Tf 50 50 Td (RE-2026-0001) Tj ET Q\n", resources =>
            {
                var fonts = patch.ResourceDictionary(resources, "Font");
                return resources.With("Font", fonts.With(resourceName, font));
            });
        });

    /// <summary>A page that shows one byte using a simple TrueType font with an explicit one-entry width table.</summary>
    public static byte[] WithOneGlyph(string encoding, byte code, IToken width, bool selectUnused = false, string? unicode = null) =>
        CarrierPatch.Apply(Simple(), patch =>
        {
            var font = DictionaryToken.Empty.With("Type", NameToken.Font).With("Subtype", NameToken.Create("TrueType"))
                .With("BaseFont", NameToken.Create(LatoName)).With("Encoding", NameToken.Create(encoding))
                .With("FirstChar", new NumericToken(code)).With("LastChar", new NumericToken(code))
                .With("Widths", new ArrayToken([width]));
            if (unicode is not null)
            {
                font = font.With("ToUnicode", UnicodeMap(patch, code, unicode));
            }

            var used = patch.Builder.AddObject(font);
            var select = selectUnused ? "/Unused 10 Tf " : "";
            patch.AppendToFirstPage($"q BT {select}/Used 16 Tf 50 50 Td <{code:X2}> Tj ET Q\n", resources =>
            {
                var fonts = patch.ResourceDictionary(resources, "Font");
                if (selectUnused)
                {
                    fonts = fonts.With("Unused", patch.Builder.AddObject(font));
                }

                return resources.With("Font", fonts.With("Used", used));
            });
        });

    /// <summary>
    /// Adds a line with a single glyph in a separate font. By default it is a telephone (ZapfDingbats code 37)
    /// with a lone surrogate in its ToUnicode map. A digit uses Courier so its print form stays the same.
    /// </summary>
    public static byte[] WithMappedGlyph(byte[] pdf, string before = "Contact ", byte code = 37, string after = "",
        string unicode = "D83D", int page = 1, int mode = 0) => CarrierPatch.Apply(pdf, patch =>
    {
        var courier = DictionaryToken.Empty.With("Type", NameToken.Font).With("Subtype", NameToken.Create("Type1"))
            .With("BaseFont", NameToken.Create("Courier"));
        var special = code == 37
            ? courier.With("BaseFont", NameToken.Create("ZapfDingbats"))
                .With("FirstChar", new NumericToken(code)).With("LastChar", new NumericToken(code))
                .With("Widths", new ArrayToken([new NumericToken(719)]))
            : courier;
        var mapped = patch.Builder.AddObject(special.With("ToUnicode", UnicodeMap(patch, code, unicode)));
        var content = FormattableString.Invariant(
            $"q BT {mode} Tr 50 40 Td /Plain 12 Tf ({before}) Tj /Mapped 12 Tf <{code:X2}> Tj /Plain 12 Tf ({after}) Tj ET Q\n");
        patch.AppendToPage(patch.Pages().ElementAt(page - 1), content, resources =>
        {
            var fonts = patch.ResourceDictionary(resources, "Font");
            return resources.With("Font", fonts.With("Plain", patch.Builder.AddObject(courier)).With("Mapped", mapped));
        });
    });

    private static IndirectReferenceToken UnicodeMap(CarrierPatch patch, byte code, string unicode)
    {
        var cmap = $"""
            /CIDInit /ProcSet findresource begin 12 dict begin begincmap
            /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
            /CMapName /RaitungTest def /CMapType 2 def
            1 begincodespacerange <00> <FF> endcodespacerange
            1 beginbfchar <{code:X2}> <{unicode}> endbfchar
            endcmap CMapName currentdict /CMap defineresource pop end end
            """;
        return patch.Builder.AddObject(new StreamToken(DictionaryToken.Empty, Encoding.ASCII.GetBytes(cmap)));
    }

    /// <summary>Two unembedded fonts in the OCR layer. A later use shares the original regular font object.</summary>
    public static byte[] SearchableScan(int mode = 3, int? reuseMode = null, bool laterPage = false) =>
        CarrierPatch.Apply(ImageOnly(laterPage ? 2 : 1), patch =>
        {
            IndirectReferenceToken Font(string name, int width) => patch.Builder.AddObject(DictionaryToken.Empty
                .With("Type", NameToken.Font).With("Subtype", NameToken.Create("TrueType"))
                .With("BaseFont", NameToken.Create(name)).With("Encoding", NameToken.Create("WinAnsiEncoding"))
                .With("FirstChar", new NumericToken(65)).With("LastChar", new NumericToken(65))
                .With("Widths", new ArrayToken([new NumericToken(width)])));

            var regular = Font("Arial", 667);
            var fonts = DictionaryToken.Empty.With("F0", regular).With("F1", Font("Arial,Bold", 722));
            var first = FormattableString.Invariant($"BT {mode} Tr /F0 12 Tf 72 720 Td (A) Tj /F1 12 Tf (A) Tj ET\n");
            var reuse = reuseMode is int next
                ? FormattableString.Invariant($"BT {next} Tr /F0 12 Tf 72 700 Td (A) Tj ET\n") : "";
            patch.AppendToFirstPage(first + (laterPage ? "" : reuse), resources => resources.With("Font", fonts));
            if (laterPage)
            {
                patch.AppendToPage(patch.Pages().Last(), reuse, resources =>
                    resources.With("Font", DictionaryToken.Empty.With("F0", regular)));
            }
        });

    /// <summary>The OCR font also paints text in a tiling pattern with no explicit rendering mode.</summary>
    public static byte[] ScanWithTilingPattern() => CarrierPatch.Apply(ImageOnly(), patch =>
    {
        var font = patch.Builder.AddObject(DictionaryToken.Empty.With("Type", NameToken.Font)
            .With("Subtype", NameToken.Create("TrueType")).With("BaseFont", NameToken.Create(LatoName))
            .With("Encoding", NameToken.Create("WinAnsiEncoding")).With("FirstChar", new NumericToken(65))
            .With("LastChar", new NumericToken(65)).With("Widths", new ArrayToken([new NumericToken(677)])));
        var fonts = DictionaryToken.Empty.With("F", font);
        var step = new NumericToken(20);
        var pattern = DictionaryToken.Empty.With("Type", NameToken.Create("Pattern"))
            .With("PatternType", new NumericToken(1)).With("PaintType", new NumericToken(1)).With("TilingType", new NumericToken(1))
            .With("BBox", new ArrayToken([new NumericToken(0), new NumericToken(0), step, step]))
            .With("XStep", step).With("YStep", step).With("Resources", DictionaryToken.Empty.With("Font", fonts));
        var cell = patch.Builder.AddObject(new StreamToken(pattern, "BT /F 12 Tf 2 2 Td (A) Tj ET\n"u8.ToArray()));
        patch.AppendToFirstPage("BT 3 Tr /F 12 Tf 72 720 Td (A) Tj ET /Pattern cs /P scn 60 600 100 100 re f\n",
            resources => resources.With("Font", fonts).With("Pattern", DictionaryToken.Empty.With("P", cell)));
    });

    /// <summary>Pages whose only content is an image, as a scanner produces them.</summary>
    public static byte[] ImageOnly(int pages = 1)
    {
        var image = Png.Gradient(64, 32);
        return Document.Create(container =>
            {
                for (var i = 0; i < pages; i++)
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.Margin(20, Unit.Millimetre);
                        page.Content().Width(160).Image(image);
                    });
                }
            })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_3B })
            .WithMetadata(new DocumentMetadata
            {
                Title = "Scan",
                Creator = "Raitung test carriers",
                CreationDate = s_created,
                ModifiedDate = s_created,
            })
            .GeneratePdf();
    }

    /// <summary>
    /// The carrier with all of its text in rendering mode 3 (neither fill nor stroke), as the text layer of a scan: a
    /// content stream <c>3 Tr</c> runs before each page's own content, which never sets the mode itself.
    /// </summary>
    public static byte[] InvisibleText(byte[] carrier) => CarrierPatch.Apply(carrier, patch => patch.PrependToPages("3 Tr\n"));

    /// <summary>A MINIMUM invoice whose number ends in an italic X; only that glyph uses the italic font.</summary>
    public static byte[] InvoiceWithItalicSuffix(bool repeatNumber) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.Content().Column(column =>
        {
            column.Item().Text(text =>
            {
                text.Span("Invoice MIN-1");
                text.Span("X").Italic();
            });
            column.Item().Text("Seller VAT ID DE123456789");
            column.Item().Text("Invoice date 01.12.2026");
            column.Item().Text("Net 100,00 EUR. VAT 19,00 EUR. Total 119,00 EUR.");
            if (repeatNumber)
            {
                column.Item().Text("Payment reference MIN-1X");
            }
        });
    })).WithMetadata(new DocumentMetadata { CreationDate = s_created, ModifiedDate = s_created }).GeneratePdf();

    /// <summary>The carrier with <c>/ToUnicode</c> removed from fonts whose base name contains the given text.</summary>
    public static byte[] WithoutUnicodeMapping(byte[] carrier, string baseFontContains = "") => CarrierPatch.Apply(carrier, patch =>
    {
        var changed = 0;
        foreach (var reference in patch.Objects().ToList())
        {
            if (patch.Get(reference) is DictionaryToken font
                && font.Data.TryGetValue("Type", out var type) && type is NameToken { Data: "Font" }
                && font.Data.ContainsKey("ToUnicode")
                && font.Data.TryGetValue("BaseFont", out var name) && name is NameToken baseFont
                && baseFont.Data.Contains(baseFontContains, StringComparison.Ordinal))
            {
                var entries = font.Data
                    .Where(x => x.Key != "ToUnicode")
                    .ToDictionary(x => NameToken.Create(x.Key), x => x.Value);
                patch.Builder.ReplaceObject(reference, new DictionaryToken(entries));
                changed++;
            }
        }

        Assert.True(changed > 0, "The carrier has no matching font with /ToUnicode.");
    });
}
