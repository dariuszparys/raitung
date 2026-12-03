using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>The settings of one hybrid invoice, resolved from the options and the profile.</summary>
internal sealed record HybridSettings(
    string FileName,
    AttachmentRelationship Relationship,
    DateTimeOffset Timestamp,
    FacturXMetadata FacturX);

/// <summary>
/// Appends the incremental update that turns a checked carrier into a PDF/A-3b hybrid invoice: XMP metadata, an output
/// intent if needed, the invoice XML as an associated file, and the catalog entries that refer to them.
/// </summary>
internal static class HybridWriter
{
    private static readonly Lazy<byte[]> s_srgbProfile = new(LoadProfile);

    public static byte[] Write(Carrier carrier, LastSection last, byte[] xml, HybridSettings settings)
    {
        var objects = carrier.Objects;
        var update = new PdfUpdate(carrier.Bytes, carrier.Document, objects, last);
        var root = objects.Root;
        var catalog = objects.Dictionary(new IndirectReferenceToken(root))
            ?? throw new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable, "The document catalog is not a dictionary.")]);

        catalog = WithMetadata(carrier, update, catalog, settings);
        catalog = WithOutputIntent(objects, update, catalog);
        catalog = WithAttachment(objects, update, catalog, xml, settings);

        update.Replace(root, catalog);
        return update.Build();
    }

    private static DictionaryToken WithMetadata(Carrier carrier, PdfUpdate update, DictionaryToken catalog, HybridSettings settings)
    {
        var objects = carrier.Objects;
        byte[]? packet = null;
        if (objects.Resolve(catalog.Data.GetValueOrDefault("Metadata")) is StreamToken existing && objects.Decode(existing) is { } decoded)
        {
            // The pre-flight check rejects a packet that cannot be merged; only an unchecked run replaces it.
            packet = XmpPacket.Merge(decoded, settings.FacturX);
        }

        if (packet is null)
        {
            var information = carrier.Document.Information;
            var info = new DocumentInfo(
                information.Title,
                information.Author,
                information.Subject,
                information.Keywords,
                information.Creator,
                information.Producer,
                information.GetCreatedDateTimeOffset(),
                information.GetModifiedDateTimeOffset());
            packet = XmpPacket.Create(info, settings.Timestamp, settings.FacturX);
        }

        // PDF/A forbids filters on the metadata stream, so that it stays readable without a PDF parser.
        var stream = new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Metadata,
                [NameToken.Subtype] = NameToken.Xml,
            }),
            packet);

        if (catalog.Data.GetValueOrDefault("Metadata") is IndirectReferenceToken reference)
        {
            update.Replace(reference.Data, stream);
            return catalog;
        }

        return catalog.With(NameToken.Metadata, update.Add(stream));
    }

    /// <summary>
    /// Makes sure a PDF/A output intent exists. A carrier's GTS_PDFA1 intent stays; when the carrier has other intents
    /// with a profile (PDF/X, for example), the PDF/A intent uses that profile, because PDF/A requires all intents to
    /// share one; otherwise the bundled sRGB profile is added.
    /// </summary>
    private static DictionaryToken WithOutputIntent(PdfObjects objects, PdfUpdate update, DictionaryToken catalog)
    {
        var intentsToken = catalog.Data.GetValueOrDefault("OutputIntents");
        var intents = objects.Resolve(intentsToken) as ArrayToken;
        var existing = intents?.Data ?? [];

        IToken? sharedProfile = null;
        DictionaryToken? sharedIntent = null;
        foreach (var entry in existing)
        {
            var intent = objects.Dictionary(entry);
            if (intent is null)
            {
                continue;
            }

            if (objects.Name(intent, "S") == "GTS_PDFA1")
            {
                return catalog;
            }

            if (sharedProfile is null && intent.Data.TryGetValue("DestOutputProfile", out var profile))
            {
                sharedProfile = profile;
                sharedIntent = intent;
            }
        }

        DictionaryToken added;
        if (sharedProfile is not null)
        {
            var values = new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Create("OutputIntent"),
                [NameToken.S] = NameToken.Create("GTS_PDFA1"),
                [NameToken.Create("DestOutputProfile")] = sharedProfile,
            };
            foreach (var key in (string[])["OutputConditionIdentifier", "OutputCondition", "RegistryName", "Info"])
            {
                if (sharedIntent!.Data.TryGetValue(key, out var value))
                {
                    values[NameToken.Create(key)] = value;
                }
            }

            added = new DictionaryToken(values);
        }
        else
        {
            var profile = update.Add(new StreamToken(
                new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.N] = new NumericToken(3) }),
                s_srgbProfile.Value));
            added = new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Create("OutputIntent"),
                [NameToken.S] = NameToken.Create("GTS_PDFA1"),
                [NameToken.Create("OutputConditionIdentifier")] = new StringToken("sRGB IEC61966-2.1"),
                [NameToken.Create("Info")] = new StringToken("sRGB IEC61966-2.1"),
                [NameToken.Create("DestOutputProfile")] = profile,
            });
        }

        var array = new ArrayToken([.. existing, update.Add(added)]);
        if (intentsToken is IndirectReferenceToken reference && intents is not null)
        {
            update.Replace(reference.Data, array);
            return catalog;
        }

        return catalog.With("OutputIntents", array);
    }

    private static DictionaryToken WithAttachment(PdfObjects objects, PdfUpdate update, DictionaryToken catalog, byte[] xml, HybridSettings settings)
    {
        var fileName = new StringToken(settings.FileName);
        var stream = update.Add(new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.EmbeddedFile,
                [NameToken.Subtype] = NameToken.Create("text/xml"),
                [NameToken.Filter] = NameToken.FlateDecode,
                [NameToken.Params] = new DictionaryToken(new Dictionary<NameToken, IToken>
                {
                    [NameToken.Size] = new NumericToken(xml.Length),
                    [NameToken.ModDate] = new StringToken(PdfDate(settings.Timestamp)),
                    [NameToken.CheckSum] = new HexToken(Convert.ToHexString(Md5(xml)).AsSpan()),
                }),
            }),
            Compress(xml)));

        var specification = update.Add(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Filespec,
            [NameToken.F] = fileName,
            [NameToken.Uf] = fileName,
            [NameToken.Desc] = new StringToken($"Invoice XML ({settings.FacturX.ConformanceLevel})"),
            [NameToken.AfRelationship] = NameToken.Create(settings.Relationship.ToString()),
            [NameToken.Ef] = new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.F] = stream,
                [NameToken.Uf] = stream,
            }),
        }));

        // The carrier's own attachments: PDF/A-3 requires each to state its relationship and MIME type and to be
        // associated with the document. A missing /AFRelationship becomes /Unspecified, a missing MIME type
        // application/octet-stream, and the file is added to the catalog's /AF. Only metadata changes, not the files.
        var associated = Attachments.AssociatedFiles(objects, catalog);
        var fixedSpecifications = new HashSet<IndirectReference>();
        var newlyAssociated = new List<IToken>();
        void Associate(IndirectReferenceToken reference)
        {
            if (associated.Add(reference.Data))
            {
                newlyAssociated.Add(reference);
            }
        }

        var entries = new List<(IToken Key, IToken Value)>();
        var existingEntries = Attachments.NameTreeEntries(objects, catalog, out var nodes);
        foreach (var (key, value) in existingEntries)
        {
            var entry = value;
            if (objects.Dictionary(value) is { } existing && Attachments.IsEmbeddedFileSpecification(existing))
            {
                var reference = value is IndirectReferenceToken indirect
                    ? FixSpecification(objects, update, indirect, existing, fixedSpecifications)
                    : update.Add(FixedSpecification(objects, update, existing)); // shared by the tree and /AF
                Associate(reference);
                entry = reference;
            }

            entries.Add((key, entry));
        }

        foreach (var reference in Attachments.IndirectFileSpecifications(objects))
        {
            var token = new IndirectReferenceToken(reference);
            if (objects.Dictionary(token) is { } existing)
            {
                Associate(FixSpecification(objects, update, token, existing, fixedSpecifications));
            }
        }

        entries.Add((fileName, specification));
        var sorted = entries
            .OrderBy(x => Attachments.KeyBytes(x.Key), Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)))
            .SelectMany(x => (IToken[])[x.Key, x.Value])
            .ToArray();
        var tree = new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.Names] = new ArrayToken(sorted) });

        catalog = WithNameTree(objects, update, catalog, tree);

        // The carrier's intermediate and leaf nodes are no longer part of the tree. They become null objects, because
        // PDF/A validators check every file specification in the file, also one in a node nothing refers to any more.
        var root = (objects.Dictionary(catalog.Data.GetValueOrDefault("Names"))?.Data.GetValueOrDefault("EmbeddedFiles") as IndirectReferenceToken)?.Data;
        foreach (var node in nodes)
        {
            if (!node.Equals(root))
            {
                update.Replace(node, NullToken.Instance);
            }
        }

        var filesToken = catalog.Data.GetValueOrDefault("AF");
        var files = objects.Resolve(filesToken) as ArrayToken;
        var kept = (files?.Data ?? []).Select(x => x is DictionaryToken direct && Attachments.IsEmbeddedFileSpecification(direct)
            ? FixedSpecification(objects, update, direct)
            : x);
        var array = new ArrayToken([.. kept, .. newlyAssociated, specification]);
        if (filesToken is IndirectReferenceToken filesReference && files is not null)
        {
            update.Replace(filesReference.Data, array);
            return catalog;
        }

        return catalog.With(NameToken.Af, array);
    }

    private static IndirectReferenceToken FixSpecification(
        PdfObjects objects,
        PdfUpdate update,
        IndirectReferenceToken reference,
        DictionaryToken specification,
        HashSet<IndirectReference> done)
    {
        if (done.Add(reference.Data))
        {
            var fixedSpecification = FixedSpecification(objects, update, specification);
            if (!ReferenceEquals(fixedSpecification, specification))
            {
                update.Replace(reference.Data, fixedSpecification);
            }
        }

        return reference;
    }

    /// <summary>
    /// The file specification with /AFRelationship, and its embedded file streams with a MIME type; streams are
    /// replaced by copies of their encoded bytes with the added entry.
    /// </summary>
    private static DictionaryToken FixedSpecification(PdfObjects objects, PdfUpdate update, DictionaryToken specification)
    {
        var result = specification.Data.ContainsKey("AFRelationship")
            ? specification
            : specification.With(NameToken.AfRelationship, NameToken.Create(nameof(AttachmentRelationship.Unspecified)));

        foreach (var value in objects.Dictionary(specification.Data.GetValueOrDefault("EF"))?.Data.Values ?? [])
        {
            if (value is IndirectReferenceToken streamReference
                && objects.Get(streamReference.Data) is StreamToken stream
                && !stream.StreamDictionary.Data.ContainsKey("Subtype"))
            {
                update.Replace(
                    streamReference.Data,
                    new StreamToken(stream.StreamDictionary.With(NameToken.Subtype, NameToken.Create("application/octet-stream")), stream.Data));
            }
        }

        return result;
    }

    /// <summary>
    /// Writes the flattened embedded files tree. An indirect tree root or names dictionary is replaced where it is, so
    /// that other references to it stay valid; the carrier's intermediate nodes are no longer referenced.
    /// </summary>
    private static DictionaryToken WithNameTree(PdfObjects objects, PdfUpdate update, DictionaryToken catalog, DictionaryToken tree)
    {
        var namesToken = catalog.Data.GetValueOrDefault("Names");
        var names = objects.Dictionary(namesToken);
        var treeToken = names?.Data.GetValueOrDefault("EmbeddedFiles");

        if (treeToken is IndirectReferenceToken treeReference && objects.Dictionary(treeToken) is not null)
        {
            update.Replace(treeReference.Data, tree);
            return catalog;
        }

        var updatedNames = (names ?? DictionaryToken.Empty).With(NameToken.EmbeddedFiles, tree);
        if (namesToken is IndirectReferenceToken namesReference && names is not null)
        {
            update.Replace(namesReference.Data, updatedNames);
            return catalog;
        }

        return catalog.With(NameToken.Names, updatedNames);
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

#pragma warning disable CA5351 // ISO 32000-1, Table 46: the checksum of an embedded file is its MD5 digest.
    private static byte[] Md5(byte[] data) => MD5.HashData(data);
#pragma warning restore CA5351

    /// <summary>A PDF date (ISO 32000-1, 7.9.4), for example <c>D:20261203120000+01'00'</c>.</summary>
    internal static string PdfDate(DateTimeOffset value)
    {
        var offset = value.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        var magnitude = offset.Duration();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"D:{value:yyyyMMddHHmmss}{sign}{magnitude.Hours:D2}'{magnitude.Minutes:D2}'");
    }

    private static byte[] LoadProfile()
    {
        using var stream = typeof(HybridWriter).Assembly.GetManifestResourceStream("Rechnungswerk.Pdf/sRGB-v2-micro.icc")
            ?? throw new InvalidOperationException("The bundled sRGB profile is missing.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
