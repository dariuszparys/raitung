using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>
/// Reads the objects of a document as raw tokens, with the objects an update replaces or adds taking precedence.
/// Objects that cannot be read are treated as missing, which is the null object (ISO 32000-1, 7.3.10).
/// </summary>
internal sealed class PdfObjects(PdfDocument document)
{
    private readonly Dictionary<IndirectReference, IToken> _overrides = [];

    public PdfDocument Document { get; } = document;

    public IndirectReference Root => Document.Structure.Trailer.Root;

    public void Override(IndirectReference reference, IToken token) => _overrides[reference] = token;

    /// <summary>The object a reference points to, or <see langword="null"/>.</summary>
    public IToken? Get(IndirectReference reference)
    {
        if (_overrides.TryGetValue(reference, out var token))
        {
            return token;
        }

        // The catalog as the document parsed it; after a search of a damaged file the scanner may return an older one.
        if (reference.Equals(Root))
        {
            return Document.Structure.Catalog.CatalogDictionary;
        }

        try
        {
            return Document.Structure.TokenScanner.Get(reference)?.Data;
        }
#pragma warning disable CA1031 // A damaged object is treated as missing, whatever the parser throws for it.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>Follows indirect references until a direct object; a cycle or a missing object gives null.</summary>
    public IToken? Resolve(IToken? token)
    {
        HashSet<IndirectReference>? visited = null;
        while (token is IndirectReferenceToken reference)
        {
            visited ??= [];
            if (!visited.Add(reference.Data))
            {
                return null;
            }

            token = Get(reference.Data);
        }

        return token is NullToken ? null : token;
    }

    public DictionaryToken? Dictionary(IToken? token) => Resolve(token) switch
    {
        DictionaryToken dictionary => dictionary,
        StreamToken stream => stream.StreamDictionary,
        _ => null,
    };

    public T? Get<T>(DictionaryToken? dictionary, string key)
        where T : class, IToken
        => dictionary is not null && dictionary.Data.TryGetValue(key, out var value) ? Resolve(value) as T : null;

    public string? Name(DictionaryToken? dictionary, string key) => Get<NameToken>(dictionary, key)?.Data;

    /// <summary>Decodes a stream; <see langword="null"/> when its filters fail or are not supported.</summary>
    public byte[]? Decode(StreamToken stream)
    {
        try
        {
            return stream.Decode(Document.Structure.FilterProvider, Document.Structure.TokenScanner).ToArray();
        }
#pragma warning disable CA1031 // Filters throw various exceptions for damaged data.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>The text of a string or hex string object.</summary>
    public static string? Text(IToken? token) => token switch
    {
        StringToken text => text.Data,
        HexToken hex => hex.Data,
        _ => null,
    };
}
