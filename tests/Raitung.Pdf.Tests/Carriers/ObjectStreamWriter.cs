using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>
/// Rewrites a PDF the way PDF 1.5 writers compress it: every object that is not a stream, the catalog included, goes
/// into one object stream, and a cross-reference stream replaces the table. Test tooling for the carriers whose catalog
/// sits in an object stream.
/// </summary>
internal static class ObjectStreamWriter
{
    public static byte[] Rewrite(byte[] source, bool countHeaderLineBreak = false)
    {
        using var document = PdfDocument.Open(source);
        var scanner = document.Structure.TokenScanner;
        var references = document.Structure.CrossReferenceTable.ObjectOffsets.Keys.OrderBy(x => x.ObjectNumber).ToList();

        var compressed = new List<(IndirectReference Reference, IToken Token)>();
        var direct = new List<(IndirectReference Reference, IToken Token)>();
        foreach (var reference in references)
        {
            var token = scanner.Get(reference)?.Data;
            if (token is null)
            {
                continue;
            }

            if (token is StreamToken || reference.Generation != 0)
            {
                direct.Add((reference, token));
            }
            else
            {
                compressed.Add((reference, token));
            }
        }

        using var output = new MemoryStream();
        output.Write("%PDF-1.7\n%"u8);
        output.Write([0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);

        var offsets = new Dictionary<long, (byte Type, long Field2, long Field3)>();
        foreach (var (reference, token) in direct)
        {
            offsets[reference.ObjectNumber] = (1, output.Position, reference.Generation);
            TokenWriter.Instance.WriteToken(new ObjectToken(XrefLocation.File(output.Position), reference, token), output);
        }

        var next = references.Max(x => x.ObjectNumber) + 1;
        var objectStream = new IndirectReference(next++, 0);

        using var body = new MemoryStream();
        if (countHeaderLineBreak)
        {
            // Spire.PDF counts the CRLF after /First in every member offset, including the first.
            body.Write("\r\n"u8);
        }

        var header = new StringBuilder();
        for (var i = 0; i < compressed.Count; i++)
        {
            header.Append(CultureInfo.InvariantCulture, $"{compressed[i].Reference.ObjectNumber} {body.Position} ");
            TokenWriter.Instance.WriteToken(compressed[i].Token, body);
            body.WriteByte((byte)'\n');
            offsets[compressed[i].Reference.ObjectNumber] = (2, objectStream.ObjectNumber, i);
        }

        var headerBytes = Encoding.ASCII.GetBytes(header.ToString());
        var data = headerBytes.Concat(body.ToArray()).ToArray();
        var stream = new StreamToken(
            new DictionaryToken(new Dictionary<NameToken, IToken>
            {
                [NameToken.Type] = NameToken.Create("ObjStm"),
                [NameToken.N] = new NumericToken(compressed.Count),
                [NameToken.First] = new NumericToken(headerBytes.Length),
            }),
            data);
        offsets[objectStream.ObjectNumber] = (1, output.Position, 0);
        TokenWriter.Instance.WriteToken(new ObjectToken(XrefLocation.File(output.Position), objectStream, stream), output);

        var xref = new IndirectReference(next, 0);
        var xrefOffset = output.Position;
        offsets[xref.ObjectNumber] = (1, xrefOffset, 0);
        offsets[0] = (0, 0, 65535);

        var size = xref.ObjectNumber + 1;
        var width2 = 4;
        var width3 = 2;
        var rows = new byte[size * (1 + width2 + width3)];
        for (long number = 0; number < size; number++)
        {
            var row = (int)number * (1 + width2 + width3);
            var (type, field2, field3) = offsets.TryGetValue(number, out var entry) ? entry : ((byte)0, 0L, 0L);
            rows[row] = type;
            for (var b = 0; b < width2; b++)
            {
                rows[row + 1 + b] = (byte)(field2 >> (8 * (width2 - 1 - b)));
            }

            for (var b = 0; b < width3; b++)
            {
                rows[row + 1 + width2 + b] = (byte)(field3 >> (8 * (width3 - 1 - b)));
            }
        }

        var trailer = new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Xref,
            [NameToken.Size] = new NumericToken(size),
            [NameToken.W] = new ArrayToken([new NumericToken(1), new NumericToken(width2), new NumericToken(width3)]),
            [NameToken.Root] = new IndirectReferenceToken(document.Structure.Trailer.Root),
            [NameToken.Id] = new ArrayToken([new HexToken("0123456789ABCDEF0123456789ABCDEF".AsSpan()), new HexToken("0123456789ABCDEF0123456789ABCDEF".AsSpan())]),
        };
        if (document.Structure.Trailer.Info is { } info)
        {
            trailer[NameToken.Info] = info;
        }

        TokenWriter.Instance.WriteToken(new ObjectToken(XrefLocation.File(xrefOffset), xref, new StreamToken(new DictionaryToken(trailer), rows)), output);
        output.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"startxref\n{xrefOffset}\n%%EOF\n")));
        return output.ToArray();
    }
}
