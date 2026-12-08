namespace Raitung.Pdf.Internal;

/// <summary>A value found in a line of text: the characters from <see cref="Start"/> up to <see cref="End"/>, and the
/// value they spell without spaces or dots.</summary>
internal readonly record struct TextCandidate(int Start, int End, string Value);

/// <summary>
/// Decides whether a value of the invoice XML occurs in one line of page text, and finds the IBANs and VAT IDs a line
/// shows. The line must have been normalised with <see cref="TextNormalization.Normalize"/>. A match lies within the
/// line and is bounded by the rule of its kind:
/// <list type="table">
/// <listheader><term>Kind</term><description>Form in the text, and the bound</description></listheader>
/// <item><term>Identifier</term><description>The value, without regard to white space and letter case; no letter
/// or digit directly before or after.</description></item>
/// <item><term>VAT ID</term><description>The value in upper case, with single spaces or dots allowed between its
/// characters; no letter or digit directly before or after.</description></item>
/// <item><term>IBAN</term><description>The value in upper case, with single spaces allowed between its characters;
/// no letter or digit directly before or after.</description></item>
/// <item><term>Amount</term><description>A form of <see cref="PrintForms.Amount"/>; no digit before, also not
/// across a <c>.</c>, <c>,</c> or <c>'</c>, and no digit after, also not after a further <c>.</c> or
/// <c>,</c>.</description></item>
/// <item><term>Date</term><description>A form of <see cref="PrintForms.Date"/>; no digit directly before or
/// after.</description></item>
/// </list>
/// </summary>
internal static class ValueSearch
{
    /// <summary>The characters that may stand between two digits of a printed amount: across them, a digit before a
    /// match still counts as directly before it. A space does not, so that adjacent amounts in a table row are found.</summary>
    private const string AmountSeparatorsBefore = ".,'";

    private const string AmountSeparatorsAfter = ".,";

    /// <summary>Whether the identifier <paramref name="value"/> (BT-1) occurs in <paramref name="line"/>.</summary>
    public static bool ContainsIdentifier(string line, string value)
    {
        ArgumentNullException.ThrowIfNull(line);
        var pattern = Compact(TextNormalization.Normalize(value), " ").ToUpperInvariant();
        return ContainsSpaced(line, pattern, " ", (k, c) => char.ToUpperInvariant(c) == pattern[k]);
    }

    /// <summary>Whether the VAT ID <paramref name="value"/> (BT-31, BT-48) occurs in <paramref name="line"/>.</summary>
    public static bool ContainsVatId(string line, string value)
    {
        ArgumentNullException.ThrowIfNull(line);
        var pattern = Compact(value, " ").ToUpperInvariant();
        return ContainsSpaced(line, pattern, " .", (k, c) => c == pattern[k]);
    }

    /// <summary>Whether the IBAN <paramref name="value"/> (BT-84) occurs in <paramref name="line"/>.</summary>
    public static bool ContainsIban(string line, string value)
    {
        ArgumentNullException.ThrowIfNull(line);
        var pattern = Compact(value, " ").ToUpperInvariant();
        return ContainsSpaced(line, pattern, " ", (k, c) => c == pattern[k]);
    }

