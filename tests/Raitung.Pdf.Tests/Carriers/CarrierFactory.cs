using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;
using Raitung.Tests;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>A carrier PDF under test and what the pre-flight check must say about it.</summary>
/// <param name="Name">A file-name-safe name.</param>
/// <param name="Create">Generates the carrier.</param>
/// <param name="Expected">The problem kinds the check must report; empty when the carrier must be accepted.</param>
/// <param name="Repair">The repair that must make this carrier suitable for embedding, when applicable.</param>
/// <param name="Clause">The specific PDF/A-3 clause to check when the problem kind covers more than one clause.</param>
public sealed record CarrierCase(string Name, Func<byte[]> Create, PdfProblemKind[] Expected, PdfRepairs Repair = PdfRepairs.None, string? Clause = null)
{
    public override string ToString() => Name;
}

/// <summary>
/// Generates plain and difficult carrier PDFs with QuestPDF, PdfPig, Blattkern and hand-written PDF objects.
/// </summary>
internal static partial class CarrierFactory
{
    private static readonly DateTimeOffset s_created = new(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1));

    static CarrierFactory() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>The carriers that must become valid hybrid invoices.</summary>
    public static IReadOnlyList<CarrierCase> Accepted { get; } =
    [
        new("questpdf-simple", Simple, []),
        new("questpdf-pages-images-transparency", PagesImagesTransparency, []),
        new("questpdf-pdfa3b", PdfA3b, []),
        new("object-streams", () => ObjectStreamWriter.Rewrite(Simple()), []),
        new("existing-attachment", ExistingAttachment, []),
        new("names-tree-with-kids", NamesTreeWithKids, []),
        new("existing-xmp", ExistingXmp, []),
        new("attachment-without-mime-type", AttachmentWithoutMimeType, []),
        new("pdfx-output-intent", PdfXOutputIntent, []),
        new("gray-content", GrayContent, []),
        new("link-with-print-flag", LinkWithPrintFlag, []),
        new("linearized", Linearized, []),
        new("searchable-scan", () => SearchableScan(), []),
        new("header-crlf", () => Classic(), []),
        new("ms-print-offsets", () => Classic(objectPrefix: "\n"), []),
        new("spire-offsets", () => ObjectStreamWriter.Rewrite(Simple(), countHeaderLineBreak: true), []),
        new("catalog-null-aa", () => Classic(catalog: "/AA null"), []),
        new("form-null-xfa", () => Classic(catalog: "/AcroForm << /Fields [] /XFA null >>"), []),
        new("indirect-names", () => WithMetadata(ExistingXmpPacket, indirectNames: true), []),
        new("inherited-geometry", () => CarrierPatch.Apply(Simple(), patch => patch.InheritPageProperties(indirect: true, rotation: 90)), []),
        new("blattkern-report", BlattkernReport, []),
    ];

    /// <summary>The carriers the pre-flight check must reject, with the reason.</summary>
    public static IReadOnlyList<CarrierCase> Rejected { get; } =
    [
        new("fonts-not-embedded", StandardFonts, [PdfProblemKind.FontNotEmbedded]),
        new("truetype-font", UnembeddedTrueType, [PdfProblemKind.FontNotEmbedded], PdfRepairs.EmbedTrueTypeFonts),
        new("encrypted", Encrypted, [PdfProblemKind.Encrypted]),
        new("already-hybrid", AlreadyHybrid, [PdfProblemKind.AlreadyHybridInvoice]),
        new("zugferd1-attachment", Zugferd1Attachment, [PdfProblemKind.AlreadyHybridInvoice]),
        new("unreadable-xmp", UnreadableXmp, [PdfProblemKind.InvalidMetadata]),
        new("pdf-2.0-header", Pdf20Header, [PdfProblemKind.UnsupportedHeader]),
        new("cmyk-content", CmykContent, [PdfProblemKind.DeviceColourNotCovered]),
        new("cmyk-image", CmykImage, [PdfProblemKind.DeviceColourNotCovered]),
        new("interpolated-image", InterpolatedImage, [PdfProblemKind.ForbiddenXObject], PdfRepairs.Interpolate),
        new("lzw-stream", LzwStream, [PdfProblemKind.ForbiddenFilter]),
        new("blend-mode-unknown", UnknownBlendMode, [PdfProblemKind.ForbiddenGraphicsState]),
        new("javascript-open-action", JavaScriptOpenAction, [PdfProblemKind.ForbiddenAction], PdfRepairs.Actions),
        new("launch-open-action", LaunchOpenAction, [PdfProblemKind.ForbiddenAction], PdfRepairs.Actions),
        new("chained-open-action", ChainedOpenAction, [PdfProblemKind.ForbiddenAction], PdfRepairs.Actions),
        new("page-additional-action", PageAdditionalAction, [PdfProblemKind.ForbiddenAction], PdfRepairs.Actions, Clause: "6.5.2"),
        new("link-without-flags", LinkWithoutFlags, [PdfProblemKind.ForbiddenAnnotation], PdfRepairs.AnnotationFlags),
        new("xmp-undefined-property", XmpUndefinedProperty, [PdfProblemKind.UndefinedMetadataProperty]),
        new("certified", Certified, [PdfProblemKind.DigitallySigned]),
        new("orphan-widget", () => SignatureWidget(inFieldTree: false), [PdfProblemKind.DigitallySigned]),
        new("malformed-flate", MalformedFlate, [PdfProblemKind.Unreadable]),
        new("visible-scan-text", () => SearchableScan(mode: 0), [PdfProblemKind.FontNotEmbedded]),
        new("header-space", () => Classic(ending: " \n"), [PdfProblemKind.UnsupportedHeader]),
        new("header-tab", () => Classic(ending: "\t\n"), [PdfProblemKind.UnsupportedHeader]),
        new("indented-objects", () => Classic(objectPrefix: " "), [PdfProblemKind.Unreadable]),
        new("catalog-indirect-null-aa", () => Classic(catalog: "/AA 4 0 R"), [PdfProblemKind.ForbiddenAction], Clause: "6.5.2-1"),
        new("form-indirect-null-xfa", () => Classic(catalog: "/AcroForm << /Fields [] /XFA 4 0 R >>"),
            [PdfProblemKind.DigitallySigned, PdfProblemKind.ForbiddenFormSetting]),
    ];

    public static IEnumerable<CarrierCase> All => Accepted.Concat(Rejected);

    public static TheoryData<string> AcceptedNames => new(Accepted.Select(x => x.Name));

    public static TheoryData<string> RejectedNames => new(Rejected.Select(x => x.Name));

    public static CarrierCase Get(string name) => All.Single(x => x.Name == name);

    /// <summary>One page with text in an embedded font, as most invoice generators produce.</summary>
    public static byte[] Simple() => Render(pages: 1, images: false, transparency: false);

    /// <summary>Three pages, an RGBA image (soft mask) and semi-transparent fills.</summary>
    public static byte[] PagesImagesTransparency() => Render(pages: 3, images: true, transparency: true);

    /// <summary>A carrier that is already PDF/A-3b: it has XMP metadata and an output intent.</summary>
    public static byte[] PdfA3b() => Render(pages: 1, images: false, transparency: false, pdfA: true);

    /// <summary>A PDF/A-3b report with generated XMP and its source XML associated as data.</summary>
    public static byte[] BlattkernReport()
    {
        var builder = new Blattkern.PdfDocumentBuilder();
        var font = builder.RegisterFont(ReadLatoBold());
        builder.AddPage(595, 842).DrawText(font, 14, "Work log for November 2026", x: 48, baselineY: 790);
        using var pdf = Blattkern.PdfDocument.Open(builder.Finish());
        using var activity = new MemoryStream("<activity hours=\"12\"/>"u8.ToArray(), writable: false);
        var source = new Blattkern.PdfAttachmentRequest("activity.xml", "text/xml", activity, activity.Length)
        {
            Relationship = "Data",
            ModificationTime = s_created,
        };
        using var report = new MemoryStream();
        pdf.WriteWithAttachment(source, report, new Blattkern.PdfWriteOptions
        {
            Conversion = new Blattkern.PdfA3ConversionOptions(SrgbProfile())
            {
                Metadata = new Blattkern.PdfA3Metadata { Title = "Hours & costs", Author = "Muster GmbH", CreationTime = s_created },
            },
        });
        return report.ToArray();
    }

    /// <summary>A plain carrier with a text attachment that has no /AFRelationship, as non-PDF/A writers leave it.</summary>
    public static byte[] ExistingAttachment() => CarrierPatch.Apply(Simple(), patch =>
        patch.Builder.AddEmbeddedFile("timesheet.csv", Encoding.UTF8.GetBytes("date;hours\n2026-11-30;12\n"), new EmbeddedFileOptions
        {
            MimeType = "text/csv",
            ModifiedDate = s_created,
        }));

    /// <summary>
    /// A names dictionary with named destinations and an embedded files tree of two leaf nodes under /Kids, one of
    /// whose file specifications is direct.
    /// </summary>
    public static byte[] NamesTreeWithKids() => CarrierPatch.Apply(Simple(), patch =>
    {
        var builder = patch.Builder;
        IndirectReferenceToken File(string name, string text)
        {
            var stream = builder.AddObject(new StreamToken(
                new DictionaryToken(new Dictionary<NameToken, IToken>
                {
                    [NameToken.Type] = NameToken.EmbeddedFile,
                    [NameToken.Subtype] = NameToken.Create("text/plain"),
                    [NameToken.Params] = new DictionaryToken(new Dictionary<NameToken, IToken>
                    {
                        [NameToken.ModDate] = new StringToken("D:20261201093000+01'00'"),
                    }),
                }),
                Encoding.UTF8.GetBytes(text)));
            return stream;
        }

        DictionaryToken Specification(string name, IndirectReferenceToken stream) => new(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Filespec,
            [NameToken.F] = new StringToken(name),
            [NameToken.Uf] = new StringToken(name),
            [NameToken.Ef] = new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.F] = stream }),
        });

        var first = builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Limits] = new ArrayToken([new StringToken("a-terms.txt"), new StringToken("a-terms.txt")]),
            [NameToken.Names] = new ArrayToken([new StringToken("a-terms.txt"), builder.AddObject(Specification("a-terms.txt", File("a-terms.txt", "Terms")))]),
        }));
        var second = builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Limits] = new ArrayToken([new StringToken("z-notes.txt"), new StringToken("z-notes.txt")]),
            [NameToken.Names] = new ArrayToken([new StringToken("z-notes.txt"), Specification("z-notes.txt", File("z-notes.txt", "Notes"))]),
        }));
        var tree = builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Kids] = new ArrayToken([first, second]),
        }));

        var page = new IndirectReferenceToken(patch.FirstPage());
        var destinations = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Names] = new ArrayToken([new StringToken("top"), new ArrayToken([page, NameToken.Create("Fit")])]),
        });
        var names = builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Dests] = destinations,
            [NameToken.EmbeddedFiles] = tree,
        }));
        patch.ChangeCatalog(catalog => catalog.With(NameToken.Names, names));
    });

    /// <summary>
    /// XMP metadata from another tool: Dublin Core and XMP basic properties, a PDF/A-2b identification, an extension
    /// schema with a custom property, and a stale ZUGFeRD 1.0 block in attribute form.
    /// </summary>
    public static byte[] ExistingXmp() => WithMetadata(ExistingXmpPacket);

    /// <summary>Text in Helvetica, one of the standard 14 fonts, which writers do not embed.</summary>
    public static byte[] StandardFonts()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        page.AddText("Rechnung RE-2026-1000", 18, new PdfPoint(60, 760), font);
        page.AddText("Testdokument mit erfundenen Angaben.", 10, new PdfPoint(60, 730), font);
        return builder.Build();
    }

    /// <summary>Encrypted with AES-256 and an empty user password, so that it opens without a password.</summary>
    public static byte[] Encrypted() => Encrypted(userPassword: string.Empty);

    /// <summary>Encrypted with AES-256 and the given user password.</summary>
    public static byte[] Encrypted(string userPassword) => Encrypt(Simple(), userPassword);

    internal static byte[] Encrypt(byte[] pdf, string userPassword) => Encrypt(pdf, operation =>
        operation.Encrypt(new DocumentOperation.Encryption256Bit { OwnerPassword = "owner", UserPassword = userPassword }));

    /// <summary>Encrypted so that it opens without a password, with RC4 (40 bits), AES-128 or AES-256.</summary>
    internal static byte[] EncryptWithoutPassword(byte[] pdf, int bits, bool allowCopying = true) => Encrypt(pdf, operation => bits switch
    {
        40 => operation.Encrypt(new DocumentOperation.Encryption40Bit
        {
            OwnerPassword = "owner",
            UserPassword = string.Empty,
            AllowContentExtraction = allowCopying,
        }),
        128 => operation.Encrypt(new DocumentOperation.Encryption128Bit
        {
            OwnerPassword = "owner",
            UserPassword = string.Empty,
            AllowContentExtraction = allowCopying,
        }),
        256 => operation.Encrypt(new DocumentOperation.Encryption256Bit
        {
            OwnerPassword = "owner",
            UserPassword = string.Empty,
            AllowContentExtraction = allowCopying,
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(bits)),
    });

    private static byte[] Encrypt(byte[] pdf, Func<DocumentOperation, DocumentOperation> encrypt)
    {
        var folder = Directory.CreateTempSubdirectory("raitung-carrier-");
        try
        {
            var source = Path.Combine(folder.FullName, "source.pdf");
            var target = Path.Combine(folder.FullName, "encrypted.pdf");
            File.WriteAllBytes(source, pdf);
            encrypt(DocumentOperation.LoadFile(source)).Save(target);
            return File.ReadAllBytes(target);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>A carrier that is already a hybrid invoice made by this library.</summary>
    public static byte[] AlreadyHybrid() => HybridPdf.Create(
        Simple(),
        TestInvoices.Simple(),
        new HybridPdfOptions { Timestamp = s_created });

    /// <summary>A carrier with a ZUGFeRD 1.0 attachment name in the old capitalisation.</summary>
    public static byte[] Zugferd1Attachment() => CarrierPatch.Apply(Simple(), patch =>
        patch.Builder.AddEmbeddedFile("ZUGFeRD-invoice.xml", Encoding.UTF8.GetBytes("<rsm:CrossIndustryDocument/>"), new EmbeddedFileOptions
        {
            MimeType = "text/xml",
            ModifiedDate = s_created,
        }));

    /// <summary>A metadata stream that is not XML.</summary>
    public static byte[] UnreadableXmp() => CarrierPatch.Apply(Simple(), patch =>
    {
        var metadata = patch.Builder.AddObject(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Metadata,
                [NameToken.Subtype] = NameToken.Xml,
            }),
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF"u8.ToArray()));
        patch.ChangeCatalog(catalog => catalog.With(NameToken.Metadata, metadata));
    });

    /// <summary>
    /// A certified carrier: the catalog's /Perms holds a /DocMDP signature. An appended update would alter the certified
    /// document, so the carrier is refused.
    /// </summary>
    public static byte[] Certified() => CarrierPatch.Apply(Simple(), patch =>
    {
        var signature = patch.Builder.AddObject(DictionaryToken.Empty.With(NameToken.Type, NameToken.Create("Sig")));
        patch.ChangeCatalog(catalog => catalog.With("Perms", DictionaryToken.Empty.With("DocMDP", signature)));
    });

    /// <summary>
    /// A blank one-page carrier in the linearized layout of ISO 32000-1, Annex F, as "fast web view" writers save it:
    /// the linearization dictionary and the first-page cross-reference section come first, the catalog is in the main
    /// section, and the final startxref points to the first-page section, whose /Prev points forward to the main one.
    /// Hand-written, because none of the test tools writes linearized files.
    /// </summary>
    public static byte[] Linearized()
    {
        string[] main =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> >>",
        ];

        // Fixed-width numbers keep every offset the same in the draft and the final layout.
        string Layout(long length, long mainXref)
        {
            var text = new StringBuilder("%PDF-1.7\n%\u00bf\u00f7\u00a2\u00fe\n");
            var dictionary = text.Length;
            text.Append(CultureInfo.InvariantCulture,
                $"4 0 obj\n<< /Linearized 1 /L {length:D10} /H [0 0] /O 3 /E 0 /N 1 /T {mainXref:D10} >>\nendobj\n");
            var firstXref = text.Length;
            text.Append(CultureInfo.InvariantCulture, $"xref\n4 1\n{dictionary:D10} 00000 n \ntrailer\n");
            text.Append(CultureInfo.InvariantCulture,
                $"<< /Size 5 /Root 1 0 R /Prev {mainXref:D10} /ID [<00112233445566778899AABBCCDDEEFF> <00112233445566778899AABBCCDDEEFF>] >>\nstartxref\n0\n%%EOF\n");
            var offsets = new List<long>();
            for (var i = 0; i < main.Length; i++)
            {
                offsets.Add(text.Length);
                text.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{main[i]}\nendobj\n");
            }

            text.Append("xref\n0 4\n0000000000 65535 f \n");
            foreach (var offset in offsets)
            {
                text.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
            }

            text.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size 4 >>\nstartxref\n{firstXref}\n%%EOF\n");
            return text.ToString();
        }

        var draft = Layout(0, 0);
        return Encoding.Latin1.GetBytes(Layout(draft.Length, draft.LastIndexOf("xref\n0 4\n", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A one-page carrier with a fixed binary comment. An optional prefix puts the xref offset just before
    /// each object number, as for Microsoft Print to PDF. Object 4 is an indirect null for the catalog tests.
    /// </summary>
    public static byte[] Classic(string ending = "\r\n", string objectPrefix = "", string catalog = "")
    {
        string[] objects =
        [
            $"<< /Type /Catalog /Pages 2 0 R {catalog} >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> >>",
            "null",
        ];
        return ClassicPdf(objects, ending, objectPrefix);
    }

    private static byte[] ClassicPdf(string[] objects, string ending = "\r\n", string objectPrefix = "")
    {
        var text = new StringBuilder($"%PDF-1.7{ending}%\u00e2\u00e3\u00cf\u00d3\n");
        var rows = new StringBuilder();
        for (var i = 0; i < objects.Length; i++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"{text.Length:D10} 00000 n \n");
            text.Append(CultureInfo.InvariantCulture, $"{objectPrefix}{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = text.Length;
        var size = objects.Length + 1;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {size}\n0000000000 65535 f \n").Append(rows);
        text.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>A PDF 2.0 file header, which PDF/A-3 (based on PDF 1.7) does not allow.</summary>
    public static byte[] Pdf20Header()
    {
        var bytes = Simple();
        var header = "%PDF-1."u8;
        Assert.True(bytes.AsSpan().StartsWith(header));
        "%PDF-2.0"u8.CopyTo(bytes);
        return bytes;
    }

    private static byte[] Render(int pages, bool images, bool transparency, bool pdfA = false)
    {
        var image = images ? Png.Gradient(64, 32) : null;
        var document = Document.Create(container =>
        {
            for (var number = 1; number <= pages; number++)
            {
                var pageNumber = number;
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(20, Unit.Millimetre);
                    page.DefaultTextStyle(style => style.FontSize(10));
                    page.Content().Column(column =>
                    {
                        column.Spacing(8);
                        column.Item().Text($"Rechnung RE-2026-1000 – Seite {pageNumber} von {pages}").FontSize(18).Bold();
                        column.Item().Text("Muster Software GmbH, Musterstraße 1, 10115 Berlin, USt-IdNr. DE123456789");
                        column.Item().Text("Beispiel AG, Beispielweg 2, 80331 München");
                        column.Item().Text("Beratung Softwarearchitektur, 12 Std. à 95,00 € = 1.140,00 €; Umsatzsteuer 19 %.");
                        if (image is not null)
                        {
                            column.Item().Width(160).Image(image);
                        }

                        if (transparency)
                        {
                            column.Item().Height(40).Background(Colors.Blue.Medium.WithAlpha(0.35f));
                            column.Item().Text("Halbtransparente Fläche").FontColor(Colors.Red.Darken2.WithAlpha(0.5f));
                        }

                        column.Item().Text("Testdokument mit erfundenen Angaben.").FontSize(8);
                    });
                });
            }
        });

        document = document.WithMetadata(new DocumentMetadata
        {
            Title = "Rechnung RE-2026-1000",
            Author = "Muster Software GmbH",
            Subject = "Rechnung",
            Creator = "Raitung test carriers",
            CreationDate = s_created,
            ModifiedDate = s_created,
        });

        if (pdfA)
        {
            document = document.WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_3B });
        }

        return document.GeneratePdf();
    }

    private const string ExistingXmpPacket = """
        <?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Example Toolkit 1.0">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
           <dc:format>application/pdf</dc:format>
           <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Rechnung RE-2026-1000</rdf:li></rdf:Alt></dc:title>
           <dc:creator><rdf:Seq><rdf:li>Muster Software GmbH</rdf:li></rdf:Seq></dc:creator>
          </rdf:Description>
          <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:pdf="http://ns.adobe.com/pdf/1.3/">
           <xmp:CreatorTool>Example Writer 3.1</xmp:CreatorTool>
           <xmp:CreateDate>2026-12-01T09:30:00+01:00</xmp:CreateDate>
           <xmp:ModifyDate>2026-12-01T09:30:00+01:00</xmp:ModifyDate>
           <pdf:Producer>Example Producer</pdf:Producer>
          </rdf:Description>
          <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/" pdfaid:part="2" pdfaid:conformance="B"/>
          <rdf:Description rdf:about="" xmlns:zf="urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#" zf:DocumentType="INVOICE" zf:DocumentFileName="ZUGFeRD-invoice.xml" zf:Version="1.0" zf:ConformanceLevel="BASIC"/>
          <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
           <pdfaExtension:schemas>
            <rdf:Bag>
             <rdf:li rdf:parseType="Resource">
              <pdfaSchema:schema>Example archive schema</pdfaSchema:schema>
              <pdfaSchema:namespaceURI>https://example.org/ns/archive/1.0/</pdfaSchema:namespaceURI>
              <pdfaSchema:prefix>arc</pdfaSchema:prefix>
              <pdfaSchema:property>
               <rdf:Seq>
                <rdf:li rdf:parseType="Resource">
                 <pdfaProperty:name>RetentionClass</pdfaProperty:name>
                 <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                 <pdfaProperty:category>external</pdfaProperty:category>
                 <pdfaProperty:description>The retention class of the document</pdfaProperty:description>
                </rdf:li>
               </rdf:Seq>
              </pdfaSchema:property>
             </rdf:li>
             <rdf:li rdf:parseType="Resource">
              <pdfaSchema:schema>ZUGFeRD PDFA Extension Schema</pdfaSchema:schema>
              <pdfaSchema:namespaceURI>urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
              <pdfaSchema:prefix>zf</pdfaSchema:prefix>
              <pdfaSchema:property>
               <rdf:Seq>
                <rdf:li rdf:parseType="Resource">
                 <pdfaProperty:name>DocumentFileName</pdfaProperty:name>
                 <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                 <pdfaProperty:category>external</pdfaProperty:category>
                 <pdfaProperty:description>name of the embedded XML invoice file</pdfaProperty:description>
                </rdf:li>
               </rdf:Seq>
              </pdfaSchema:property>
             </rdf:li>
            </rdf:Bag>
           </pdfaExtension:schemas>
          </rdf:Description>
          <rdf:Description rdf:about="" xmlns:arc="https://example.org/ns/archive/1.0/">
           <arc:RetentionClass>10 years</arc:RetentionClass>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """;
}
