using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace Raitung.Ubl.Internal;

/// <summary>Formatting and parsing of UBL values, and the code mappings between the syntaxes.</summary>
internal static partial class UblFormat
{
    private const string DatePattern = "yyyy-MM-dd";

    /// <summary>An amount: at least two decimals, never a negative zero.</summary>
    public static string Amount(decimal value)
    {
        value = WithoutNegativeZero(value);
        if (value.Scale < 2)
        {
            value += 0.00m;
        }

        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A quantity, price or percentage: exactly as given, never a negative zero.</summary>
    public static string Decimal(decimal value) => WithoutNegativeZero(value).ToString(CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString(DatePattern, CultureInfo.InvariantCulture);

    /// <summary>Parses an <c>xs:decimal</c>; fails when the value has more digits than a <see cref="decimal"/> can hold.</summary>
    public static bool TryParseDecimal(string text, out decimal value)
    {
        var number = text.AsSpan().Trim();
        if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        // Decimal.TryParse can succeed by rounding a fractional digit. Accept redundant trailing zeros,
        // but never turn a supplied number into a different one (including a tiny price into zero).
        var point = number.IndexOf('.');
        return point < 0 || number[(point + 1)..].TrimEnd('0').Length <= value.Scale;
    }

    /// <summary>Parses an <c>xs:date</c>; a time zone (<c>Z</c> or <c>±hh:mm</c>) is accepted and dropped.</summary>
    public static bool TryParseDate(string text, out DateOnly value)
    {
        var trimmed = text.Trim();
        if (trimmed.Length > DatePattern.Length && DateZone().IsMatch(trimmed.AsSpan(DatePattern.Length)))
        {
            trimmed = trimmed[..DatePattern.Length];
        }

        return DateOnly.TryParseExact(trimmed, DatePattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>
    /// BT-8 from the model (UNTDID 2475 as CII uses it) to UBL (UNTDID 2005): 5 → 3, 29 → 35, 72 → 432. Other codes
    /// are written unchanged.
    /// </summary>
    public static string VatPointDateCodeToUbl(string code) => code.Trim() switch
    {
        "5" => "3",
        "29" => "35",
        "72" => "432",
        _ => code,
    };

    /// <summary>BT-8 from UBL (UNTDID 2005) to the model (UNTDID 2475): the inverse of <see cref="VatPointDateCodeToUbl"/>.</summary>
    public static string VatPointDateCodeFromUbl(string code) => code.Trim() switch
    {
        "3" => "5",
        "35" => "29",
        "432" => "72",
        _ => code,
    };

    /// <summary>
    /// Whether a payment account identifier (BT-84) has the form of an IBAN: two letters, two check digits and 11 to 30
    /// letters or digits, ignoring spaces. UBL has one element for BT-84, CII has one for an IBAN and one for other
    /// identifiers; the form decides which of the two model properties a read value goes to.
    /// </summary>
    public static bool LooksLikeIban(string value) => IbanForm().IsMatch(value.Replace(" ", string.Empty, StringComparison.Ordinal));

    /// <summary>A note written as <c>#CODE#text</c> carries the subject code BT-21 (XRechnung convention for UBL).</summary>
    public static (string? SubjectCode, string Text) SplitNote(string note)
    {
        var match = NoteSubject().Match(note);
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : (null, note);
    }

    public static string JoinNote(Note note) => note.SubjectCode is { } code && !string.IsNullOrWhiteSpace(code)
        ? $"#{code.Trim()}#{note.Text}"
        : note.Text;

    public static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
        CloseInput = false,
    };

    private static decimal WithoutNegativeZero(decimal value) =>
        value == 0m ? new decimal(0, 0, 0, isNegative: false, value.Scale) : value;

    [GeneratedRegex(@"^(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex DateZone();

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex IbanForm();

    [GeneratedRegex("^#([A-Z]{3})#(.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NoteSubject();
}
