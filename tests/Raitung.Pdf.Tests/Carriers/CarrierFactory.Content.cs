using System.Text;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>Carriers whose content is changed by a patch: colours, images, annotations, actions, metadata.</summary>
internal static partial class CarrierFactory
{
    /// <summary>A one-page PDF with 130,000 grayscale operators, exceeding the default parser limit.</summary>
    public static byte[] ManyGrayOperators() => CarrierPatch.Apply(Simple(), patch =>
        patch.AppendToFirstPage(string.Concat(Enumerable.Repeat("0 g\n", 130_000))));

    /// <summary>A rectangle filled in DeviceCMYK, which an sRGB output intent does not cover.</summary>
    public static byte[] CmykContent() => CarrierPatch.Apply(Simple(), patch =>
        patch.AppendToFirstPage("0.1 0.6 0.9 0 k 60 60 120 40 re f\n"));

    /// <summary>A rectangle filled in DeviceGray, which any output intent covers.</summary>
    public static byte[] GrayContent() => CarrierPatch.Apply(Simple(), patch =>
        patch.AppendToFirstPage("0.4 g 60 60 120 40 re f\n"));

    /// <summary>An image XObject in DeviceCMYK.</summary>
    public static byte[] CmykImage() => WithImage(NameToken.Create("DeviceCMYK"), components: 4, interpolate: false);

    /// <summary>An image XObject with /Interpolate true, which PDF/A forbids.</summary>
    public static byte[] InterpolatedImage() => WithImage(NameToken.Create("DeviceRGB"), components: 3, interpolate: true);

    /// <summary>XMP with a property in a namespace no extension schema describes.</summary>
    public static byte[] XmpUndefinedProperty() => WithMetadata("""
        <?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:acme="https://example.org/ns/acme/">
           <dc:format>application/pdf</dc:format>
           <acme:Department>Billing</acme:Department>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """);

