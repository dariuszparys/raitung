using System.Security.Cryptography;
using System.Text;

namespace PdfSpike;

/// <summary>
/// Makes the trailer /ID of the appended update reproducible.
///
/// PdfPig's incremental builder writes a random identifier: both halves when the carrier has
/// none, the second half when it has one. It offers no way to supply the value, so the spike
/// overwrites the random hex digits in place with a hash of the inputs. The length stays the
/// same, so no offset in the cross-reference section moves.
/// </summary>
internal static class DeterministicId
{
    public static bool Apply(byte[] output, byte[] carrier, params byte[][] otherInputs)
    {
        // Only the appended section is searched; the carrier's bytes are never touched.
        var tail = Encoding.Latin1.GetString(output, carrier.Length, output.Length - carrier.Length);
        var idAt = tail.LastIndexOf("/ID", StringComparison.Ordinal);
        if (idAt < 0)
        {
            return false;
        }

        // The two halves of the identifier. A half copied from the carrier may be a literal
        // string "(...)"; the halves PdfPig generates are always hex strings "<...>".
        var halves = new List<(int Start, int Length, bool IsHex)>();
        var position = tail.IndexOf('[', idAt) + 1;
        while (position > 0 && position < tail.Length && halves.Count < 2)
        {
            var c = tail[position];
            if (c == '<' || c == '(')
            {
                var close = tail.IndexOf(c == '<' ? '>' : ')', position + 1);
                if (close < 0)
                {
                    return false;
                }

                halves.Add((position + 1, close - position - 1, c == '<'));
                position = close + 1;
            }
            else if (c == ']')
            {
                break;
            }
            else
            {
                position++;
            }
        }

        if (halves.Count != 2 || !halves[1].IsHex)
        {
            return false;
        }

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(carrier);
        foreach (var input in otherInputs)
        {
            sha.AppendData(input);
        }

        var hex = Convert.ToHexString(sha.GetHashAndReset());

        // The first half identifies the original document: keep it when it came from the carrier.
        var first = tail.Substring(halves[0].Start, halves[0].Length);
        var fromCarrier = Encoding.Latin1.GetString(carrier).Contains(first, StringComparison.OrdinalIgnoreCase);
        if (!fromCarrier && halves[0].IsHex)
        {
            Overwrite(output, carrier.Length + halves[0].Start, halves[0].Length, hex);
        }

        Overwrite(output, carrier.Length + halves[1].Start, halves[1].Length, hex);
        return true;
    }

    private static void Overwrite(byte[] output, int offset, int length, string hex)
    {
        for (var i = 0; i < length; i++)
        {
            output[offset + i] = (byte)hex[i % hex.Length];
        }
    }
}
