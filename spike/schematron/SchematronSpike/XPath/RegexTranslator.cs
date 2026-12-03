using System.Text;
using System.Text.RegularExpressions;

namespace SchematronSpike.XPath;

/// <summary>
/// Translates the regex syntax of XPath 2.0 (XML Schema Part 2 plus anchors, back-references, reluctant quantifiers) to .NET.
/// The syntaxes look alike but mean different things in several places; each of those places is rewritten here
/// or, when it cannot be mapped cleanly, reported as an error.
/// </summary>
public static class RegexTranslator
{
    // \i and \c: name start and name characters of XML 1.0 (fifth edition), without characters above the BMP.
    private const string NameStartRanges = @":A-Z_a-zÀ-ÖØ-öø-˿Ͱ-ͽͿ-῿‌‍⁰-↏Ⰰ-⿯、-퟿豈-﷏ﷰ-�";
    private const string NameRanges = NameStartRanges + @"\-.0-9·̀-ͯ‿⁀";

    public static Regex Compile(string pattern, string flags, DynamicContext dynamic)
    {
        if (dynamic.RegexCache.TryGetValue((pattern, flags), out var cached))
        {
            return cached;
        }

        var options = RegexOptions.CultureInvariant;
        var dotAll = false;
        var freeSpacing = false;
        foreach (var flag in flags)
        {
            switch (flag)
            {
                case 'i': options |= RegexOptions.IgnoreCase; break;
                case 'm': options |= RegexOptions.Multiline; break;
                case 's': dotAll = true; break;
                case 'x': freeSpacing = true; break;
                default: throw new XPathDynamicException("FORX0001", $"Unknown regex flag \"{flag}\".");
            }
        }

        string translated;
        try
        {
            translated = Translate(pattern, dotAll, freeSpacing, (options & RegexOptions.Multiline) != 0);
        }
        catch (NotSupportedException e)
        {
            throw new XPathDynamicException("FORX0002", $"Regex \"{pattern}\" is not supported: {e.Message}");
        }

        Regex regex;
        try
        {
            regex = new Regex(translated, options, TimeSpan.FromSeconds(2));
        }
        catch (ArgumentException e)
        {
            throw new XPathDynamicException("FORX0002", $"Regex \"{pattern}\" is invalid: {e.Message}");
        }

        dynamic.RegexCache[(pattern, flags)] = regex;
        return regex;
    }

    public static string Translate(string pattern, bool dotAll, bool freeSpacing, bool multiline)
    {
        var output = new StringBuilder();
        var inClass = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (freeSpacing && inClass == 0 && c is ' ' or '\t' or '\n' or '\r')
            {
                continue;
            }

            if (c == '\\')
            {
                if (++i >= pattern.Length)
                {
                    throw new NotSupportedException("Backslash at the end.");
                }

                var e = pattern[i];
                switch (e)
                {
                    case 'n' or 'r' or 't' or '\\' or '|' or '.' or '-' or '^' or '?' or '*' or '+' or '{' or '}' or '(' or ')' or '[' or ']' or '$':
                        output.Append('\\').Append(e);
                        break;
                    case 'd' or 'D':
                        // \d is \p{Nd} in both worlds; without RegexOptions.ECMAScript they agree.
                        output.Append('\\').Append(e);
                        break;
                    case 's':
                        // XSD: only space, tab, LF, CR. .NET would also take \f, \v and Unicode white space.
                        output.Append(inClass > 0 ? @" \t\n\r" : @"[ \t\n\r]");
                        break;
                    case 'S':
                        output.Append(inClass > 0 ? throw new NotSupportedException(@"\S inside a character class") : @"[^ \t\n\r]");
                        break;
                    case 'w':
                        // XSD: everything except punctuation, separators and "Other". .NET \w includes "_", for example, and leaves out "+" or "€".
                        output.Append(inClass > 0 ? @"\p{L}\p{M}\p{N}\p{S}" : @"[\p{L}\p{M}\p{N}\p{S}]");
                        break;
                    case 'W':
                        output.Append(inClass > 0 ? @"\p{P}\p{Z}\p{C}" : @"[\p{P}\p{Z}\p{C}]");
                        break;
                    case 'i':
                        output.Append(inClass > 0 ? NameStartRanges : $"[{NameStartRanges}]");
                        break;
                    case 'c':
                        output.Append(inClass > 0 ? NameRanges : $"[{NameRanges}]");
                        break;
                    case 'I':
                        output.Append(inClass > 0 ? throw new NotSupportedException(@"\I inside a character class") : $"[^{NameStartRanges}]");
                        break;
                    case 'C':
                        output.Append(inClass > 0 ? throw new NotSupportedException(@"\C inside a character class") : $"[^{NameRanges}]");
                        break;
                    case 'p' or 'P':
                        output.Append('\\').Append(e);
                        break;
                    default:
                        if (char.IsAsciiDigit(e) && e != '0' && inClass == 0)
                        {
                            // Back-reference; (?:) separates it from a following digit.
                            output.Append('\\').Append(e).Append("(?:)");
                            break;
                        }

                        throw new NotSupportedException($"Escape \"\\{e}\"");
                }

                continue;
            }

            if (inClass > 0)
            {
                if (c == '[')
                {
                    // Only allowed as class subtraction "-["; .NET understands that in the same notation.
                    if (output[^1] != '-')
                    {
                        throw new NotSupportedException("\"[\" inside a character class");
                    }

                    inClass++;
                }
                else if (c == ']')
                {
                    inClass--;
                }

                output.Append(c);
                continue;
            }

            switch (c)
            {
                case '[':
                    inClass = 1;
                    output.Append(c);
                    if (i + 1 < pattern.Length && pattern[i + 1] == '^')
                    {
                        output.Append('^');
                        i++;
                    }

                    break;
                case '.':
                    // XPath: everything except \n and \r. .NET: everything except \n.
                    output.Append(dotAll ? @"[\s\S]" : @"[^\n\r]");
                    break;
                case '$':
                    // .NET "$" also matches before a final \n; XPath only at the real end (or before \n in m mode).
                    output.Append(multiline ? @"(?=\n|\z)" : @"\z");
                    break;
                case '(':
                    if (i + 1 < pattern.Length && pattern[i + 1] == '?')
                    {
                        if (i + 2 < pattern.Length && pattern[i + 2] == ':')
                        {
                            output.Append("(?:");
                            i += 2;
                            break;
                        }

                        throw new NotSupportedException("Group construct \"(?…\" (lookaround, inline flags)");
                    }

                    output.Append(c);
                    break;
                default:
                    output.Append(c);
                    break;
            }
        }

