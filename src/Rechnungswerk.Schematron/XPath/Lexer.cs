using System.Globalization;
using System.Text;

namespace Rechnungswerk.Schematron.XPath;

internal enum TokenKind
{
    Name,
    WildPrefix,
    WildLocal,
    Integer,
    Decimal,
    Double,
    String,
    Symbol,
    End,
}

/// <summary>
/// A token. For <see cref="TokenKind.Name"/>, <see cref="Text"/> is the local name and <see cref="Prefix"/> the prefix.
/// Whether a name is an operator (<c>div</c>, <c>and</c>) or an element name is decided by the parser from its position.
/// </summary>
internal sealed record Token(TokenKind Kind, string Text, int Position, string? Prefix = null)
{
    public bool IsSymbol(string symbol) => Kind == TokenKind.Symbol && Text == symbol;

    public bool IsKeyword(string word) => Kind == TokenKind.Name && Prefix is null && Text == word;

    public string QualifiedName => Prefix is null ? Text : $"{Prefix}:{Text}";

    public override string ToString() => Kind switch
    {
        TokenKind.End => "end of expression",
        TokenKind.Name => QualifiedName,
        TokenKind.WildPrefix => $"{Text}:*",
        TokenKind.WildLocal => $"*:{Text}",
        TokenKind.String => $"'{Text}'",
        _ => Text,
    };
}

internal static class Lexer
{
    private static readonly string[] Symbols = ["//", "::", "!=", "<=", ">=", "<<", ">>", "..", "(", ")", "[", "]", ",", "/", ".", "@", "|", "+", "-", "*", "=", "<", ">", "$", "?"];

    public static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (true)
        {
            i = SkipWhitespaceAndComments(source, i);
            if (i >= source.Length)
            {
                tokens.Add(new Token(TokenKind.End, string.Empty, i));
                return tokens;
            }

            var c = source[i];
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < source.Length && char.IsAsciiDigit(source[i + 1])))
            {
                i = ReadNumber(source, i, tokens);
            }
            else if (c is '"' or '\'')
            {
                i = ReadString(source, i, tokens);
            }
            else if (IsNameStart(c))
            {
                i = ReadName(source, i, tokens);
            }
            else if (c == '*' && i + 2 < source.Length && source[i + 1] == ':' && IsNameStart(source[i + 2]))
            {
                var end = i + 2;
                while (end < source.Length && IsNameChar(source[end]))
                {
                    end++;
                }

                tokens.Add(new Token(TokenKind.WildLocal, source[(i + 2)..end], i));
                i = end;
            }
            else
            {
                var symbol = Array.Find(Symbols, s => string.CompareOrdinal(source, i, s, 0, s.Length) == 0)
                    ?? throw new XPathStaticException(ErrorCodes.XPST0003, $"Unexpected character '{c}'.", i);
                tokens.Add(new Token(TokenKind.Symbol, symbol, i));
                i += symbol.Length;
            }
        }
    }

    private static int SkipWhitespaceAndComments(string source, int i)
    {
        while (i < source.Length)
        {
            if (source[i] is ' ' or '\t' or '\r' or '\n')
            {
                i++;
            }
            else if (source[i] == '(' && i + 1 < source.Length && source[i + 1] == ':')
            {
                var depth = 1;
                var start = i;
                i += 2;
                while (depth > 0)
                {
                    if (i + 1 >= source.Length)
                    {
                        throw new XPathStaticException(ErrorCodes.XPST0003, "A comment is not closed.", start);
                    }

                    if (source[i] == '(' && source[i + 1] == ':')
                    {
                        depth++;
                        i += 2;
                    }
                    else if (source[i] == ':' && source[i + 1] == ')')
                    {
                        depth--;
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }
                }
            }
            else
            {
                break;
            }
        }

        return i;
    }

    private static int ReadNumber(string source, int start, List<Token> tokens)
    {
        var i = start;
        var kind = TokenKind.Integer;
        while (i < source.Length && char.IsAsciiDigit(source[i]))
        {
            i++;
        }

        if (i < source.Length && source[i] == '.' && !(i + 1 < source.Length && source[i + 1] == '.'))
        {
            kind = TokenKind.Decimal;
            i++;
            while (i < source.Length && char.IsAsciiDigit(source[i]))
            {
                i++;
            }
        }

        if (i < source.Length && source[i] is 'e' or 'E')
        {
            var j = i + 1;
            if (j < source.Length && source[j] is '+' or '-')
            {
                j++;
            }

            if (j < source.Length && char.IsAsciiDigit(source[j]))
            {
                kind = TokenKind.Double;
                i = j;
                while (i < source.Length && char.IsAsciiDigit(source[i]))
                {
                    i++;
                }
            }
        }

        if (i < source.Length && IsNameStart(source[i]))
        {
            // "1div 2" is not allowed: a numeric literal must not run into a name (XPath 2.0, A.2.2).
            throw new XPathStaticException(ErrorCodes.XPST0003, "A number is directly followed by a name.", i);
        }

        tokens.Add(new Token(kind, source[start..i], start));
        return i;
    }

    private static int ReadString(string source, int start, List<Token> tokens)
    {
        var quote = source[start];
        var builder = new StringBuilder();
        var i = start + 1;
        while (true)
        {
            if (i >= source.Length)
            {
                throw new XPathStaticException(ErrorCodes.XPST0003, "A string literal is not closed.", start);
            }

            if (source[i] == quote)
            {
                if (i + 1 < source.Length && source[i + 1] == quote)
                {
                    builder.Append(quote);
                    i += 2;
                    continue;
                }

                tokens.Add(new Token(TokenKind.String, builder.ToString(), start));
                return i + 1;
            }

            builder.Append(source[i]);
            i++;
        }
    }

    private static int ReadName(string source, int start, List<Token> tokens)
    {
        var i = start;
        while (i < source.Length && IsNameChar(source[i]))
        {
            i++;
        }

        var first = source[start..i];
        if (i + 1 < source.Length && source[i] == ':' && source[i + 1] != ':')
        {
            if (source[i + 1] == '*')
            {
                tokens.Add(new Token(TokenKind.WildPrefix, first, start));
                return i + 2;
            }

            if (IsNameStart(source[i + 1]))
            {
                var j = i + 1;
                while (j < source.Length && IsNameChar(source[j]))
                {
                    j++;
                }

                tokens.Add(new Token(TokenKind.Name, source[(i + 1)..j], start, first));
                return j;
            }
        }

        tokens.Add(new Token(TokenKind.Name, first, start));
        return i;
    }

    private static bool IsNameStart(char c) => c == '_' || char.IsLetter(c);

    private static bool IsNameChar(char c) =>
        c is '_' or '-' or '.' or '·' || char.IsLetterOrDigit(c)
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
}
