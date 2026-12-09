using System.Globalization;
using Raitung.Pdf.Internal;

namespace Raitung.Pdf.Tests;

/// <summary>Normalisation, print forms and bounded matching: one table per kind of value.</summary>
public sealed class ValueSearchTests
{
    [Fact]
    public void An_unmapped_glyph_cannot_establish_a_numeric_boundary()
    {
        var unknown = PageTextReader.UnmappedGlyph;
        Assert.False(ValueSearch.ContainsDate($"03.12.2026{unknown}", new DateOnly(2026, 12, 3)));
        Assert.False(ValueSearch.ContainsAmount($"{unknown}.119,00", 119m));
        Assert.False(ValueSearch.ContainsAmount($"119,00,{unknown}", 119m));
        Assert.True(ValueSearch.ContainsAmount($"{unknown} 119,00 EUR", 119m));
    }

    [Theory]
    [InlineData("1 190,00", "1 190,00")]
    [InlineData("1 190,00", "1 190,00")]
    [InlineData("1 190,00", "1 190,00")]
    [InlineData("a \t  b", "a b")]
    [InlineData("‐‑‒–—―−", "-------")]
    [InlineData("1.190,–", "1.190,-")]
    [InlineData("1’190.00", "1'190.00")]
    [InlineData("1ʼ190.00", "1'190.00")]
    [InlineData("RE-2026-0001", "RE-2026-0001")]
    public void Normalize_unifies_spaces_dashes_and_apostrophes(string text, string expected)
    {
        Assert.Equal(expected, TextNormalization.Normalize(text));
    }

    [Theory]
    [InlineData("Rechnung RE-2026-0001", "RE-2026-0001", true)]
    [InlineData("RE-2026-0001", "RE-2026-0001", true)]
    [InlineData("Rechnung re-2026-0001", "RE-2026-0001", true)]
    [InlineData("Rechnung RE-2026-0001", "re-2026-0001", true)]
    [InlineData("Rechnung RE - 2026 - 0001", "RE-2026-0001", true)]
    [InlineData("Rechnung RE20260001", "RE 2026 0001", true)]
    [InlineData("Nr.:RE-2026-0001.", "RE-2026-0001", true)]
    [InlineData("(RE-2026-0001)", "RE-2026-0001", true)]
    [InlineData("XRE-2026-0001 RE-2026-0001", "RE-2026-0001", true)]
    [InlineData("XRE-2026-0001", "RE-2026-0001", false)]
    [InlineData("1RE-2026-0001", "RE-2026-0001", false)]
    [InlineData("RE-2026-00012", "RE-2026-0001", false)]
    [InlineData("RE-2026-0001A", "RE-2026-0001", false)]
    [InlineData("RE-2026-0002", "RE-2026-0001", false)]
    [InlineData("RE-2026-000", "RE-2026-0001", false)]
    [InlineData("RE-2026-0001", "", false)]
    public void Identifier_matches_without_regard_to_white_space_and_case(string line, string value, bool expected)
    {
        var matches = ValueSearch.IdentifierMatcher(value);
        Assert.Equal(expected, matches(TextNormalization.Normalize(line)));
    }

    [Theory]
    [InlineData("USt-IdNr. DE123456789", "DE123456789", true)]
    [InlineData("DE123456789", "de123456789", true)]
    [InlineData("USt-IdNr.: DE 123 456 789", "DE123456789", true)]
    [InlineData("USt-IdNr.: DE 123 456 789", "DE123456789", true)]
    [InlineData("DE.123.456.789", "DE123456789", true)]
    [InlineData("D E 1 2 3 4 5 6 7 8 9", "DE123456789", true)]
    [InlineData("(DE123456789).", "DE123456789", true)]
    [InlineData("de123456789", "DE123456789", false)]
    [InlineData("DE. 123456789", "DE123456789", false)]
    [InlineData("DE-123456789", "DE123456789", false)]
    [InlineData("XDE123456789", "DE123456789", false)]
    [InlineData("0DE123456789", "DE123456789", false)]
    [InlineData("DE1234567890", "DE123456789", false)]
    [InlineData("DE123456789X", "DE123456789", false)]
    [InlineData("DE987654321", "DE123456789", false)]
    public void Vat_id_matches_in_upper_case_with_single_spaces_or_dots(string line, string value, bool expected)
    {
        Assert.Equal(expected, ValueSearch.ContainsVatId(TextNormalization.Normalize(line), value));
    }

