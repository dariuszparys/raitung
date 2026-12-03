using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Rechnungswerk.Pdf.Internal;

/// <summary>
/// An incremental update (ISO 32000-1, 7.5.6): new and replaced objects, a cross-reference section of the same kind as
/// the carrier's last one, and a trailer whose file identifier is derived from the inputs. The carrier's bytes are
/// copied unchanged.
/// </summary>
/// <remarks>
/// PdfPig serialises the objects; the cross-reference section and the trailer are written here, so that the file
/// identifier is under our control and the output is reproducible.
/// </remarks>
internal sealed class PdfUpdate
{
    private static readonly HashSet<string> s_streamOnlyKeys =
    [
        "Type", "Size", "Index", "Prev", "W", "Length", "Filter", "DecodeParms", "F", "FFilter", "FDecodeParms", "DL",
        "XRefStm",
    ];

    private readonly byte[] _original;
    private readonly PdfObjects _objects;
    private readonly LastSection _last;
    private readonly Dictionary<IndirectReference, IToken> _written = [];
    private long _nextNumber;

    public PdfUpdate(byte[] original, PdfDocument document, PdfObjects objects, LastSection last)
    {
        _original = original;
        _objects = objects;
        _last = last;

        var highest = document.Structure.CrossReferenceTable.ObjectOffsets.Keys.Select(x => x.ObjectNumber).DefaultIfEmpty(0).Max();
        var size = last.Dictionary.Data.GetValueOrDefault("Size") is NumericToken sizeToken ? sizeToken.Long : 0;

        // As PDFBox and PdfPig do: some files declare a size that is too small, so both are taken into account.
        _nextNumber = Math.Max(Math.Max(size, document.Structure.Trailer.Size), highest + 1);
    }

    /// <summary>Adds a new object and returns a reference to it.</summary>
    public IndirectReferenceToken Add(IToken token)
    {
        var reference = new IndirectReference(_nextNumber++, 0);
        _written[reference] = token;
        _objects.Override(reference, token);
        return new IndirectReferenceToken(reference);
    }

    /// <summary>Replaces an object of the carrier; it keeps its number and generation.</summary>
    public void Replace(IndirectReference reference, IToken token)
    {
        _written[reference] = token;
        _objects.Override(reference, token);
    }

    /// <summary>Writes the carrier followed by the update.</summary>
    public byte[] Build()
    {
        using var body = new MemoryStream();

        // The carrier may not end with a line break after %%EOF.
        var last = _original.Length > 0 ? _original[^1] : (byte)'\n';
        if (last is not (byte)'\n' and not (byte)'\r')
        {
            body.WriteByte((byte)'\n');
        }

        var offsets = new SortedDictionary<long, (IndirectReference Reference, long Offset)>();
        foreach (var (reference, token) in _written.OrderBy(x => x.Key.ObjectNumber))
        {
            var offset = _original.Length + body.Position;
            offsets[reference.ObjectNumber] = (reference, offset);
            TokenWriter.Instance.WriteToken(new ObjectToken(XrefLocation.File(offset), reference, token), body);
        }

        var identifier = CreateIdentifier(body);

        if (_last.IsStream)
        {
            WriteCrossReferenceStream(body, offsets, identifier);
        }
        else
        {
            WriteCrossReferenceTable(body, offsets, identifier);
        }

        var output = new byte[_original.Length + body.Length];
        _original.CopyTo(output, 0);
        body.Position = 0;
        body.ReadExactly(output, _original.Length, (int)body.Length);
        return output;
    }

    /// <summary>
    /// The file identifier: the carrier's first half stays (it identifies the original document), the second half is a
    /// hash of the carrier and the update's objects, so every input and option that changes the output changes it.
    /// </summary>
    private ArrayToken CreateIdentifier(MemoryStream body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(_original);
        hash.AppendData(body.GetBuffer(), 0, (int)body.Length);
        var digest = hash.GetHashAndReset();
        var second = new HexToken(Convert.ToHexString(digest, 0, 16).AsSpan());

        IToken first = second;
        if (_last.Dictionary.Data.GetValueOrDefault("ID") is ArrayToken previous && previous.Length == 2 && previous[0] is HexToken or StringToken)
        {
            first = previous[0];
        }

        return new ArrayToken([first, second]);
    }