    /// <summary>Whether a print form of the amount <paramref name="value"/> occurs in <paramref name="line"/>.</summary>
    public static bool ContainsAmount(string line, decimal value)
    {
        ArgumentNullException.ThrowIfNull(line);
        foreach (var form in PrintForms.Amount(value))
        {
            for (var start = line.IndexOf(form, StringComparison.Ordinal); start >= 0;
                start = line.IndexOf(form, start + 1, StringComparison.Ordinal))
            {
                if (IsAmountBounded(line, start, start + form.Length))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether a print form of the date <paramref name="value"/> occurs in <paramref name="line"/>.</summary>
    public static bool ContainsDate(string line, DateOnly value)
    {
        ArgumentNullException.ThrowIfNull(line);
        foreach (var form in PrintForms.Date(value))
        {
            for (var start = line.IndexOf(form, StringComparison.Ordinal); start >= 0;
                start = line.IndexOf(form, start + 1, StringComparison.Ordinal))
            {
                var end = start + form.Length;
                if ((start == 0 || !IsDigitOrUnknown(line[start - 1])) && (end == line.Length || !IsDigitOrUnknown(line[end])))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The IBANs <paramref name="line"/> shows, in order: bounded runs of two upper-case letters, two digits and 11 to
    /// 30 upper-case letters or digits, with single spaces allowed between them, that pass the mod 97-10 check. Where a
    /// run could end at more than one space, the longest one that passes is taken; a run of at least 15 characters does
    /// not continue into a group that starts with two letters and two digits, which begins the next IBAN.
    /// </summary>
    public static IReadOnlyList<TextCandidate> IbanCandidates(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var candidates = new List<TextCandidate>();
        var start = 0;
        while (start < line.Length)
        {
            if (char.IsAsciiLetterUpper(line[start]) && IsBoundedBefore(line, start)
                && LongestIban(line, start) is { } candidate)
            {
                candidates.Add(candidate);
                start = candidate.End;
                continue;
            }

            start++;
        }

        return candidates;
    }

    /// <summary>
    /// The VAT IDs <paramref name="line"/> shows that could stand for <paramref name="value"/>, in order: bounded runs
    /// with the same two-letter prefix and the same length, with an upper-case letter where the value has a letter and a
    /// digit where it has a digit, with single spaces or dots allowed between the characters, and outside every IBAN
    /// candidate of the line. The value itself is a candidate too when the line shows it.
    /// </summary>
    public static IReadOnlyList<TextCandidate> VatIdCandidates(string line, string value)
    {
        ArgumentNullException.ThrowIfNull(line);

        var pattern = Compact(value, " ").ToUpperInvariant();
        if (pattern.Length < 3 || !char.IsAsciiLetterUpper(pattern[0]) || !char.IsAsciiLetterUpper(pattern[1]))
        {
            return [];
        }

        var ibans = IbanCandidates(line);
        var candidates = new List<TextCandidate>();
        for (var start = 0; start < line.Length; start++)
        {
            if (line[start] != pattern[0] || !IsBoundedBefore(line, start))
            {
                continue;
            }

            var end = MatchSpaced(line, start, pattern.Length, " .", (k, c) => k < 2 ? c == pattern[k] : IsSameClass(pattern[k], c));
            if (end < 0 || !IsBoundedAfter(line, end) || ibans.Any(x => start < x.End && x.Start < end))
            {
                continue;
            }

            candidates.Add(new TextCandidate(start, end, Compact(line[start..end], " .")));
            start = end - 1;
        }

        return candidates;
    }

    private static bool ContainsSpaced(string line, string pattern, string separators, Func<int, char, bool> accepts)
    {
        if (pattern.Length == 0)
        {
            return false;
        }

        for (var start = 0; start < line.Length; start++)
        {
            if (IsBoundedBefore(line, start)
                && MatchSpaced(line, start, pattern.Length, separators, accepts) is var end and >= 0
                && IsBoundedAfter(line, end))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Matches <paramref name="count"/> characters from <paramref name="start"/>, where <paramref name="accepts"/>
    /// says whether a character may be the k-th one. Between two of them one of <paramref name="separators"/> may
    /// stand. Returns the index after the last matched character, or -1.
    /// </summary>
    private static int MatchSpaced(string line, int start, int count, string separators, Func<int, char, bool> accepts)
    {
        var position = start;
        for (var k = 0; k < count; k++)
        {
            if (position >= line.Length)
            {
                return -1;
            }

            if (k > 0 && !accepts(k, line[position]) && separators.Contains(line[position], StringComparison.Ordinal)
                && position + 1 < line.Length)
            {
                position++;
            }

            if (!accepts(k, line[position]))
            {
                return -1;
            }

            position++;
        }

        return position;
    }

    private static TextCandidate? LongestIban(string line, int start)
    {
        var compact = new System.Text.StringBuilder(Iban.MaxLength);
        TextCandidate? longest = null;
        var position = start;
        while (compact.Length < Iban.MaxLength && position < line.Length)
        {
            if (compact.Length > 0 && line[position] == ' ' && position + 1 < line.Length
                && Iban.IsCharacter(compact.Length, line[position + 1]))
            {
                // A complete run does not continue into a group that starts like another IBAN.
                if (compact.Length >= Iban.MinLength && StartsLikeIban(line, position + 1))
                {
                    break;
                }

                position++;
            }

            if (!Iban.IsCharacter(compact.Length, line[position]))
            {
                break;
            }

            compact.Append(line[position]);
            position++;
            if (compact.Length >= Iban.MinLength && IsBoundedAfter(line, position)
                && compact.ToString() is var value && Iban.IsValid(value))
            {
                longest = new TextCandidate(start, position, value);
            }
        }

        return longest;
    }

    private static bool StartsLikeIban(string line, int start) =>
        start + 3 < line.Length && Iban.IsCharacter(0, line[start]) && Iban.IsCharacter(1, line[start + 1])
        && Iban.IsCharacter(2, line[start + 2]) && Iban.IsCharacter(3, line[start + 3]);

    private static bool IsAmountBounded(string line, int start, int end)
    {
        if (start > 0)
        {
            var before = line[start - 1];
            if (IsDigitOrUnknown(before)
                || (AmountSeparatorsBefore.Contains(before, StringComparison.Ordinal) && start > 1 && IsDigitOrUnknown(line[start - 2])))
            {
                return false;
            }
        }

        if (end < line.Length)
        {
            var after = line[end];
            if (IsDigitOrUnknown(after)
                || (AmountSeparatorsAfter.Contains(after, StringComparison.Ordinal) && end + 1 < line.Length && IsDigitOrUnknown(line[end + 1])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSameClass(char pattern, char c) =>
        char.IsAsciiDigit(pattern) ? char.IsAsciiDigit(c)
        : char.IsAsciiLetterUpper(pattern) ? char.IsAsciiLetterUpper(c)
        : c == pattern;

    // An unmapped glyph could extend a value, so it cannot establish a boundary.
    private static bool IsDigitOrUnknown(char c) => c == PageTextReader.UnmappedGlyph || char.IsDigit(c);

    private static bool IsLetterOrDigitOrUnknown(char c) => c == PageTextReader.UnmappedGlyph || char.IsLetterOrDigit(c);

    private static bool IsBoundedBefore(string line, int start) => start == 0 || !IsLetterOrDigitOrUnknown(line[start - 1]);

    private static bool IsBoundedAfter(string line, int end) => end == line.Length || !IsLetterOrDigitOrUnknown(line[end]);

    private static string Compact(string value, string separators)
    {
        ArgumentNullException.ThrowIfNull(value);
        return string.Concat(value.Where(c => !char.IsWhiteSpace(c) && !separators.Contains(c, StringComparison.Ordinal)));
    }
}
