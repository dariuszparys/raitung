using System.Text;
using Raitung.XRechnung;

namespace Raitung.Validation.Tests;

/// <summary>
/// The additional XRechnung checks on cash discount lines (BR-DE-18), the delivery postcode (BR-DE-12), third party
/// payment descriptions (BT-DEX-003) and the encoding (section 6.1).
/// </summary>
public sealed class XRechnungTextCheckTests
{
    private const string Discount = "#SKONTO#TAGE=14#PROZENT=2.00#";
    private const string Repeated = AdditionalChecks.ThirdPartyDescriptionRepeated;

    private static readonly InvoiceValidator KoSit = new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    [Theory]
    [InlineData("14 Tage netto", null)]
    [InlineData("  14 Tage netto, danach Mahnung  ", null)]
    [InlineData(Discount + "\n", null)]
    [InlineData(Discount + "&#13;\n", null)]
    [InlineData(Discount + "\n#SKONTO#TAGE=30#PROZENT=1.00#BASISBETRAG=100.00#\n  ", null)]
    [InlineData("Danke\n" + Discount + "\n  Bitte nennen Sie die Nummer.", null)]
    [InlineData(" " + Discount + "\n", 1)]
    [InlineData(Discount + " \n", 1)]
    [InlineData(Discount + "\n\t#SKONTO#TAGE=30#PROZENT=1.00#\n", 2)]
    public void White_space_around_a_cash_discount_line_is_reported(string terms, int? line)
    {
        foreach (var report in Both(terms: terms))
        {
            Assert.DoesNotContain(report.Findings, f => f.RuleId == "BR-DE-18");
            AssertValid(report);
            Assert.Equal(line is null ? [] : [AdditionalChecks.DiscountWhiteSpace], Findings(report));
            Assert.All(report.Findings.Where(f => f.Source == AdditionalChecks.Source), f =>
                Assert.StartsWith($"Line {line} of", f.Message, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_published_BR_DE_18_replaces_the_additional_finding()
    {
        foreach (var report in Both(terms: " #SKONTO#TAGE=14#PROZENT=2#\n"))
        {
            Assert.Contains(report.Errors, f => f.RuleId == "BR-DE-18");
            Assert.Empty(Findings(report));
        }
    }

    [Theory]
    [InlineData("DE", "10115", false)]
    [InlineData("DE", " 10115 ", false)]
    [InlineData("DE", "?", true)]
    [InlineData("DE", "1011", true)]
    [InlineData("DE", "D-10115", true)]
    [InlineData("DE", "１０１１５", true)]
    [InlineData("AT", "?", true)]
    [InlineData("AT", "- -", true)]
    [InlineData("AT", "1010", false)]
    [InlineData("GB", "SW1A 1AA", false)]
    [InlineData("AT", "unbekannt", false)]
    public void The_delivery_postcode_is_checked_as_far_as_its_format_is_known(string country, string postcode, bool reported)
    {
        foreach (var report in Both(country: country, postcode: postcode))
        {
            AssertValid(report);
            Assert.Equal(reported ? [AdditionalChecks.DeliveryPostcode] : [], Findings(report));
        }
    }

    [Fact]
    public void A_blank_delivery_postcode_is_left_to_BR_DE_11()
    {
        foreach (var report in Both(country: "DE", postcode: " "))
        {
            Assert.Contains(report.Errors, f => f.RuleId == "BR-DE-11");
            Assert.Empty(Findings(report));
        }
    }

    [Theory]
    [InlineData(new[] { "Pfand", "Porto" }, new string[0])]
    [InlineData(new[] { "Pfand", "Pfand" }, new[] { Repeated })]
    [InlineData(new[] { "Pfand", " Pfand ", "Pfand" }, new[] { Repeated, Repeated })]
    [InlineData(new[] { "Pfand", "pfand" }, new string[0])]
    [InlineData(new[] { " ", " " }, new[] { "BR-DEX-12", "BR-DEX-12" })]
    public void Repeated_third_party_descriptions_are_told_from_missing_ones(string[] descriptions, string[] expected)
    {
        var payments = string.Concat(descriptions.Select(d =>
            $"<cac:PrepaidPayment><cbc:ID>1</cbc:ID><cbc:PaidAmount currencyID=\"EUR\">10.00</cbc:PaidAmount><cbc:InstructionID>{d}</cbc:InstructionID></cac:PrepaidPayment>"));
        var due = 1190 + (10 * descriptions.Length);
        var xml = Read("ubl-generated");
        xml = InvoiceValidatorTests.Inject(xml, "<cac:TaxTotal>", payments);
        xml = InvoiceValidatorTests.Replace(xml, "<cbc:PayableAmount currencyID=\"EUR\">1190.00", $"<cbc:PayableAmount currencyID=\"EUR\">{due}.00");
        xml = InvoiceValidatorTests.Replace(xml, XRechnungInvoice.Profile.SpecificationIdentifier + "<", XRechnungInvoice.ExtensionSpecificationIdentifier + "<");

        var report = KoSit.Validate(xml);

        Assert.Empty(report.FormatFindings);
        Assert.Equal(expected, report.Findings.Where(f => f.RuleId is "BR-DEX-12" or "BR-DEX-09" || f.Source == AdditionalChecks.Source).Select(f => f.RuleId));
        if (!expected.Contains("BR-DEX-12"))
        {
            AssertValid(report);
        }
    }

    [Theory]
    [InlineData("utf-8", "UTF-8", false, true)]
    [InlineData("utf-8", "utf-8", true, true)]
    [InlineData("utf-8", null, false, true)]
    [InlineData("utf-8", null, true, true)]
    [InlineData("utf-16", "UTF-16", true, false)]
    [InlineData("utf-16", null, true, false)]
    [InlineData("utf-16BE", "UTF-16", true, false)]
    [InlineData("iso-8859-1", "ISO-8859-1", false, false)]
    [InlineData("us-ascii", "US-ASCII", false, false)]
    [InlineData("utf-8", "ucs-4", false, false)]
    public void The_encoding_is_taken_from_the_received_bytes(string encoding, string? declared, bool mark, bool utf8)
    {
        foreach (var corpus in new[] { "ubl-generated", "cii-generated" })
        {
            var text = Encoding.UTF8.GetString(Read(corpus)).TrimStart('\uFEFF');
            text = (declared is null ? "" : $"<?xml version=\"1.0\" encoding=\"{declared}\"?>\n") + text[text.IndexOf("?>", StringComparison.Ordinal)..][2..].TrimStart();
            var target = Encoding.GetEncoding(encoding);
            byte[] xml = [.. mark ? target.GetPreamble() : [], .. target.GetBytes(text)];

            var report = KoSit.Validate(xml);

            AssertValid(report);
            Assert.Equal(utf8 ? [] : [AdditionalChecks.EncodingNotUtf8], Findings(report));
            Assert.Equal(report, KoSit.Validate(new MemoryStream(xml)));
        }
    }

    [Fact]
    public void Every_spaced_discount_line_is_reported()
    {
        foreach (var report in Both(terms: $" {Discount}\nDanke\n{Discount} \n"))
        {
            Assert.Equal(["Line 1", "Line 3"], report.Findings.Where(f => f.RuleId == AdditionalChecks.DiscountWhiteSpace).Select(f => f.Message[..6]));
        }
    }

    [Fact]
    public void Descriptions_are_only_compared_in_the_extension()
    {
        const string payment = "<cac:PrepaidPayment><cbc:ID>1</cbc:ID><cbc:PaidAmount currencyID=\"EUR\">10.00</cbc:PaidAmount><cbc:InstructionID>Pfand</cbc:InstructionID></cac:PrepaidPayment>";

        var report = KoSit.Validate(InvoiceValidatorTests.Inject(Read("ubl-generated"), "<cac:TaxTotal>", payment + payment));

        Assert.Empty(report.FormatFindings);
        Assert.Empty(Findings(report));
    }

    [Fact]
    public void Factur_X_documents_are_not_checked_against_XRechnung()
    {
        var text = Encoding.UTF8.GetString(Raitung.Cii.CiiWriter.ToBytes(Raitung.Tests.TestInvoices.Simple())).Replace("encoding=\"utf-8\"", "encoding=\"utf-16\"", StringComparison.OrdinalIgnoreCase);
        byte[] xml = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)];

        var report = new InvoiceValidator().Validate(xml);

        Assert.True(report.IsValid, InvoiceValidatorTests.Describe(report));
        Assert.Empty(Findings(report));
    }

    private static void AssertValid(InvoiceValidationReport report)
    {
        Assert.Empty(report.Errors);
        if (TestInputs.Cen is not null)
        {
            Assert.True(report.IsValid, InvoiceValidatorTests.Describe(report));
        }
    }

    private static List<string?> Findings(InvoiceValidationReport report) =>
        report.Findings.Where(f => f.Source == AdditionalChecks.Source).Select(f => f.RuleId).ToList();

    private static byte[] Read(string corpus) => File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory(corpus)!, "xrechnung-simple.xml"));

