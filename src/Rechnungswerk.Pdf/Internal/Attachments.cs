using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>An embedded file of a document, found in the embedded files name tree, in the catalog's /AF, or both.</summary>
/// <param name="Key">The name tree key, or <see langword="null"/> when the file is only associated.</param>
/// <param name="Value">The name tree value or the /AF entry as written: a reference or a direct dictionary.</param>
/// <param name="FileSpecification">The resolved file specification dictionary.</param>
/// <param name="IsAssociated">Whether the catalog's /AF lists the file specification.</param>
internal sealed record FileEntry(IToken? Key, IToken Value, DictionaryToken FileSpecification, bool IsAssociated)
{
    public IndirectReference? Reference => Value is IndirectReferenceToken reference ? reference.Data : null;

    /// <summary>The names the file goes by: the name tree key, /UF and /F.</summary>
    public IEnumerable<string> Names
    {
        get
        {
            if (PdfObjects.Text(Key) is { } key)
            {
                yield return key;
            }

            if (FileSpecification.Data.TryGetValue("UF", out var unicode) && PdfObjects.Text(unicode) is { } uf)
            {
                yield return uf;
            }

            if (FileSpecification.Data.TryGetValue("F", out var file) && PdfObjects.Text(file) is { } f)
            {
                yield return f;
            }
        }
    }

    /// <summary>The name to show: /UF, then /F, then the key.</summary>
    public string DisplayName
        => (FileSpecification.Data.TryGetValue("UF", out var uf) ? PdfObjects.Text(uf) : null)
        ?? (FileSpecification.Data.TryGetValue("F", out var f) ? PdfObjects.Text(f) : null)
        ?? PdfObjects.Text(Key)
        ?? string.Empty;
}

/// <summary>Reads the embedded files of a document and writes the embedded files name tree.</summary>
internal static class Attachments
{
    /// <summary>
    /// The file names of the invoice XML in hybrid PDFs, in order of preference when a PDF has several: Factur-X and
    /// ZUGFeRD 2.1 and later, ZUGFeRD 2.0, ZUGFeRD 1.0 (the same name, compared without case), XRechnung.
    /// </summary>
    public static readonly string[] InvoiceFileNames = ["factur-x.xml", "zugferd-invoice.xml", "xrechnung.xml"];

