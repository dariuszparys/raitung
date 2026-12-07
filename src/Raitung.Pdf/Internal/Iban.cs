namespace Raitung.Pdf.Internal;

/// <summary>The structure and the ISO 7064 mod 97-10 check of an IBAN, as printed on an invoice.</summary>
internal static class Iban
{
    public const int MinLength = 15;

    public const int MaxLength = 34;

    /// <summary>
    /// Whether <paramref name="iban"/> (upper case, without spaces) is two letters, two digits and 11 to 30 letters or
    /// digits, and passes the mod 97-10 check: moved its first four characters to the end, with every letter replaced
    /// by its number (A = 10 to Z = 35), it leaves the remainder 1 when divided by 97.
    /// </summary>
    public static bool IsValid(string iban)
    {
        ArgumentNullException.ThrowIfNull(iban);

        if (iban.Length is < MinLength or > MaxLength)
        {
            return false;
        }

        for (var i = 0; i < iban.Length; i++)
        {
            if (!IsCharacter(i, iban[i]))
            {
                return false;
            }
        }

        var remainder = 0;
        for (var i = 0; i < iban.Length; i++)
        {
            var c = iban[(i + 4) % iban.Length];
            remainder = char.IsAsciiDigit(c)
                ? ((remainder * 10) + (c - '0')) % 97
                : ((remainder * 100) + (c - 'A' + 10)) % 97;
        }

        return remainder == 1;
    }

    /// <summary>Whether <paramref name="c"/> may stand at <paramref name="index"/> of an IBAN.</summary>
    public static bool IsCharacter(int index, char c) => index switch
    {
        < 2 => char.IsAsciiLetterUpper(c),
        < 4 => char.IsAsciiDigit(c),
        _ => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c),
    };
}
