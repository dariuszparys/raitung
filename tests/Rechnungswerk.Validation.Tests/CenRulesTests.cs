using System.IO.Compression;
using System.Text;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;
using Rechnungswerk.Pdf;
using Rechnungswerk.Pdf.Tests.Carriers;
using Rechnungswerk.Tests;
using static Rechnungswerk.Validation.Tests.InvoiceValidatorTests;

namespace Rechnungswerk.Validation.Tests;

/// <summary>
/// Loading the CEN EN 16931 rules (EUPL-1.2, fetched by eng/fetch-cen-rules.sh) and what they add: complete XRechnung
/// and EN 16931 verdicts, and the custom levels of the KoSIT scenarios. Skipped without the rules.
/// </summary>
public sealed class CenRulesTests
{
    public static TheoryData<string> GeneratedNames => TestInvoices.GeneratedNames;

    private static string Preprocessed(string syntax) =>
        Path.Combine(TestInputs.CenDirectory, syntax, "schematron", "preprocessed", $"EN16931-{syntax.ToUpperInvariant()}-validation-preprocessed.sch");

    private static InvoiceValidator WithCen(ValueList<ValidationScenario>? scenarios = null) =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = scenarios ?? ValidationScenarios.Default });

    [Fact]
    public void The_fetched_release_is_recognised()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        Assert.True(TestInputs.Cen.HasCii && TestInputs.Cen.HasUbl);
        Assert.Equal(CenRules.TestedVersion, TestInputs.Cen.CiiVersion);
        Assert.Equal(CenRules.TestedVersion, TestInputs.Cen.UblVersion);
    }

    [Fact]
    public void The_rules_load_from_archives_and_single_files()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntryFromFile(Preprocessed("cii"), "schematron/preprocessed/EN16931-CII-validation-preprocessed.sch");
            zip.CreateEntryFromFile(Path.Combine(TestInputs.CenDirectory, "cii", "schematron", "EN16931-CII-validation.sch"), "schematron/EN16931-CII-validation.sch");
        }

        archive.Position = 0;
        var fromArchive = CenRules.FromArchives(archive, null);
        Assert.Equal(CenRules.TestedVersion, fromArchive.CiiVersion);
        Assert.False(fromArchive.HasUbl);

        using var ubl = File.OpenRead(Preprocessed("ubl"));
        var fromFile = CenRules.FromSchematron(null, ubl);
        Assert.Equal(CenRules.TestedVersion, fromFile.UblVersion);
        Assert.False(fromFile.HasCii);

        // Only CII rules: a UBL XRechnung document still lacks its CEN rules.
        var report = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = fromArchive }).Validate(UblTestData("01-valid.xml"));
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
    }

    [Fact]
    public void Missing_or_empty_inputs_are_refused()
    {
        var empty = Directory.CreateTempSubdirectory("rechnungswerk-cen-").FullName;
        try
        {
            Assert.Throws<FileNotFoundException>(() => CenRules.FromDirectory(empty));
            Assert.Throws<ArgumentException>(() => CenRules.FromSchematron(null, null));
            using var archive = new MemoryStream();
            using (new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            {
            }

            archive.Position = 0;
            Assert.Throws<InvalidDataException>(() => CenRules.FromArchives(archive, null));
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public void Another_release_is_accepted_and_noted()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var changed = File.ReadAllBytes(Preprocessed("ubl")).Concat(Encoding.UTF8.GetBytes("<!-- changed -->\n")).ToArray();
        var rules = CenRules.FromSchematron(null, new MemoryStream(changed));
        Assert.Null(rules.UblVersion);

        var report = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = rules }).Validate(UblTestData("01-valid.xml"));

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal(new RuleSetResult("CEN EN 16931 UBL", null, RuleSetState.Completed), report.RuleSets[0]);
        Assert.Contains(report.Notices, n => n.Contains("not the tested release 1.3.16", StringComparison.Ordinal));
    }

    [Fact]
    public void XRechnung_with_the_CEN_rules_is_valid()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var report = WithCen().Validate(UblTestData("01-valid.xml"));

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal(
            [new RuleSetResult("CEN EN 16931 UBL", "1.3.16", RuleSetState.Completed), new RuleSetResult("XRechnung UBL", "2.6.0", RuleSetState.Completed)],
            report.RuleSets);
        Assert.Empty(report.Notices);
    }

    [Theory]
    [MemberData(nameof(GeneratedNames))]
    public void Generated_invoices_are_valid_in_the_KoSIT_EN16931_scenario(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var report = WithCen(ValidationScenarios.KoSit).Validate(CiiWriter.ToBytes(TestInvoices.Generated[name]()));

        Assert.True(report.IsValid, Describe(report));
        Assert.Same(ValidationScenarios.En16931Cii, report.Scenario);
        Assert.Equal([new RuleSetResult("CEN EN 16931 CII", "1.3.16", RuleSetState.Completed)], report.RuleSets);
    }

    [Fact]
    public void A_hybrid_invoice_is_valid_in_the_KoSIT_EN16931_scenario()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        var report = WithCen(ValidationScenarios.KoSit).ValidatePdf(HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Full()));

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal("factur-x.xml", report.AttachmentName);
    }

    [Fact]
    public void A_rule_error_makes_the_document_not_checkable()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        // Two BT-106 and BT-109 elements (allowed by the D16B schema): the CEN rules do arithmetic on a sequence of
        // two, XPTY0004 in Saxon (the KoSIT validator reports a processing error) and here.
        var report = WithCen(ValidationScenarios.KoSit).Validate(CiiTestData("14-duplicate-header-total.xml"));

        Assert.Empty(report.FormatFindings);
        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RuleErrors, report.NotCheckableReason);
        var error = report.Findings.First(f => f.Outcome == FindingOutcome.Error);
        Assert.Equal("XPTY0004", error.ErrorCode);
        Assert.Equal(IssueSeverity.Error, error.Severity);
        Assert.NotNull(error.RuleId);
        Assert.Equal(RuleSetState.CompletedWithErrors, Assert.Single(report.RuleSets).State);
    }

    [Fact]
    public void Rule_errors_take_precedence_over_failed_rules()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        // As XRechnung: the CEN rules raise errors, the XRechnung rules fail (no buyer reference and more).
        var xml = Replace(CiiTestData("14-duplicate-header-total.xml"), "<ram:ID>urn:cen.eu:en16931:2017</ram:ID>", $"<ram:ID>{InvoiceProfiles.XRechnung.SpecificationIdentifier}</ram:ID>");

        var report = WithCen().Validate(xml);

        Assert.Same(ValidationScenarios.XRechnungCii, report.Scenario);
        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RuleErrors, report.NotCheckableReason);
        Assert.Equal([RuleSetState.CompletedWithErrors, RuleSetState.Completed], report.RuleSets.Select(r => r.State));
        Assert.Contains(report.Findings, f => f is { Outcome: FindingOutcome.Error, Source: "CEN EN 16931 CII" });
        Assert.Contains(report.Findings, f => f is { Outcome: FindingOutcome.Failed, Severity: IssueSeverity.Error, Source: "XRechnung CII" });
    }

    [Fact]
    public void A_custom_level_raises_a_warning_to_an_error()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        // UBL-CR-646 (a sub invoice line) is a CEN warning; the XRechnung scenarios make it an error.
        var text = Encoding.UTF8.GetString(UblTestData("01-valid.xml"));
        var xml = Encoding.UTF8.GetBytes(text.Insert(
            text.IndexOf("</cac:InvoiceLine>", StringComparison.Ordinal),
            "<cac:SubInvoiceLine><cbc:ID>1.1</cbc:ID><cbc:LineExtensionAmount currencyID=\"EUR\">0.00</cbc:LineExtensionAmount><cac:Item><cbc:Name>Part</cbc:Name></cac:Item></cac:SubInvoiceLine>"));
        var en16931 = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(xml).Replace(
            "<cbc:CustomizationID>" + InvoiceProfiles.XRechnung.SpecificationIdentifier + "</cbc:CustomizationID>",
            "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>",
            StringComparison.Ordinal));

        var xrechnung = WithCen().Validate(xml);
        var plain = WithCen().Validate(en16931);

        Assert.Same(ValidationScenarios.XRechnungUblInvoice, xrechnung.Scenario);
        Assert.Equal(ValidationStatus.Invalid, xrechnung.Status);
        var raised = Assert.Single(xrechnung.Errors);
        Assert.Equal(("UBL-CR-646", "warning"), (raised.RuleId, raised.Flag));

        Assert.Same(ValidationScenarios.En16931UblInvoice, plain.Scenario);
        Assert.True(plain.IsValid, Describe(plain));
        Assert.Equal(IssueSeverity.Warning, plain.Findings.Single(f => f.RuleId == "UBL-CR-646").Severity);
    }

    [Fact]
    public void A_custom_level_lowers_an_error()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        // The KoSIT validator accepts this extension invoice although a CEN rule with flag fatal fails.
        var report = WithCen().Validate(UblTestData("19-xr-extension-third-party-payment.xml"));

        Assert.True(report.IsValid, Describe(report));
        Assert.Same(ValidationScenarios.XRechnungExtensionUblInvoice, report.Scenario);
        Assert.Contains(report.Findings, f => f.Flag == "fatal" && f.Severity != IssueSeverity.Error && report.Scenario!.CustomLevels.ContainsKey(f.RuleId!));
    }
}