    /// <summary>The position of the name in <see cref="InvoiceFileNames"/>, or -1.</summary>
    public static int InvoiceNameRank(string name)
    {
        var trimmed = name.Trim();
        for (var i = 0; i < InvoiceFileNames.Length; i++)
        {
            if (string.Equals(trimmed, InvoiceFileNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>All embedded files of the document: the name tree's entries, then files only listed in /AF.</summary>
    public static List<FileEntry> Find(PdfObjects objects)
    {
        var catalog = objects.Dictionary(new IndirectReferenceToken(objects.Root));
        var associated = AssociatedFiles(objects, catalog);
        var result = new List<FileEntry>();
        var seen = new HashSet<IndirectReference>();

        foreach (var (key, value) in NameTreeEntries(objects, catalog))
        {
            if (objects.Dictionary(value) is not { } specification)
            {
                continue;
            }

            var isAssociated = value is IndirectReferenceToken reference && associated.Contains(reference.Data);
            if (value is IndirectReferenceToken indirect)
            {
                seen.Add(indirect.Data);
            }

            result.Add(new FileEntry(key, value, specification, isAssociated));
        }

        if (catalog is not null && objects.Resolve(catalog.Data.GetValueOrDefault("AF")) is ArrayToken files)
        {
            foreach (var value in files.Data)
            {
                if (value is IndirectReferenceToken reference && !seen.Add(reference.Data))
                {
                    continue;
                }

                if (objects.Dictionary(value) is { } specification)
                {
                    result.Add(new FileEntry(Key: null, value, specification, IsAssociated: true));
                }
            }
        }

        return result;
    }

    /// <summary>The file specification references listed in the catalog's /AF.</summary>
    public static HashSet<IndirectReference> AssociatedFiles(PdfObjects objects, DictionaryToken? catalog)
    {
        var result = new HashSet<IndirectReference>();
        if (catalog is not null && objects.Resolve(catalog.Data.GetValueOrDefault("AF")) is ArrayToken files)
        {
            foreach (var value in files.Data)
            {
                if (value is IndirectReferenceToken reference)
                {
                    result.Add(reference.Data);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// The key/value pairs of the embedded files name tree, in document order. Each indirect node is visited once, so
    /// a cycle of /Kids ends.
    /// </summary>
    public static List<(IToken Key, IToken Value)> NameTreeEntries(PdfObjects objects, DictionaryToken? catalog)
        => NameTreeEntries(objects, catalog, out _);

    /// <inheritdoc cref="NameTreeEntries(PdfObjects, DictionaryToken?)"/>
    /// <param name="objects">The objects.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="nodes">The indirect nodes of the tree, its root included.</param>
    public static List<(IToken Key, IToken Value)> NameTreeEntries(PdfObjects objects, DictionaryToken? catalog, out HashSet<IndirectReference> nodes)
    {
        var entries = new List<(IToken Key, IToken Value)>();
        nodes = [];
        var names = objects.Dictionary(catalog?.Data.GetValueOrDefault("Names"));
        if (names is null || !names.Data.TryGetValue("EmbeddedFiles", out var tree))
        {
            return entries;
        }

        var visited = nodes;
        var pending = new Stack<IToken>();
        pending.Push(tree);
        while (pending.Count > 0)
        {
            var token = pending.Pop();
            if (token is IndirectReferenceToken reference && !visited.Add(reference.Data))
            {
                continue;
            }

            if (objects.Dictionary(token) is not { } node)
            {
                continue;
            }

            if (objects.Resolve(node.Data.GetValueOrDefault("Names")) is ArrayToken pairs)
            {
                for (var i = 0; i + 1 < pairs.Length; i += 2)
                {
                    if (pairs[i] is StringToken or HexToken)
                    {
                        entries.Add((pairs[i], pairs[i + 1]));
                    }
                }
            }

            if (objects.Resolve(node.Data.GetValueOrDefault("Kids")) is ArrayToken kids)
            {
                for (var i = kids.Length - 1; i >= 0; i--)
                {
                    pending.Push(kids[i]);
                }
            }
        }

        return entries;
    }

    /// <summary>Tells whether a dictionary is the file specification of an embedded file.</summary>
    public static bool IsEmbeddedFileSpecification(DictionaryToken dictionary) => dictionary.Data.ContainsKey("EF");

    /// <summary>
    /// The embedded files' specifications that are objects of their own, wherever they are referred to from (name tree,
    /// /AF, file attachment annotations) or even when nothing refers to them any more.
    /// </summary>
    public static List<IndirectReference> IndirectFileSpecifications(PdfObjects objects)
    {
        var result = new List<IndirectReference>();
        foreach (var reference in objects.Document.Structure.CrossReferenceTable.ObjectOffsets.Keys.OrderBy(x => x.ObjectNumber))
        {
            if (objects.Get(reference) is DictionaryToken dictionary && IsEmbeddedFileSpecification(dictionary))
            {
                result.Add(reference);
            }
        }

        return result;
    }

    /// <summary>
    /// The objects that hold an embedded file's specification as a direct dictionary, other than the embedded files
    /// name tree (whose entries the update rewrites) and the catalog (whose /AF it rewrites).
    /// </summary>
    public static List<IndirectReference> DirectFileSpecificationOwners(PdfObjects objects)
    {
        var catalog = objects.Dictionary(new IndirectReferenceToken(objects.Root));
        NameTreeEntries(objects, catalog, out var handled);
        handled.Add(objects.Root);
        if (catalog?.Data.GetValueOrDefault("Names") is IndirectReferenceToken names)
        {
            handled.Add(names.Data);
        }

        var result = new List<IndirectReference>();
        foreach (var reference in objects.Document.Structure.CrossReferenceTable.ObjectOffsets.Keys.OrderBy(x => x.ObjectNumber))
        {
            if (!handled.Contains(reference) && objects.Get(reference) is { } token && ContainsDirectSpecification(token, isTop: true, depth: 0))
            {
                result.Add(reference);
            }
        }

        return result;
    }

    private static bool ContainsDirectSpecification(IToken token, bool isTop, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        return token switch
        {
            DictionaryToken dictionary => (!isTop && IsEmbeddedFileSpecification(dictionary))
                || dictionary.Data.Values.Any(x => ContainsDirectSpecification(x, isTop: false, depth + 1)),
            ArrayToken array => array.Data.Any(x => ContainsDirectSpecification(x, isTop: false, depth + 1)),
            _ => false,
        };
    }

    /// <summary>The bytes of a name tree key, which keys are sorted by (ISO 32000-1, 7.9.6).</summary>
    public static byte[] KeyBytes(IToken key) => key switch
    {
        StringToken text => text.GetBytes(),
        HexToken hex => hex.Bytes.ToArray(),
        _ => [],
    };

    /// <summary>The decoded bytes of the file's embedded file stream (/EF /UF, then /EF /F).</summary>
    public static byte[]? Content(PdfObjects objects, FileEntry attachment)
    {
        var streams = objects.Dictionary(attachment.FileSpecification.Data.GetValueOrDefault("EF"));
        if (streams is null)
        {
            return null;
        }

        foreach (var key in (string[])["UF", "F"])
        {
            if (objects.Resolve(streams.Data.GetValueOrDefault(key)) is StreamToken stream)
            {
                return objects.Decode(stream);
            }
        }

        return null;
    }
}
