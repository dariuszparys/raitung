namespace Rechnungswerk.Pdf.Tests.Carriers;

/// <summary>A minimal LZW encoder (ISO 32000-1, 7.4.4) for short inputs: 9-bit codes, so at most 250 new table entries.</summary>
internal static class Lzw
{
    public static byte[] Encode(byte[] input)
    {
        const int clear = 256;
        const int end = 257;
        var table = new Dictionary<string, int>();
        for (var i = 0; i < 256; i++)
        {
            table[((char)i).ToString()] = i;
        }

        var codes = new List<int> { clear };
        var next = 258;
        var current = string.Empty;
        foreach (var b in input)
        {
            var candidate = current + (char)b;
            if (table.ContainsKey(candidate))
            {
                current = candidate;
                continue;
            }

            codes.Add(table[current]);
            if (next >= 510)
            {
                throw new ArgumentException("The input is too long for 9-bit codes.", nameof(input));
            }

            table[candidate] = next++;
            current = ((char)b).ToString();
        }

        if (current.Length > 0)
        {
            codes.Add(table[current]);
        }

        codes.Add(end);

        var output = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var code in codes)
        {
            buffer = (buffer << 9) | code;
            bits += 9;
            while (bits >= 8)
            {
                output.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
                buffer &= (1 << bits) - 1;
            }
        }

        if (bits > 0)
        {
            output.Add((byte)(buffer << (8 - bits)));
        }

        return [.. output];
    }
}
