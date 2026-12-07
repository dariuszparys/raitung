using System.Globalization;

namespace Raitung.Pdf.Internal;

/// <summary>
/// The ways an amount or a date of the invoice XML may be printed on the PDF. The forms are built from constants and the
/// invariant culture only, so they are the same with invariant globalisation and under any current culture.
/// </summary>
internal static class PrintForms
{
    /// <summary>German month names.</summary>
    public static readonly IReadOnlyList<string> GermanMonths =
    [
        "Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November",
        "Dezember",
    ];

    /// <summary>German abbreviated month names, as CLDR defines them; März, Mai, Juni and Juli are not shortened.</summary>
    public static readonly IReadOnlyList<string> GermanMonthAbbreviations =
    [
        "Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sept.", "Okt.", "Nov.", "Dez.",
    ];

    /// <summary>English month names.</summary>
    public static readonly IReadOnlyList<string> EnglishMonths =
    [
        "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November",
        "December",
    ];

    /// <summary>English abbreviated month names, as CLDR defines them.</summary>
    public static readonly IReadOnlyList<string> EnglishMonthAbbreviations =
    [
        "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
    ];

    /// <summary>The thousands separators that go with a decimal comma, and with a decimal point.</summary>
    private static readonly (char Decimal, string[] Groupings)[] s_amountSeparators =
    [
        (',', ["", ".", " ", "'"]),
        ('.', ["", ",", " ", "'"]),
    ];

    /// <summary>
    /// The print forms of an amount: its absolute value with two decimals, a decimal comma or point, and the thousands
    /// grouped by nothing, <c>.</c>, <c>,</c>, a space or <c>'</c> (never by the decimal separator), for example
    /// <c>1190,00</c>, <c>1.190,00</c>, <c>1 190,00</c>, <c>1190.00</c>, <c>1,190.00</c> and <c>1'190.00</c>. A whole
    /// amount also has the forms with a decimal comma and a dash, such as <c>1.190,-</c>. A value with more than two
    /// decimals is rounded half away from zero first. The forms are distinct, in a fixed order.
    /// </summary>
    public static IReadOnlyList<string> Amount(decimal value)
    {
        var text = decimal.Round(Math.Abs(value), 2, MidpointRounding.AwayFromZero)
            .ToString("0.00", CultureInfo.InvariantCulture);
        var integer = text[..^3];
        var decimals = text[^2..];

        var forms = new List<string>();
        foreach (var (separator, groupings) in s_amountSeparators)
        {
            foreach (var grouping in groupings)
            {
                AddDistinct(forms, Group(integer, grouping) + separator + decimals);
            }
        }

        if (decimals == "00")
        {
            foreach (var grouping in s_amountSeparators[0].Groupings)
            {
                AddDistinct(forms, Group(integer, grouping) + ",-");
            }
        }

        return forms;
    }

    /// <summary>
    /// The print forms of a date, for 3 December 2026: <c>03.12.2026</c>, <c>3.12.2026</c>, <c>03.12.26</c>,
    /// <c>3.12.26</c>, <c>2026-12-03</c>, <c>03/12/2026</c>, <c>3/12/2026</c>, <c>12/03/2026</c>, <c>12/3/2026</c>,
    /// <c>3. Dezember 2026</c>, <c>3. Dez. 2026</c>, <c>3 December 2026</c>, <c>December 3, 2026</c>,
    /// <c>3 Dec 2026</c>, <c>Dec 3, 2026</c>, and the forms with a month name with the day in two digits
    /// (<c>03. Dezember 2026</c>, <c>03 December 2026</c>, <c>December 03, 2026</c>). The forms are distinct, in a
    /// fixed order.
    /// </summary>
    public static IReadOnlyList<string> Date(DateOnly value)
    {
        var day = value.Day.ToString(CultureInfo.InvariantCulture);
        var day2 = value.Day.ToString("00", CultureInfo.InvariantCulture);
        var month = value.Month.ToString(CultureInfo.InvariantCulture);
        var month2 = value.Month.ToString("00", CultureInfo.InvariantCulture);
        var year = value.Year.ToString("0000", CultureInfo.InvariantCulture);
        var year2 = (value.Year % 100).ToString("00", CultureInfo.InvariantCulture);
        var german = GermanMonths[value.Month - 1];
        var germanShort = GermanMonthAbbreviations[value.Month - 1];
        var english = EnglishMonths[value.Month - 1];
        var englishShort = EnglishMonthAbbreviations[value.Month - 1];

        string[] candidates =
        [
            $"{day2}.{month2}.{year}",
            $"{day}.{month}.{year}",
            $"{day2}.{month2}.{year2}",
            $"{day}.{month}.{year2}",
            $"{year}-{month2}-{day2}",
            $"{day2}/{month2}/{year}",
            $"{day}/{month}/{year}",
            $"{month2}/{day2}/{year}",
            $"{month}/{day}/{year}",
            $"{day}. {german} {year}",
            $"{day}. {germanShort} {year}",
            $"{day2}. {german} {year}",
            $"{day2}. {germanShort} {year}",
            $"{day} {english} {year}",
            $"{english} {day}, {year}",
            $"{day} {englishShort} {year}",
            $"{englishShort} {day}, {year}",
            $"{day2} {english} {year}",
            $"{english} {day2}, {year}",
            $"{day2} {englishShort} {year}",
        ];

        var forms = new List<string>(candidates.Length);
        foreach (var candidate in candidates)
        {
            AddDistinct(forms, candidate);
        }

        return forms;
    }

    private static string Group(string integer, string separator)
    {
        if (separator.Length == 0 || integer.Length <= 3)
        {
            return integer;
        }

        var head = integer.Length % 3;
        var parts = new List<string>();
        if (head > 0)
        {
            parts.Add(integer[..head]);
        }

        for (var i = head; i < integer.Length; i += 3)
        {
            parts.Add(integer.Substring(i, 3));
        }

        return string.Join(separator, parts);
    }

    private static void AddDistinct(List<string> forms, string form)
    {
        if (!forms.Contains(form, StringComparer.Ordinal))
        {
            forms.Add(form);
        }
    }
}