    private Dictionary<NameToken, IToken> CreateTrailer(long size, ArrayToken identifier)
    {
        var trailer = new Dictionary<NameToken, IToken>();
        foreach (var (key, value) in _last.Dictionary.Data)
        {
            // An update's trailer repeats the previous one except Prev (ISO 32000-1, 7.5.6). A cross-reference stream
            // dictionary also describes the stream itself; only its trailer entries are taken over.
            var keep = _last.IsStream ? !s_streamOnlyKeys.Contains(key) : key is not ("Prev" or "XRefStm");
            if (keep)
            {
                trailer[NameToken.Create(key)] = value;
            }
        }

        trailer[NameToken.Size] = new NumericToken(size);
        trailer[NameToken.Prev] = new NumericToken(_last.Offset);
        trailer[NameToken.Id] = identifier;
        return trailer;
    }

    private void WriteCrossReferenceTable(
        MemoryStream body,
        SortedDictionary<long, (IndirectReference Reference, long Offset)> offsets,
        ArrayToken identifier)
    {
        var start = _original.Length + body.Position;
        var text = new StringBuilder();
        text.Append("xref\n");

        // The free-list head (object 0) and then one subsection per run of consecutive object numbers.
        var entries = new List<(long Number, string Entry)> { (0, "0000000000 65535 f \n") };
        foreach (var (number, (reference, offset)) in offsets)
        {
            entries.Add((number, string.Create(
                CultureInfo.InvariantCulture,
                $"{offset:D10} {reference.Generation:D5} n \n")));
        }

        for (var i = 0; i < entries.Count;)
        {
            var end = i + 1;
            while (end < entries.Count && entries[end].Number == entries[end - 1].Number + 1)
            {
                end++;
            }

            text.Append(CultureInfo.InvariantCulture, $"{entries[i].Number} {end - i}\n");
            for (var j = i; j < end; j++)
            {
                text.Append(entries[j].Entry);
            }

            i = end;
        }

        text.Append("trailer\n");
        body.Write(Encoding.ASCII.GetBytes(text.ToString()));

        var size = Math.Max(_nextNumber, offsets.Count > 0 ? offsets.Keys.Max() + 1 : 0);
        TokenWriter.Instance.WriteToken(new DictionaryToken(CreateTrailer(size, identifier)), body);
        body.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\nstartxref\n{start}\n%%EOF\n")));
    }

    private void WriteCrossReferenceStream(
        MemoryStream body,
        SortedDictionary<long, (IndirectReference Reference, long Offset)> offsets,
        ArrayToken identifier)
    {
        var self = new IndirectReference(Math.Max(_nextNumber, offsets.Count > 0 ? offsets.Keys.Max() + 1 : 0), 0);
        var start = _original.Length + body.Position;

        var entries = new List<(long Number, byte Type, long Field2, long Field3)> { (0, 0, 0, 65535) };
        entries.AddRange(offsets.Values.Select(x => (x.Reference.ObjectNumber, (byte)1, x.Offset, (long)x.Reference.Generation)));
        entries.Add((self.ObjectNumber, 1, start, 0));

        var widths = new[] { 1, ByteCount(entries.Max(x => x.Field2)), ByteCount(entries.Max(x => x.Field3)) };
        var data = new byte[entries.Count * widths.Sum()];
        var position = 0;
        foreach (var entry in entries)
        {
            data[position++] = entry.Type;
            position = WriteBigEndian(entry.Field2, widths[1], data, position);
            position = WriteBigEndian(entry.Field3, widths[2], data, position);
        }

        var index = new List<IToken>();
        for (var i = 0; i < entries.Count;)
        {
            var end = i + 1;
            while (end < entries.Count && entries[end].Number == entries[end - 1].Number + 1)
            {
                end++;
            }

            index.Add(new NumericToken(entries[i].Number));
            index.Add(new NumericToken(end - i));
            i = end;
        }

        // Unfiltered: the section is small, and no compressor's output has to stay stable across runtimes.
        var dictionary = CreateTrailer(self.ObjectNumber + 1, identifier);
        dictionary[NameToken.Type] = NameToken.Xref;
        dictionary[NameToken.Index] = new ArrayToken(index);
        dictionary[NameToken.W] = new ArrayToken(widths.Select(x => (IToken)new NumericToken(x)).ToArray());

        var stream = new StreamToken(new DictionaryToken(dictionary), data);
        TokenWriter.Instance.WriteToken(new ObjectToken(XrefLocation.File(start), self, stream), body);
        body.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"startxref\n{start}\n%%EOF\n")));
    }

    private static int ByteCount(long value)
    {
        var count = 1;
        while ((value >>= 8) > 0)
        {
            count++;
        }

        return count;
    }

    private static int WriteBigEndian(long value, int width, byte[] data, int position)
    {
        for (var i = width - 1; i >= 0; i--)
        {
            data[position++] = (byte)(value >> (8 * i));
        }

        return position;
    }
}