    /// <summary>An attachment whose embedded file stream has no MIME type (/Subtype).</summary>
    public static byte[] AttachmentWithoutMimeType() => CarrierPatch.Apply(Simple(), patch =>
    {
        var stream = patch.Builder.AddObject(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.Type] = NameToken.EmbeddedFile }),
            "Notes"u8.ToArray()));
        var specification = patch.Builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Filespec,
            [NameToken.F] = new StringToken("notes.txt"),
            [NameToken.Uf] = new StringToken("notes.txt"),
            [NameToken.Ef] = new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.F] = stream }),
        }));
        var tree = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Names] = new ArrayToken([new StringToken("notes.txt"), specification]),
        });
        patch.ChangeCatalog(catalog => catalog.With(
            NameToken.Names,
            new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.EmbeddedFiles] = tree })));
    });

    /// <summary>A PDF/X output intent with an sRGB profile, but no PDF/A one.</summary>
    public static byte[] PdfXOutputIntent() => CarrierPatch.Apply(Simple(), patch =>
    {
        var profile = patch.Builder.AddObject(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.N] = new NumericToken(3) }),
            SrgbProfile()));
        var intent = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Create("OutputIntent"),
            [NameToken.S] = NameToken.Create("GTS_PDFX"),
            [NameToken.Create("OutputConditionIdentifier")] = new StringToken("sRGB IEC61966-2.1"),
            [NameToken.Create("DestOutputProfile")] = profile,
        });
        patch.ChangeCatalog(catalog => catalog.With("OutputIntents", new ArrayToken([intent])));
    });

    /// <summary>A JavaScript action run when the document opens, which PDF/A forbids.</summary>
    public static byte[] JavaScriptOpenAction() => CarrierPatch.Apply(Simple(), patch =>
        patch.ChangeCatalog(catalog => catalog.With("OpenAction", new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.S] = NameToken.Create("JavaScript"),
            [NameToken.Create("JS")] = new StringToken("app.alert('invoice');"),
        }))));

    /// <summary>A catalog open action pointing to a separate Launch action dictionary.</summary>
    public static byte[] LaunchOpenAction() => CarrierPatch.Apply(Simple(), patch =>
    {
        var action = patch.Builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.S] = NameToken.Create("Launch"),
            [NameToken.F] = new StringToken("notes.txt"),
        }));
        patch.ChangeCatalog(catalog => catalog.With("OpenAction", action));
    });

    /// <summary>The opening navigation chains to a permitted URI shared with a link, and to a forbidden Launch.</summary>
    public static byte[] ChainedOpenAction() => CarrierPatch.Apply(LinkWithPrintFlag(), patch =>
    {
        var page = (DictionaryToken)patch.Get(patch.FirstPage())!;
        var link = ((IndirectReferenceToken)((ArrayToken)page.Data["Annots"])[0]).Data;
        var annotation = (DictionaryToken)patch.Get(link)!;
        var shared = patch.Builder.AddObject(annotation.Data["A"]);
        patch.Builder.ReplaceObject(link, annotation.With("A", shared));

        var launch = patch.Builder.AddObject(DictionaryToken.Empty.With("S", NameToken.Create("Launch"))
            .With("F", new StringToken("notes.txt")));
        var navigation = DictionaryToken.Empty.With("S", NameToken.Create("Named")).With("N", NameToken.Create("FirstPage"))
            .With("Next", new ArrayToken([shared, launch]));
        patch.ChangeCatalog(catalog => catalog.With("OpenAction", navigation));
    });

    /// <summary>An empty signature widget. Without a matching field entry its signature status is ambiguous.</summary>
    public static byte[] SignatureWidget(bool inFieldTree) => CarrierPatch.Apply(Simple(), patch =>
    {
        var zero = new NumericToken(0);
        var widget = patch.Builder.AddObject(DictionaryToken.Empty.With("Type", NameToken.Annot)
            .With("Subtype", NameToken.Create("Widget")).With("FT", NameToken.Create("Sig"))
            .With("F", new NumericToken(4)).With("Rect", new ArrayToken([zero, zero, zero, zero])));
        var page = patch.FirstPage();
        patch.Builder.ReplaceObject(page, ((DictionaryToken)patch.Get(page)!).With("Annots", new ArrayToken([widget])));
        var fields = inFieldTree ? new ArrayToken([widget]) : new ArrayToken([]);
        patch.ChangeCatalog(catalog => catalog.With("AcroForm", DictionaryToken.Empty.With("Fields", fields)));
    });

    /// <summary>The zlib header requests a preset dictionary, which PDF FlateDecode cannot supply.</summary>
    public static byte[] PresetDictionaryData() => [0x78, 0x20, 0, 0, 0, 1, 0x03, 0];

    public static byte[] MalformedFlate() => CarrierPatch.Apply(Simple(), patch =>
    {
        var page = patch.FirstPage();
        var header = DictionaryToken.Empty.With("Filter", NameToken.Create("FlateDecode"));
        var stream = patch.Builder.AddObject(new StreamToken(header, PresetDictionaryData()));
        patch.Builder.ReplaceObject(page, ((DictionaryToken)patch.Get(page)!).With("Contents", stream));
    });

    /// <summary>A page with an additional /O action. The navigation action itself is allowed in PDF/A-3.</summary>
    public static byte[] PageAdditionalAction() => CarrierPatch.Apply(InvoiceCarrier.Render(TestInvoices.Simple(), CarrierStyle.German), patch =>
    {
        var action = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.S] = NameToken.Create("Named"),
            [NameToken.N] = NameToken.Create("NextPage"),
        });
        var additional = DictionaryToken.Empty.With("O", action);
        var page = patch.FirstPage();
        patch.Builder.ReplaceObject(page, ((DictionaryToken)patch.Get(page)!).With("AA", additional));
    });

    /// <summary>A page that draws a Form through an XObject resource named AA, with FT as a second name for the Form.</summary>
    public static byte[] ActionLikeResourceNames() => CarrierPatch.Apply(PageAdditionalAction(), patch =>
    {
        var box = new ArrayToken([new NumericToken(0), new NumericToken(0), new NumericToken(80), new NumericToken(80)]);
        var form = patch.Builder.AddObject(new StreamToken(DictionaryToken.Empty.With("Type", NameToken.Xobject)
            .With("Subtype", NameToken.Create("Form")).With("BBox", box).With("Resources", DictionaryToken.Empty),
            "0 g 0 0 80 80 re f\n"u8.ToArray()));
        patch.AppendToFirstPage("q 1 0 0 1 30 30 cm /AA Do Q\n", resources =>
        {
            var xobjects = patch.ResourceDictionary(resources, "XObject");
            return resources.With("XObject", patch.Builder.AddObject(xobjects.With("FT", form).With("AA", form)));
        });
    });

    /// <summary>A link annotation without /F, as many writers leave it.</summary>
    public static byte[] LinkWithoutFlags() => WithLink(flags: null);

    /// <summary>A link annotation with the print flag, as PDF/A requires.</summary>
    public static byte[] LinkWithPrintFlag() => WithLink(flags: 4);

    /// <summary>A content stream compressed with LZW, which PDF/A forbids.</summary>
    public static byte[] LzwStream() => CarrierPatch.Apply(Simple(), patch =>
    {
        var page = patch.FirstPage();
        var dictionary = (DictionaryToken)patch.Get(page)!;
        var stream = patch.Builder.AddObject(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.Filter] = NameToken.Create("LZWDecode") }),
            Lzw.Encode("0.5 g 60 60 120 40 re f\n"u8.ToArray())));
        var contents = dictionary.Data["Contents"] switch
        {
            ArrayToken array => new ArrayToken([.. array.Data, stream]),
            var single => new ArrayToken([single, stream]),
        };
        patch.Builder.ReplaceObject(page, dictionary.With("Contents", contents));
    });

    /// <summary>A graphics state with a blend mode that is not one of the standard ones.</summary>
    public static byte[] UnknownBlendMode() => CarrierPatch.Apply(Simple(), patch =>
        patch.AppendToFirstPage("/RwBlend gs 0.5 g 60 60 120 40 re f\n", resources => AddResource(
            resources,
            "ExtGState",
            "RwBlend",
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.ExtGState,
                [NameToken.Create("BM")] = NameToken.Create("Dissolve"),
            }))));

    private static byte[] WithImage(NameToken colourSpace, int components, bool interpolate) => CarrierPatch.Apply(Simple(), patch =>
    {
        var values = new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Xobject,
            [NameToken.Subtype] = NameToken.Image,
            [NameToken.Width] = new NumericToken(2),
            [NameToken.Height] = new NumericToken(2),
            [NameToken.ColorSpace] = colourSpace,
            [NameToken.BitsPerComponent] = new NumericToken(8),
        };
        if (interpolate)
        {
            values[NameToken.Interpolate] = BooleanToken.True;
        }

        var pixels = Enumerable.Range(0, 4 * components).Select(x => (byte)(x * 17)).ToArray();
        var image = patch.Builder.AddObject(new StreamToken(new DictionaryToken(values), pixels));
        patch.AppendToFirstPage("q 80 0 0 80 60 60 cm /RwImage Do Q\n", resources => AddResource(resources, "XObject", "RwImage", image));
    });

    private static byte[] WithMetadata(string packet) => CarrierPatch.Apply(Simple(), patch =>
    {
        var metadata = patch.Builder.AddObject(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Metadata,
                [NameToken.Subtype] = NameToken.Xml,
            }),
            Encoding.UTF8.GetBytes(packet)));
        patch.ChangeCatalog(catalog => catalog.With(NameToken.Metadata, metadata));
    });

    private static byte[] WithLink(int? flags) => CarrierPatch.Apply(Simple(), patch =>
    {
        var values = new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Annot,
            [NameToken.Subtype] = NameToken.Link,
            [NameToken.Rect] = new ArrayToken([new NumericToken(60), new NumericToken(700), new NumericToken(200), new NumericToken(720)]),
            [NameToken.Border] = new ArrayToken([new NumericToken(0), new NumericToken(0), new NumericToken(0)]),
            [NameToken.A] = new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.S] = NameToken.Create("URI"),
                [NameToken.Create("URI")] = new StringToken("https://example.org/invoice"),
            }),
        };
        if (flags is { } value)
        {
            values[NameToken.F] = new NumericToken(value);
        }

        var annotation = patch.Builder.AddObject(new DictionaryToken(values));
        var page = patch.FirstPage();
        var dictionary = (DictionaryToken)patch.Get(page)!;
        patch.Builder.ReplaceObject(page, dictionary.With("Annots", new ArrayToken([annotation])));
    });

    private static DictionaryToken AddResource(DictionaryToken resources, string category, string name, IToken value)
    {
        var entries = resources.Data.TryGetValue(category, out var existing) && existing is DictionaryToken dictionary
            ? dictionary
            : DictionaryToken.Empty;
        return resources.With(category, entries.With(name, value));
    }

    private static byte[] SrgbProfile()
    {
        using var stream = typeof(HybridPdf).Assembly.GetManifestResourceStream("Raitung.Pdf/sRGB-v2-micro.icc")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