        return output.ToString();
    }

    /// <summary>fn:replace: apply the replacement text with $N and the escapes \$ and \\ by XPath rules.</summary>
    public static string Replace(Regex regex, string input, string replacement)
    {
        if (regex.IsMatch(""))
        {
            throw new XPathDynamicException("FORX0003", "The regex in replace() matches the empty string.");
        }

        var groups = regex.GetGroupNumbers().Length - 1;
        var parts = new List<(string? Literal, int Group)>();
        var literal = new StringBuilder();
        for (var i = 0; i < replacement.Length; i++)
        {
            var c = replacement[i];
            if (c == '\\')
            {
                if (i + 1 < replacement.Length && replacement[i + 1] is '\\' or '$')
                {
                    literal.Append(replacement[++i]);
                    continue;
                }

                throw new XPathDynamicException("FORX0004", "Invalid backslash in the replacement text.");
            }

            if (c == '$')
            {
                if (i + 1 >= replacement.Length || !char.IsAsciiDigit(replacement[i + 1]))
                {
                    throw new XPathDynamicException("FORX0004", "Invalid \"$\" in the replacement text.");
                }

                var number = replacement[++i] - '0';
                while (i + 1 < replacement.Length && char.IsAsciiDigit(replacement[i + 1]) && number * 10 + (replacement[i + 1] - '0') <= groups)
                {
                    number = number * 10 + (replacement[++i] - '0');
                }

                parts.Add((literal.ToString(), -1));
                literal.Clear();
                parts.Add((null, number));
                continue;
            }

            literal.Append(c);
        }

        parts.Add((literal.ToString(), -1));
        return regex.Replace(input, match =>
        {
            var builder = new StringBuilder();
            foreach (var (text, group) in parts)
            {
                builder.Append(text ?? (group <= groups ? match.Groups[group].Value : ""));
            }

            return builder.ToString();
        });
    }

    public static List<string> Tokenize(Regex regex, string input)
    {
        if (regex.IsMatch(""))
        {
            throw new XPathDynamicException("FORX0003", "The regex in tokenize() matches the empty string.");
        }

        var tokens = new List<string>();
        if (input.Length == 0)
        {
            return tokens;
        }

        var start = 0;
        foreach (Match match in regex.Matches(input))
        {
            tokens.Add(input[start..match.Index]);
            start = match.Index + match.Length;
        }

        tokens.Add(input[start..]);
        return tokens;
    }
}
