using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>
/// Changes a carrier by an incremental update written with PdfPig, to give it a property under test: an attachment,
/// XMP metadata, extra page content, a catalog entry. Test tooling only.
/// </summary>
internal sealed class CarrierPatch : IDisposable
{
    private readonly PdfDocument _document;

    private CarrierPatch(byte[] pdf)
    {
        _document = PdfDocument.Open(pdf);
        Builder = new PdfIncrementalUpdateBuilder(_document);
    }

    public PdfIncrementalUpdateBuilder Builder { get; }

    public IndirectReference Root => _document.Structure.Trailer.Root;

    public DictionaryToken Catalog => _document.Structure.Catalog.CatalogDictionary;

    public static byte[] Apply(byte[] pdf, Action<CarrierPatch> change)
    {
        using var patch = new CarrierPatch(pdf);
        change(patch);
        return patch.Builder.Build();
    }

    public IToken? Get(IndirectReference reference) => _document.Structure.TokenScanner.Get(reference)?.Data;

    public DictionaryToken ResourceDictionary(DictionaryToken resources, string category) =>
        resources.Data.GetValueOrDefault(category) switch
        {
            IndirectReferenceToken r => (DictionaryToken)Get(r.Data)!,
            DictionaryToken d => d,
            _ => DictionaryToken.Empty,
        };

    /// <summary>The reference of the first page.</summary>
    public IndirectReference FirstPage()
    {
        IToken? node = Catalog.Data["Pages"];
        while (true)
        {
            var reference = ((IndirectReferenceToken)node).Data;
            var dictionary = (DictionaryToken)Get(reference)!;
            if (dictionary.Data.TryGetValue("Kids", out var kids))
            {
                var array = kids is IndirectReferenceToken kidsReference ? (ArrayToken)Get(kidsReference.Data)! : (ArrayToken)kids;
                node = array[0];
                continue;
            }

            return reference;
        }
    }

    /// <summary>Move the first page's geometry, and optionally its resources, to the parent through null entries.</summary>
    public void InheritPageProperties(bool indirect, int rotation = 0, bool clip = false, bool inheritResources = false)
    {
        var leaf = FirstPage();
        var page = (DictionaryToken)Get(leaf)!;
        var parent = ((IndirectReferenceToken)page.Data["Parent"]).Data;
        var pages = (DictionaryToken)Get(parent)!;
        IToken value = indirect ? Builder.AddObject(NullToken.Instance) : NullToken.Instance;
        var crop = clip
            ? new ArrayToken([new NumericToken(0), new NumericToken(0), new NumericToken(1), new NumericToken(1)])
            : page.Data["MediaBox"];
        pages = pages.With("MediaBox", page.Data["MediaBox"]).With("CropBox", crop).With("Rotate", new NumericToken(rotation));
        page = page.With("MediaBox", value).With("CropBox", value).With("Rotate", value);
        if (inheritResources)
        {
            pages = pages.With("Resources", page.Data["Resources"]);
            page = page.With("Resources", value);
        }

        Builder.ReplaceObject(parent, pages);
        Builder.ReplaceObject(leaf, page);
    }

    /// <summary>The references of every object in the file's cross-reference table.</summary>
    public IEnumerable<IndirectReference> Objects() => _document.Structure.CrossReferenceTable.ObjectOffsets.Keys;

    /// <summary>The references of every page, in order.</summary>
    public IEnumerable<IndirectReference> Pages()
    {
        var pending = new Stack<IToken>([Catalog.Data["Pages"]]);
        while (pending.Count > 0)
        {
            var reference = ((IndirectReferenceToken)pending.Pop()).Data;
            var dictionary = (DictionaryToken)Get(reference)!;
            if (dictionary.Data.TryGetValue("Kids", out var kids))
            {
                var array = kids is IndirectReferenceToken kidsReference ? (ArrayToken)Get(kidsReference.Data)! : (ArrayToken)kids;
                foreach (var kid in array.Data.Reverse())
                {
                    pending.Push(kid);
                }

                continue;
            }

            yield return reference;
        }
    }

    /// <summary>
    /// Puts a content stream in front of the content of every page. Unlike <see cref="AppendToFirstPage"/>, it does not
    /// isolate the new stream: its graphics and text state carry over into the page's own content.
    /// </summary>
    public void PrependToPages(string content)
    {
        var stream = Builder.AddObject(new StreamToken(DictionaryToken.Empty, Encoding.ASCII.GetBytes(content)));
        foreach (var pageReference in Pages().ToList())
        {
            var page = (DictionaryToken)Get(pageReference)!;
            var contents = page.Data["Contents"] switch
            {
                ArrayToken array => new ArrayToken([stream, .. array.Data]),
                var single => new ArrayToken([stream, single]),
            };
            Builder.ReplaceObject(pageReference, page.With("Contents", contents));
        }
    }

    /// <summary>Appends a content stream to the first page, with extra resources merged into the page's own.</summary>
    public void AppendToFirstPage(string content, Func<DictionaryToken, DictionaryToken>? resources = null) =>
        AppendToPage(FirstPage(), content, resources);

    public void AppendToPage(IndirectReference pageReference, string content, Func<DictionaryToken, DictionaryToken>? resources)
    {
        var page = (DictionaryToken)Get(pageReference)!;
        var stream = Builder.AddObject(new StreamToken(DictionaryToken.Empty, Encoding.ASCII.GetBytes(content)));

        var contents = page.Data["Contents"] switch
        {
            ArrayToken array => new ArrayToken([.. array.Data, stream]),
            var single => new ArrayToken([single, stream]),
        };

        // A save/restore pair around the old content keeps its graphics state from leaking into the new stream.
        var save = Builder.AddObject(new StreamToken(DictionaryToken.Empty, "q\n"u8.ToArray()));
        var restore = Builder.AddObject(new StreamToken(DictionaryToken.Empty, "Q\n"u8.ToArray()));
        contents = new ArrayToken([save, .. contents.Data.Take(contents.Length - 1), restore, stream]);

        var updated = page.With("Contents", contents);
        if (resources is not null)
        {
            var current = page.Data.TryGetValue("Resources", out var token)
                ? token is IndirectReferenceToken r ? (DictionaryToken)Get(r.Data)! : (DictionaryToken)token
                : DictionaryToken.Empty;
            updated = updated.With("Resources", resources(current));
        }

        Builder.ReplaceObject(pageReference, updated);
    }

    /// <summary>Adds XMP with direct names or with references to the catalog and metadata type names.</summary>
    public DictionaryToken WithMetadata(DictionaryToken catalog, string packet, bool indirectNames)
    {
        IToken Name(NameToken name) => indirectNames ? Builder.AddObject(name) : name;

        var header = DictionaryToken.Empty.With(NameToken.Type, Name(NameToken.Metadata))
            .With(NameToken.Subtype, Name(NameToken.Xml));
        var metadata = Builder.AddObject(new StreamToken(header, Encoding.UTF8.GetBytes(packet)));
        var updated = catalog.With(NameToken.Metadata, metadata);
        return indirectNames ? updated.With(NameToken.Type, Name(NameToken.Catalog)) : updated;
    }

    /// <summary>Replaces the catalog with a changed copy.</summary>
    public void ChangeCatalog(Func<DictionaryToken, DictionaryToken> change) => Builder.ReplaceObject(Root, change(Catalog));

    public void Dispose() => _document.Dispose();
}
