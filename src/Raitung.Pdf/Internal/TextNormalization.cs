using System.Text;

namespace Raitung.Pdf.Internal;

/// <summary>
/// Normalises a line of page text before values are searched in it, so that typographic variants of the same
/// character compare equal: every white space character becomes one U+0020 (runs collapse to one), hyphens, dashes and
/// the minus sign (U+2010 to U+2015, U+2212) become <c>-</c>, and the apostrophes U+2019 and U+02BC become <c>'</c>.
/// </summary>
internal static class TextNormalization
{
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var builder = new StringBuilder(text.Length);
        var afterSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!afterSpace)
                {
                    builder.Append(' ');
                }

                afterSpace = true;
                continue;
            }

            afterSpace = false;
            builder.Append(c switch
            {
                (>= '‐' and <= '―') or '−' => '-',
                '’' or 'ʼ' => '\'',
                _ => c,
            });
        }

        return builder.ToString();
    }
}