    private static IEnumerable<InvoiceValidationReport> Both(string? terms = null, string? country = null, string? postcode = null)
    {
        var ubl = Read("ubl-generated");
        var cii = Read("cii-generated");
        if (terms is not null)
        {
            ubl = InvoiceValidatorTests.Inject(ubl, "<cac:TaxTotal>", $"<cac:PaymentTerms><cbc:Note>{terms}</cbc:Note></cac:PaymentTerms>");
            cii = InvoiceValidatorTests.Replace(cii, "<ram:SpecifiedTradePaymentTerms>", $"<ram:SpecifiedTradePaymentTerms><ram:Description>{terms}</ram:Description>");
        }

        if (postcode is not null)
        {
            ubl = Address(ubl, "<cac:Delivery>", "</cac:Delivery>", "<cac:DeliveryLocation><cac:Address><cbc:CityName>Wien</cbc:CityName><cbc:PostalZone>" + postcode
                + "</cbc:PostalZone><cac:Country><cbc:IdentificationCode>" + country + "</cbc:IdentificationCode></cac:Country></cac:Address></cac:DeliveryLocation></cac:Delivery>");
            cii = Address(cii, "<ram:ApplicableHeaderTradeDelivery>", "<ram:ApplicableHeaderTradeDelivery>", "<ram:ApplicableHeaderTradeDelivery><ram:ShipToTradeParty><ram:PostalTradeAddress><ram:PostcodeCode>" + postcode
                + "</ram:PostcodeCode><ram:CityName>Wien</ram:CityName><ram:CountryID>" + country + "</ram:CountryID></ram:PostalTradeAddress></ram:ShipToTradeParty>");
        }

        yield return Validate(ubl);
        yield return Validate(cii);

        static byte[] Address(byte[] xml, string group, string search, string replacement)
        {
            Assert.Contains(group, Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
            return InvoiceValidatorTests.Replace(xml, search, replacement);
        }

        static InvoiceValidationReport Validate(byte[] xml)
        {
            var report = KoSit.Validate(xml);
            Assert.Empty(report.FormatFindings);
            return report;
        }
    }
}
