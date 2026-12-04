using System.Text.RegularExpressions;

namespace Rechnungswerk.XRechnung;

/// <summary>
/// The Leitweg-ID, the routing identifier German public buyers give as buyer reference (BT-10) of an XRechnung.
/// </summary>
/// <remarks>
/// Implements KoSIT "Leitweg-ID Format-Spezifikation" version 2.0.2 of 2021-07-28: a coarse address
/// (Grobadressierung) of 2 to 12 digits (section 2.1), an optional fine address (Feinadressierung) of up to 30 letters
/// A-Z, not case-sensitive, and digits (section 2.3), and two check digits (section 2.4), separated by hyphen-minus
/// (section 2.5); 5 to 46 characters in all. The check digits are computed by ISO/IEC 7064 MOD 97-10 over the coarse
/// and fine address without hyphens, letters replaced by their position in the alphabet starting at A = 10 (as for an
/// IBAN): <c>98 - (value · 100 mod 97)</c>; a Leitweg-ID is valid when the whole value without hyphens is 1 modulo 97.
/// The specification's example is <c>04011000-1234512345-06</c>.
/// <para>
/// The coarse address is checked for its length only, not for the structure of its elements (federal state, district
/// and municipality codes): identifiers in use, also in the XRechnung test suite, do not all follow it.
/// </para>
/// </remarks>
public static partial class LeitwegId
{
    /// <summary>Tells whether a value is a well-formed Leitweg-ID with correct check digits.</summary>
    /// <param name="value">The value, for example a buyer reference (BT-10).</param>
    /// <returns><see langword="true"/> when the form and the check digits are right.</returns>
    public static bool IsValid(string? value) => Check(value) is null;

    /// <summary>Checks a Leitweg-ID and says what is wrong with it.</summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="null"/> when the value is a valid Leitweg-ID, otherwise the reason it is not.</returns>
    public static string? Check(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "The Leitweg-ID is empty.";
        }

        if (value.Length is < 5 or > 46)
        {
            return $"A Leitweg-ID has 5 to 46 characters; '{value}' has {value.Length}.";
        }

        var match = Form().Match(value);
        if (!match.Success)
        {
            return $"'{value}' is not of the form coarse address (2 to 12 digits), optional fine address (up to 30 letters and digits) and two check digits, separated by hyphens.";
        }

        var expected = ComputeCheckDigits(match.Groups["coarse"].Value, match.Groups["fine"].Value);
        var actual = match.Groups["check"].Value;
        return actual == expected
            ? null
            : $"The check digits of the Leitweg-ID '{value}' are {actual}; ISO/IEC 7064 MOD 97-10 gives {expected}.";
    }

    /// <summary>Computes the two check digits for a coarse and an optional fine address.</summary>
    /// <param name="coarseAddress">The coarse address (Grobadressierung), 2 to 12 digits.</param>
    /// <param name="fineAddress">The fine address (Feinadressierung), up to 30 letters and digits, or empty.</param>
    /// <returns>The check digits, two characters.</returns>
    /// <exception cref="ArgumentException">An address has the wrong form.</exception>
    public static string ComputeCheckDigits(string coarseAddress, string? fineAddress = null)
    {
        ArgumentNullException.ThrowIfNull(coarseAddress);
        if (!CoarseForm().IsMatch(coarseAddress))
        {
            throw new ArgumentException($"The coarse address '{coarseAddress}' is not 2 to 12 digits.", nameof(coarseAddress));
        }

        fineAddress ??= string.Empty;
        if (fineAddress.Length > 0 && !FineForm().IsMatch(fineAddress))
        {
            throw new ArgumentException($"The fine address '{fineAddress}' is not up to 30 letters and digits.", nameof(fineAddress));
        }

        var remainder = Mod97(coarseAddress + fineAddress, 0);
        remainder = remainder * 100 % 97;
        return (98 - remainder).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Builds a Leitweg-ID from its addresses, with the check digits computed.</summary>
    /// <param name="coarseAddress">The coarse address (Grobadressierung), 2 to 12 digits.</param>
    /// <param name="fineAddress">The fine address (Feinadressierung), up to 30 letters and digits, or empty.</param>
    /// <returns>The Leitweg-ID, for example <c>04011000-1234512345-06</c>.</returns>
    /// <exception cref="ArgumentException">An address has the wrong form.</exception>
    public static string Create(string coarseAddress, string? fineAddress = null)
    {
        var check = ComputeCheckDigits(coarseAddress, fineAddress);
        return string.IsNullOrEmpty(fineAddress) ? $"{coarseAddress}-{check}" : $"{coarseAddress}-{fineAddress}-{check}";
    }

    /// <summary>The remainder modulo 97 of the number formed by the digits, letters counting A = 10 to Z = 35.</summary>
    internal static int Mod97(string value, int remainder)
    {
        foreach (var c in value)
        {
            if (c is >= '0' and <= '9')
            {
                remainder = ((remainder * 10) + (c - '0')) % 97;
            }
            else
            {
                var letter = char.ToUpperInvariant(c) - 'A' + 10;
                remainder = ((remainder * 100) + letter) % 97;
            }
        }

        return remainder;
    }

    [GeneratedRegex(@"^(?<coarse>[0-9]{2,12})(-(?<fine>[0-9A-Za-z]{1,30}))?-(?<check>[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    [GeneratedRegex(@"^[0-9]{2,12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CoarseForm();

    [GeneratedRegex(@"^[0-9A-Za-z]{1,30}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FineForm();
}