    [Theory]
    [InlineData("IBAN DE02120300000000202051", "DE02120300000000202051", true)]
    [InlineData("IBAN: DE02 1203 0000 0000 2020 51", "DE02120300000000202051", true)]
    [InlineData("DE02 1203 0000 0000 2020 51 BIC BYLADEM1001", "DE02120300000000202051", true)]
    [InlineData("DE02 1203 0000 0000 2020 51", "DE02120300000000202051", true)]
    [InlineData("DE02120300000000202051", "de02 1203 0000 0000 2020 51", true)]
    [InlineData("IBAN:DE02120300000000202051.", "DE02120300000000202051", true)]
    [InlineData("de02120300000000202051", "DE02120300000000202051", false)]
    [InlineData("DE02.1203.0000.0000.2020.51", "DE02120300000000202051", false)]
    [InlineData("XDE02120300000000202051", "DE02120300000000202051", false)]
    [InlineData("1DE02120300000000202051", "DE02120300000000202051", false)]
    [InlineData("DE021203000000002020512", "DE02120300000000202051", false)]
    [InlineData("DE02120300000000202051X", "DE02120300000000202051", false)]
    [InlineData("DE89370400440532013000", "DE02120300000000202051", false)]
    public void Iban_matches_in_upper_case_with_single_spaces(string line, string value, bool expected)
    {
        Assert.Equal(expected, ValueSearch.ContainsIban(TextNormalization.Normalize(line), value));
    }

    [Theory]
    // Every form of 1190.00, with decimal comma or point and every grouping.
    [InlineData("1190,00", "1190.00", true)]
    [InlineData("1.190,00", "1190.00", true)]
    [InlineData("1 190,00", "1190.00", true)]
    [InlineData("1'190,00", "1190.00", true)]
    [InlineData("1190.00", "1190.00", true)]
    [InlineData("1,190.00", "1190.00", true)]
    [InlineData("1 190.00", "1190.00", true)]
    [InlineData("1'190.00", "1190.00", true)]
    [InlineData("1.190,-", "1190.00", true)]
    [InlineData("1190,-", "1190.00", true)]
    [InlineData("1 190,-", "1190.00", true)]
    [InlineData("1'190,-", "1190.00", true)]
    // Typographic variants are normalised first.
    [InlineData("1.190,–", "1190.00", true)]
    [InlineData("1 190,00", "1190.00", true)]
    [InlineData("1 190,00", "1190.00", true)]
    [InlineData("1’190.00", "1190.00", true)]
    // Surroundings: currency, labels, sign, punctuation.
    [InlineData("Summe 1.190,00 €", "1190.00", true)]
    [InlineData("EUR 1,190.00", "1190.00", true)]
    [InlineData("€1.190,00", "1190.00", true)]
    [InlineData("-1.190,00", "1190.00", true)]
    [InlineData("1.190,00-", "1190.00", true)]
    [InlineData("1.190,00", "-1190.00", true)]
    [InlineData("Betrag 1.190,00.", "1190.00", true)]
    [InlineData("Betrag 1.190,00, zahlbar", "1190.00", true)]
    [InlineData("11.190,00 und 1.190,00", "1190.00", true)]
    // A space is not a separator for the digit-before rule: adjacent amounts in a table row are found.
    [InlineData("1.000,00 190,00 1.190,00", "1190.00", true)]
    [InlineData("1.000,00 190,00 1.190,00", "190.00", true)]
    [InlineData("11 190,00", "190.00", true)]
    // No digit before, also not across a separator.
    [InlineData("11.190,00", "1190.00", false)]
    [InlineData("11190,00", "1190.00", false)]
    [InlineData("1.1190,00", "1190.00", false)]
    [InlineData("1,1190.00", "1190.00", false)]
    [InlineData("11'190.00", "1190.00", false)]
    [InlineData("1.190,00", "190.00", false)]
    [InlineData("1'190.00", "190.00", false)]
    // No digit after, also not after a further . or ,.
    [InlineData("1.190,001", "1190.00", false)]
    [InlineData("1.190,00.5", "1190.00", false)]
    [InlineData("1.190,00,5", "1190.00", false)]
    [InlineData("1.190,-5", "1190.00", false)]
    // Without two decimals, and other values.
    [InlineData("1190", "1190.00", false)]
    [InlineData("1.190", "1190.00", false)]
    [InlineData("1.190,0", "1190.00", false)]
    [InlineData("1.109,00", "1190.00", false)]
    [InlineData("1.190,-", "1190.50", false)]
    [InlineData("1.190,50", "1190.50", true)]
    [InlineData("1.234.567,89", "1234567.89", true)]
    [InlineData("1 234 567,89", "1234567.89", true)]
    [InlineData("1,234,567.89", "1234567.89", true)]
    [InlineData("1'234'567.89", "1234567.89", true)]
    [InlineData("1.234567,89", "1234567.89", false)]
    [InlineData("1.190,00", "1190.004", true)]
    [InlineData("0,00", "0", true)]
    public void Amount_matches_its_print_forms_bounded_by_digits(string line, string value, bool expected)
    {
        var amount = decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

        Assert.Equal(expected, ValueSearch.ContainsAmount(TextNormalization.Normalize(line), amount));
    }

