using System.Globalization;
using System.Text;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Validation.Tests;

/// <summary>
/// The additional warning for a positive amount due (BT-115) without a due date (BT-9) and payment terms (BT-20),
/// next to the published BR-CO-25 of the rule sets that have it.
/// </summary>
public sealed class PaymentTermsCheckTests
{
    private const string Missing = AdditionalChecks.PaymentTermsMissing;
    private const string Published = "BR-CO-25";

    private const string UblDate = "<cbc:DueDate>2027-01-02</cbc:DueDate>";
    private const string CiiDate = "<ram:DueDateDateTime><udt:DateTimeString format=\"102\">20270102</udt:DateTimeString></ram:DueDateDateTime>";

    private static readonly InvoiceValidator KoSit = new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
    private static readonly InvoiceValidator Release1092 = new(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });
    private static readonly InvoiceValidator Release110 = new(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V110 });

    /// <summary>Whether BT-9 and BT-20 are given, the amount due of the 1190.00 invoice and whether a finding is expected.</summary>
    public static TheoryData<bool, bool, string, bool> Cases => new()
    {
        { true, false, "1190.00", false },
        { false, true, "1190.00", false },
        { true, true, "1190.00", false },
        { false, false, "1190.00", true },
        { false, false, "0.00", false },
        { false, false, "-10.00", false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void XRechnung_gets_one_warning_in_both_syntaxes_and_stays_valid(bool date, bool terms, string due, bool expected)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        foreach (var xml in new[] { Ubl(date, terms ? "14 Tage netto" : null, due), Cii(InvoiceProfiles.XRechnung, date, terms ? "14 Tage netto" : null, due) })
        {
            var report = KoSit.Validate(xml);

            Assert.True(report.IsValid, InvoiceValidatorTests.Describe(report));
            Assert.Equal(expected ? [Missing] : [], PaymentFindings(report));
            Assert.Equal(["CEN EN 16931 " + Name(report), "XRechnung " + Name(report)], report.RuleSets.Select(r => r.Name));
        }

        static string Name(InvoiceValidationReport report) => report.Syntax == InvoiceSyntax.Cii ? "CII" : "UBL";
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Factur_X_keeps_the_published_finding_and_never_gets_both(bool date, bool terms, string due, bool expected)
    {
        foreach (var profile in new[] { InvoiceProfiles.BasicWl, InvoiceProfiles.Basic, InvoiceProfiles.En16931, InvoiceProfiles.Extended })
        {
            var xml = Cii(profile, date, terms ? "14 Tage netto" : null, due);
            var with1092 = Release1092.Validate(xml);
            var with110 = Release110.Validate(xml);

            // Only EXTENDED has the rule in 1.09.2, as an error. In 1.10 all four have it, as a warning.
            var rejected = expected && profile == InvoiceProfiles.Extended;
            Assert.True(with1092.IsValid != rejected, InvoiceValidatorTests.Describe(with1092));
            Assert.True(with110.IsValid, InvoiceValidatorTests.Describe(with110));
            Assert.Equal(!expected ? [] : [rejected ? Published : Missing], PaymentFindings(with1092));
            Assert.Equal(expected ? [Published] : [], PaymentFindings(with110));
        }
    }

    [Fact]
    public void The_finding_names_its_source_and_points_to_the_amount_due()
    {
        var report = Release1092.Validate(Cii(InvoiceProfiles.En16931, date: false, terms: null, "1190.00"));

        var finding = Assert.Single(report.Findings, f => f.Source == AdditionalChecks.Source);
        Assert.Same(finding, report.Findings[^1]);
        Assert.Equal(Missing, finding.RuleId);
        Assert.Equal(IssueKind.BusinessRule, finding.Kind);
        Assert.Equal(IssueSeverity.Warning, finding.Severity);
        Assert.Equal(FindingOutcome.Failed, finding.Outcome);
        Assert.Contains("DuePayableAmount", finding.Location, StringComparison.Ordinal);
        Assert.NotNull(finding.LineNumber);
        Assert.NotNull(finding.LinePosition);
        Assert.DoesNotContain(report.RuleSets, r => r.Name == AdditionalChecks.Source);
    }

    [Fact]
    public void MINIMUM_has_neither_term_and_gets_no_finding()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Minimum());

        foreach (var report in new[] { Release1092.Validate(xml), Release110.Validate(xml) })
        {
            Assert.Same(ValidationScenarios.FacturXMinimum, report.Scenario);
            Assert.Empty(PaymentFindings(report));
        }
    }

    [Fact]
    public void Blank_terms_count_as_missing()
    {
        // The published BR-CO-25 of 1.10 accepts a blank description, so the additional check reports it.
        var cii = Cii(InvoiceProfiles.En16931, date: false, "  ", "1190.00");

        Assert.Equal([Missing], PaymentFindings(Release1092.Validate(cii)));
        Assert.Equal([Missing], PaymentFindings(Release110.Validate(cii)));
        Assert.Equal([Missing], PaymentFindings(KoSit.Validate(Ubl(date: false, "  ", "1190.00"))));
    }

    [Fact]
    public void A_mandate_reference_alone_is_no_payment_term()
    {
        var xml = InvoiceValidatorTests.Inject(
            Cii(InvoiceProfiles.En16931, date: false, terms: null, "1190.00"),
            "<ram:SpecifiedTradeSettlementHeaderMonetarySummation>",
            "<ram:SpecifiedTradePaymentTerms><ram:DirectDebitMandateID>MANDATE-1</ram:DirectDebitMandateID></ram:SpecifiedTradePaymentTerms>");

        Assert.Equal([Missing], PaymentFindings(Release1092.Validate(xml)));
    }

    [Theory]
    [InlineData("xrechnung-simple.xml")]
    [InlineData("xrechnung-credit-note.xml")]
    public void A_UBL_due_date_in_the_payment_means_counts(string file)
    {
        var creditNote = file == "xrechnung-credit-note.xml";
        var text = Read("ubl-generated", file);
        text = creditNote
            ? Swap(Swap(text, "<cac:PaymentTerms>", "</cac:PaymentTerms>", ""), "<cbc:PayableAmount currencyID=\"EUR\">", "</cbc:PayableAmount>", "<cbc:PayableAmount currencyID=\"EUR\">248.15</cbc:PayableAmount>")
            : Swap(text, "<cbc:DueDate>", "</cbc:DueDate>", "");
        const string code = "<cbc:PaymentMeansCode>58</cbc:PaymentMeansCode>";

        var without = KoSit.Validate(Encoding.UTF8.GetBytes(text));
        var with = KoSit.Validate(Encoding.UTF8.GetBytes(text.Replace(code, code + "<cbc:PaymentDueDate>2027-01-02</cbc:PaymentDueDate>", StringComparison.Ordinal)));

        Assert.Empty(without.FormatFindings);
        Assert.Empty(with.FormatFindings);
        Assert.Equal([Missing], PaymentFindings(without));
        Assert.Empty(PaymentFindings(with));
    }

    [Theory]
    [InlineData("false()", new[] { Published })]
    [InlineData("xs:decimal('x') = 1", new[] { Published, Missing })]
    public void Only_an_evaluated_BR_CO_25_replaces_the_additional_finding(string test, string[] expected)
    {
        var rules = Encoding.UTF8.GetBytes($"""
            <schema xmlns="http://purl.oclc.org/dsdl/schematron" queryBinding="xslt2">
              <ns prefix="xs" uri="http://www.w3.org/2001/XMLSchema"/>
              <pattern><rule context="/*"><assert id="BR-CO-25" flag="fatal" test="{test}">BR-CO-25</assert></rule></pattern>
            </schema>
            """);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions
        {
            CenRules = CenRules.FromSchematron(new MemoryStream(rules), new MemoryStream(rules)),
            Scenarios = ValidationScenarios.KoSit,
        });

        Assert.Equal(expected, PaymentFindings(validator.Validate(Ubl(date: false, terms: null, "1190.00"))));
    }

    [Fact]
    public void No_check_runs_without_a_scenario_or_after_a_format_error()
    {
        var unknown = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown", PaymentDueDate = null, PaymentTerms = null });
        var broken = InvoiceValidatorTests.Inject(Cii(InvoiceProfiles.En16931, date: false, terms: null, "1190.00"), "</rsm:ExchangedDocument>", "<ram:Bogus/>");

        Assert.Empty(Release1092.Validate(unknown).Findings);
        Assert.Empty(Release1092.Validate(broken).BusinessRuleFindings);
    }

    private static IEnumerable<string?> PaymentFindings(InvoiceValidationReport report) =>
        report.Findings.Where(f => f.RuleId is Published or Missing).Select(f => f.RuleId);

    private static byte[] Ubl(bool date, string? terms, string due)
    {
        var text = Swap(Read("ubl-generated", "xrechnung-simple.xml"), "<cbc:DueDate>", "</cbc:DueDate>", date ? UblDate : "");
        if (terms is not null)
        {
            text = text.Replace("</cac:PaymentMeans>", "</cac:PaymentMeans>" + $"<cac:PaymentTerms><cbc:Note>{terms}</cbc:Note></cac:PaymentTerms>", StringComparison.Ordinal);
        }

        return Encoding.UTF8.GetBytes(Swap(text, "<cbc:PayableAmount", "</cbc:PayableAmount>",
            $"<cbc:PrepaidAmount currencyID=\"EUR\">{Prepaid(due)}</cbc:PrepaidAmount><cbc:PayableAmount currencyID=\"EUR\">{due}</cbc:PayableAmount>"));
    }

    private static byte[] Cii(InvoiceProfile profile, bool date, string? terms, string due)
    {
        var text = profile == InvoiceProfiles.XRechnung
            ? Read("cii-generated", "xrechnung-simple.xml")
            : Encoding.UTF8.GetString(CiiWriter.ToBytes(ForProfile(profile)));
        var description = terms is null ? "" : $"<ram:Description>{terms}</ram:Description>";
        var group = !date && terms is null ? "" : $"<ram:SpecifiedTradePaymentTerms>{description}{(date ? CiiDate : "")}</ram:SpecifiedTradePaymentTerms>";
        text = Swap(text, "<ram:SpecifiedTradePaymentTerms>", "</ram:SpecifiedTradePaymentTerms>", group);
        return Encoding.UTF8.GetBytes(Swap(text, "<ram:DuePayableAmount>", "</ram:DuePayableAmount>",
            $"<ram:TotalPrepaidAmount>{Prepaid(due)}</ram:TotalPrepaidAmount><ram:DuePayableAmount>{due}</ram:DuePayableAmount>"));
    }

    private static Invoice ForProfile(InvoiceProfile profile)
    {
        // The profiles below EN 16931 have no seller contact, and BASIC WL has no lines.
        var invoice = TestInvoices.Simple();
        return invoice with
        {
            SpecificationIdentifier = profile.SpecificationIdentifier,
            Seller = invoice.Seller with { Contact = null },
            PaymentInstructions = null,
            Lines = profile == InvoiceProfiles.BasicWl ? [] : invoice.Lines,
        };
    }

    private static string Prepaid(string due) =>
        (1190.00m - decimal.Parse(due, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);

    private static string Read(string corpus, string file) => File.ReadAllText(Path.Combine(TestInputs.CorpusDirectory(corpus)!, file));

    /// <summary>Replaces the only element between two tags, including the tags.</summary>
    private static string Swap(string text, string start, string end, string replacement)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        var to = text.IndexOf(end, StringComparison.Ordinal);
        Assert.True(from >= 0 && to > from && text.LastIndexOf(start, StringComparison.Ordinal) == from, $"'{start}' must occur exactly once.");
        return string.Concat(text.AsSpan(0, from), replacement, text.AsSpan(to + end.Length));
    }
}