    [Theory]
    [InlineData("1190.00", "1190,00|1.190,00|1 190,00|1'190,00|1190.00|1,190.00|1 190.00|1'190.00|1190,-|1.190,-|1 190,-|1'190,-")]
    [InlineData("-1190.5", "1190,50|1.190,50|1 190,50|1'190,50|1190.50|1,190.50|1 190.50|1'190.50")]
    [InlineData("12.3", "12,30|12.30")]
    [InlineData("100", "100,00|100.00|100,-")]
    [InlineData("1234567.89", "1234567,89|1.234.567,89|1 234 567,89|1'234'567,89|1234567.89|1,234,567.89|1 234 567.89|1'234'567.89")]
    public void Amount_forms_are_distinct_and_in_a_fixed_order(string value, string expected)
    {
        var amount = decimal.Parse(value, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        Assert.Equal(expected.Split('|'), PrintForms.Amount(amount));
    }

    [Theory]
    // Every form of 3 December 2026.
    [InlineData("03.12.2026", "2026-12-03", true)]
    [InlineData("3.12.2026", "2026-12-03", true)]
    [InlineData("03.12.26", "2026-12-03", true)]
    [InlineData("3.12.26", "2026-12-03", true)]
    [InlineData("2026-12-03", "2026-12-03", true)]
    [InlineData("03/12/2026", "2026-12-03", true)]
    [InlineData("3/12/2026", "2026-12-03", true)]
    [InlineData("12/03/2026", "2026-12-03", true)]
    [InlineData("12/3/2026", "2026-12-03", true)]
    [InlineData("3. Dezember 2026", "2026-12-03", true)]
    [InlineData("3. Dez. 2026", "2026-12-03", true)]
    [InlineData("03. Dezember 2026", "2026-12-03", true)]
    [InlineData("03. Dez. 2026", "2026-12-03", true)]
    [InlineData("3 December 2026", "2026-12-03", true)]
    [InlineData("December 3, 2026", "2026-12-03", true)]
    [InlineData("3 Dec 2026", "2026-12-03", true)]
    [InlineData("Dec 3, 2026", "2026-12-03", true)]
    [InlineData("03 December 2026", "2026-12-03", true)]
    [InlineData("December 03, 2026", "2026-12-03", true)]
    [InlineData("03 Dec 2026", "2026-12-03", true)]
    // Surroundings, and spaces and dashes that the normalisation unifies.
    [InlineData("Rechnungsdatum: 03.12.2026", "2026-12-03", true)]
    [InlineData("Datum:03.12.2026.", "2026-12-03", true)]
    [InlineData("3. Dezember 2026", "2026-12-03", true)]
    [InlineData("2026–12–03", "2026-12-03", true)]
    // No digit directly before or after.
    [InlineData("13.12.2026", "2026-12-03", false)]
    [InlineData("03.12.20261", "2026-12-03", false)]
    [InlineData("103.12.26", "2026-12-03", false)]
    [InlineData("12/03/20265", "2026-12-03", false)]
    [InlineData("13. Dezember 2026", "2026-12-03", false)]
    [InlineData("December 3, 20261", "2026-12-03", false)]
    // Other dates and spellings.
    [InlineData("03.12.2025", "2026-12-03", false)]
    [InlineData("3. dezember 2026", "2026-12-03", false)]
    [InlineData("3.Dezember 2026", "2026-12-03", false)]
    [InlineData("3. Dec 2026", "2026-12-03", false)]
    // Month names and abbreviations of other months.
    [InlineData("3. Mai 2026", "2026-05-03", true)]
    [InlineData("3.5.2026", "2026-05-03", true)]
    [InlineData("03.05.2026", "2026-05-03", true)]
    [InlineData("3 May 2026", "2026-05-03", true)]
    [InlineData("3. März 2026", "2026-03-03", true)]
    [InlineData("3 Mar 2026", "2026-03-03", true)]
    [InlineData("3. Sept. 2026", "2026-09-03", true)]
    [InlineData("Sep 3, 2026", "2026-09-03", true)]
    [InlineData("3. Jan. 2026", "2026-01-03", true)]
    [InlineData("3. Juli 2026", "2026-07-03", true)]
    [InlineData("3. Okt. 2026", "2026-10-03", true)]
    [InlineData("3 Oct 2026", "2026-10-03", true)]
    // The day and month orders overlap: 03/12/2026 is also 12 March 2026 in month-first order.
    [InlineData("03/12/2026", "2026-03-12", true)]
    public void Date_matches_its_print_forms_bounded_by_digits(string line, string value, bool expected)
    {
        var date = DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        Assert.Equal(expected, ValueSearch.ContainsDate(TextNormalization.Normalize(line), date));
    }

    [Fact]
    public void Month_names_are_twelve_constants_per_language()
    {
        Assert.All(
            [PrintForms.GermanMonths, PrintForms.GermanMonthAbbreviations, PrintForms.EnglishMonths, PrintForms.EnglishMonthAbbreviations],
            names => Assert.Equal(12, names.Distinct(StringComparer.Ordinal).Count()));
    }

    [Theory]
    [InlineData("DE02120300000000202051", true)]
    [InlineData("DE89370400440532013000", true)]
    [InlineData("GB82WEST12345698765432", true)]
    [InlineData("DE02120300000000202015", false)]
    [InlineData("DE89370400440532013001", false)]
    [InlineData("de02120300000000202051", false)]
    [InlineData("DE02 1203 0000 0000 2020 51", false)]
    [InlineData("D102120300000000202051", false)]
    [InlineData("DEX2120300000000202051", false)]
    [InlineData("DE0212030000000", false)]
    [InlineData("", false)]
    public void Iban_check_is_iso_7064_mod_97_10(string iban, bool expected)
    {
        Assert.Equal(expected, Iban.IsValid(iban));
    }

    [Theory]
    [InlineData("IBAN: DE89 3704 0044 0532 0130 00 BIC COBADEFFXXX", "DE89370400440532013000")]
    [InlineData("IBAN DE89370400440532013000", "DE89370400440532013000")]
    [InlineData("DE89 3704 0044 0532 0130 00 12", "DE89370400440532013000")]
    [InlineData("DE02120300000000202051 / DE89 3704 0044 0532 0130 00", "DE02120300000000202051|DE89370400440532013000")]
    [InlineData("DE02120300000000202051 DE89370400440532013000", "DE02120300000000202051|DE89370400440532013000")]
    [InlineData("DE89 3704 0044 0532 0130 00 DE02 1203 0000 0000 2020 51", "DE89370400440532013000|DE02120300000000202051")]
    [InlineData("GB82 WEST 1234 5698 7654 32", "GB82WEST12345698765432")]
    [InlineData("DE02120300000000202015", "")]
    [InlineData("XDE89370400440532013000", "")]
    [InlineData("DE893704004405320130001", "")]
    [InlineData("de89370400440532013000", "")]
    [InlineData("DE89.3704.0044.0532.0130.00", "")]
    [InlineData("Rechnung RE-2026-0001 vom 03.12.2026", "")]
    public void Iban_candidates_are_bounded_runs_that_pass_the_check(string line, string expected)
    {
        var candidates = ValueSearch.IbanCandidates(TextNormalization.Normalize(line));

        Assert.Equal(Split(expected), candidates.Select(x => x.Value));
    }

    [Theory]
    [InlineData("USt-IdNr. DE987654321", "DE123456789", "DE987654321")]
    [InlineData("USt-IdNr. DE 987 654 321", "DE123456789", "DE987654321")]
    [InlineData("USt-IdNr. DE.987.654.321", "DE123456789", "DE987654321")]
    [InlineData("DE123456789", "DE123456789", "DE123456789")]
    [InlineData("DE987654321 und DE123456789", "DE123456789", "DE987654321|DE123456789")]
    [InlineData("ATU87654321", "ATU12345678", "ATU87654321")]
    [InlineData("DEUTSCHLAND", "DE123456789", "")]
    [InlineData("de987654321", "DE123456789", "")]
    [InlineData("DE98765432", "DE123456789", "")]
    [InlineData("DE9876543210", "DE123456789", "")]
    [InlineData("XDE987654321", "DE123456789", "")]
    [InlineData("FR987654321", "DE123456789", "")]
    [InlineData("AT987654321", "ATU12345678", "")]
    // Inside an IBAN candidate: DE021203000 is DE and nine digits, but it starts the IBAN DE02120300000000202051.
    [InlineData("DE021203000 00000202051", "DE123456789", "")]
    [InlineData("IBAN DE02 1203 0000 0000 2020 51", "DE123456789", "")]
    public void Vat_id_candidates_have_the_prefix_and_pattern_of_the_value_outside_any_iban(string line, string value, string expected)
    {
        var candidates = ValueSearch.VatIdCandidates(TextNormalization.Normalize(line), value);

        Assert.Equal(Split(expected), candidates.Select(x => x.Value));
    }

    [Fact]
    public void Vat_id_in_an_invalid_iban_is_a_candidate()
    {
        // DE02120300000000202015 fails the check, so it is no IBAN candidate and does not hide the run inside it.
        var candidates = ValueSearch.VatIdCandidates("DE021203000 00000202015", "DE123456789");

        Assert.Equal(["DE021203000"], candidates.Select(x => x.Value));
    }

    private static string[] Split(string values) => values.Length == 0 ? [] : values.Split('|');
}
