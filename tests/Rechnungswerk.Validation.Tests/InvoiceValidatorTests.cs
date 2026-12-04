using System.Text;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;
using Rechnungswerk.Pdf;
using Rechnungswerk.Pdf.Tests.Carriers;
using Rechnungswerk.Tests;

namespace Rechnungswerk.Validation.Tests;

/// <summary>The validator's flow and report, with the embedded rules only (no CEN rules needed).</summary>
public sealed class InvoiceValidatorTests
{
    private static readonly InvoiceValidator Validator = new();

    public static TheoryData<string> GeneratedNames => TestInvoices.GeneratedNames;

    public static TheoryData<string> CarrierNames => CarrierFactory.AcceptedNames;

    [Theory]
    [MemberData(nameof(GeneratedNames))]
    public void Generated_invoices_are_valid(string name)
    {
        var report = Validator.Validate(CiiWriter.ToBytes(TestInvoices.Generated[name]()));

        Assert.True(report.IsValid, Describe(report));
        Assert.Same(ValidationScenarios.FacturXEn16931, report.Scenario);
        Assert.Equal(InvoiceSyntax.Cii, report.Syntax);
        Assert.Equal(InvoiceProfiles.En16931.SpecificationIdentifier, report.SpecificationIdentifier);
        Assert.Equal([new RuleSetResult("Factur-X EN16931", "1.09.2", RuleSetState.Completed)], report.RuleSets);
        Assert.Empty(report.Notices);
    }

    [Fact]
    public void Minimum_totals_round_trip_without_a_line_net_total()
    {
        var minimum = TestInvoices.Minimum();
        var xml = CiiWriter.ToBytes(minimum);
        var report = Validator.Validate(xml);
        Assert.True(report.IsValid, Describe(report));
        var read = CiiReader.Read(xml);
        Assert.Null(read.Totals.LineNetTotal);
        Assert.Equal(minimum.Totals with { LineNetTotal = null }, read.Totals);
        Assert.Equal(xml, CiiWriter.ToBytes(read));
        Assert.Empty(Calculation.TotalsVerifier.Verify(read));
    }

    [Fact]
    public void The_full_fixture_is_valid()
    {
        var report = Validator.Validate(File.ReadAllBytes(TestInputs.FixturePath("full-en16931.xml")));

        Assert.True(report.IsValid, Describe(report));
    }

    [Theory]
    [MemberData(nameof(CarrierNames))]
    public void Hybrid_invoices_are_valid(string carrier)
    {
        var invoices = TestInvoices.Generated.Values.ToList();
        var index = CarrierFactory.Accepted.ToList().FindIndex(c => c.Name == carrier);
        var pdf = HybridPdf.Create(CarrierFactory.Get(carrier).Create(), invoices[index % invoices.Count]());

        var report = Validator.ValidatePdf(pdf);

        Assert.True(report.IsValid, Describe(report));
        Assert.Equal("factur-x.xml", report.AttachmentName);
        Assert.Same(ValidationScenarios.FacturXEn16931, report.Scenario);
    }

    [Fact]
    public void A_pdf_without_an_invoice_is_a_format_error()
    {
        var report = Validator.ValidatePdf(CarrierFactory.Simple());

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        var finding = Assert.Single(report.FormatFindings);
        Assert.Contains("no invoice attachment", finding.Message, StringComparison.Ordinal);
        Assert.Null(report.Scenario);
    }

    [Fact]
    public void Bytes_that_are_no_pdf_are_a_format_error()
    {
        var report = Validator.ValidatePdf(Encoding.ASCII.GetBytes("not a PDF"));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Single(report.FormatFindings);
    }

    [Fact]
    public void A_document_that_is_not_well_formed_is_a_format_error()
    {
        var report = Validator.Validate(Encoding.UTF8.GetBytes("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:x\"><a></rsm:CrossIndustryInvoice>"));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(IssueKind.Format, finding.Kind);
        Assert.NotNull(finding.LineNumber);
        Assert.Null(report.Syntax);
        Assert.Empty(report.RuleSets);
    }

    [Fact]
    public void A_document_with_a_DTD_is_a_format_error()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e \"boom\">]><x>&e;</x>";

        var report = Validator.Validate(Encoding.UTF8.GetBytes(xml));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Single(report.FormatFindings);
    }

    [Fact]
    public void A_root_element_that_is_no_invoice_is_a_format_error()
    {
        var report = Validator.Validate(Encoding.UTF8.GetBytes("<Order xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Order-2\"/>"));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Contains("Order", Assert.Single(report.FormatFindings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_specification_identifier_is_not_checkable_after_the_format_check()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown" });

        var report = Validator.Validate(xml);

        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.NoScenario, report.NotCheckableReason);
        Assert.Equal("urn:example:unknown", report.SpecificationIdentifier);
        Assert.Empty(report.Findings);
        Assert.Contains(report.Notices, n => n.Contains("urn:example:unknown", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_specification_identifier_still_gets_the_format_check()
    {
        var xml = Inject(CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown" }), "</rsm:ExchangedDocument>", "<ram:Bogus/>");

        var report = Validator.Validate(xml);

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.NotEmpty(report.FormatFindings);
        Assert.Equal("UN/CEFACT CII D16B XSD", report.FormatFindings[0].Source);
    }

    [Fact]
    public void A_schema_error_stops_the_validation()
    {
        var xml = Inject(CiiWriter.ToBytes(TestInvoices.Simple()), "</rsm:ExchangedDocument>", "<ram:Bogus/>");

        var report = Validator.Validate(xml);

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.NotEmpty(report.FormatFindings);
        Assert.Empty(report.BusinessRuleFindings);
        Assert.All(report.FormatFindings, f => Assert.Equal("Factur-X EN 16931 XSD", f.Source));
        Assert.Equal([new RuleSetResult("Factur-X EN16931", "1.09.2", RuleSetState.Skipped)], report.RuleSets);
    }

    [Fact]
    public void A_UBL_schema_error_stops_the_validation()
    {
        // KoSIT: xsd-invalid (cbc:TaxInclusiveAmount twice in the monetary total).
        var report = Validator.Validate(UblTestData("14-duplicate-header-total.xml"));

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Same(ValidationScenarios.XRechnungUblInvoice, report.Scenario);
        Assert.NotEmpty(report.FormatFindings);
        Assert.All(report.FormatFindings, f => Assert.Equal("OASIS UBL 2.1 Invoice XSD", f.Source));
        Assert.All(report.RuleSets, r => Assert.Equal(RuleSetState.Skipped, r.State));
    }

    [Fact]
    public void XRechnung_without_the_CEN_rules_is_not_checkable()
    {
        var report = Validator.Validate(UblTestData("01-valid.xml"));

        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
        Assert.Same(ValidationScenarios.XRechnungUblInvoice, report.Scenario);
        Assert.Equal(
            [new RuleSetResult("CEN EN 16931 UBL", null, RuleSetState.NotSupplied), new RuleSetResult("XRechnung UBL", "2.6.0", RuleSetState.Completed)],
            report.RuleSets);
        Assert.Contains(report.Notices, n => n.Contains("CEN EN 16931 UBL rules were not supplied", StringComparison.Ordinal));
    }

    [Fact]
    public void XRechnung_errors_are_found_without_the_CEN_rules()
    {
        // The M1 sample lacks the buyer reference (BT-10) and more that XRechnung requires.
        var xml = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = InvoiceProfiles.XRechnung.SpecificationIdentifier });

        var report = Validator.Validate(xml);

        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Same(ValidationScenarios.XRechnungCii, report.Scenario);
        Assert.Contains(report.Errors, f => f.RuleId == "BR-DE-15" && f.Source == "XRechnung CII" && f.Flag == "fatal");
        Assert.Equal(RuleSetState.NotSupplied, report.RuleSets[0].State);
    }

    [Fact]
    public void Saxon_compatibility_decides_negative_zero_and_is_noted()
    {
        // BR-Z-09 tests ../ram:CalculatedAmount = 0; Saxon does not take an untyped -0.00 as equal to 0.
        var xml = Replace(CiiWriter.ToBytes(TestInvoices.MultiRate()), "<ram:CalculatedAmount>0.00</ram:CalculatedAmount>", "<ram:CalculatedAmount>-0.00</ram:CalculatedAmount>");

        var saxon = Validator.Validate(xml);
        var specification = new InvoiceValidator(new InvoiceValidatorOptions { SaxonCompatible = false }).Validate(xml);

        Assert.Equal(ValidationStatus.Invalid, saxon.Status);
        Assert.Equal("BR-Z-09", Assert.Single(saxon.Errors).RuleId);
        var notice = Assert.Single(saxon.Notices);
        Assert.Contains("negative zero", notice, StringComparison.Ordinal);
        Assert.StartsWith("Factur-X EN16931: ", notice, StringComparison.Ordinal);

        Assert.True(specification.IsValid, Describe(specification));
        Assert.Empty(specification.Notices);
    }

    [Theory]
    [InlineData("fatal", null, IssueSeverity.Error)]
    [InlineData("error", null, IssueSeverity.Error)]
    [InlineData("warning", null, IssueSeverity.Warning)]
    [InlineData("warn", null, IssueSeverity.Warning)]
    [InlineData("information", null, IssueSeverity.Information)]
    [InlineData("info", null, IssueSeverity.Information)]
    [InlineData(null, null, IssueSeverity.Error)]
    [InlineData("Warning", null, IssueSeverity.Error)]
    [InlineData("unknown", null, IssueSeverity.Error)]
    [InlineData(null, "warn", IssueSeverity.Warning)]
    [InlineData(null, "info", IssueSeverity.Information)]
    [InlineData("warning", "error", IssueSeverity.Error)]
    [InlineData("information", "warning", IssueSeverity.Warning)]
    public void Severity_follows_the_KoSIT_report_stylesheet(string? flag, string? role, IssueSeverity expected) =>
        Assert.Equal(expected, InvoiceValidator.Level(flag, role));

    [Fact]
    public void Validation_is_thread_safe_and_deterministic()
    {
        var documents = TestInvoices.Generated.Values.Select(create => CiiWriter.ToBytes(create()))
            .Append(CiiTestData("04-wrong-totals.xml"))
            .Append(CiiTestData("13-code-lists.xml"))
            .Append(UblTestData("01-valid.xml"))
            .Append(UblTestData("13-code-lists.xml"))
            .ToList();
        var validator = new InvoiceValidator();
        var sequential = documents.Select(validator.Validate).ToList();

        var parallel = new InvoiceValidationReport[documents.Count * 8];
        Parallel.For(0, parallel.Length, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => parallel[i] = validator.Validate(documents[i % documents.Count]));

        for (var i = 0; i < parallel.Length; i++)
        {
            Assert.Equal(sequential[i % documents.Count], parallel[i]);
        }

        // The code list rules read the FeRD code database through document(): the shared cache served every thread.
        Assert.Equal(["FX-SCH-A-000555", "FX-SCH-A-000580", "FX-SCH-A-000613"], sequential[documents.Count - 3].Errors.Select(f => f.RuleId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Streams_give_the_same_report()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var pdf = HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Simple());

        Assert.Equal(Validator.Validate(xml), Validator.Validate(new MemoryStream(xml)));
        Assert.Equal(Validator.ValidatePdf(pdf), Validator.ValidatePdf(new MemoryStream(pdf)));
    }

    internal static byte[] CiiTestData(string file) => File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory("cii-testdata")!, file));

    internal static byte[] UblTestData(string file) => File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory("ubl-testdata")!, file));

    internal static byte[] Inject(byte[] xml, string before, string text) => Replace(xml, before, text + before);

    internal static byte[] Replace(byte[] xml, string search, string replacement)
    {
        var content = Encoding.UTF8.GetString(xml);
        var index = content.IndexOf(search, StringComparison.Ordinal);
        Assert.True(index >= 0 && content.IndexOf(search, index + 1, StringComparison.Ordinal) < 0, $"'{search}' must occur exactly once.");
        return Encoding.UTF8.GetBytes(content.Replace(search, replacement, StringComparison.Ordinal));
    }

    internal static string Describe(InvoiceValidationReport report) =>
        $"{report}{Environment.NewLine}{string.Join(Environment.NewLine, report.Findings.Concat<object>(report.RuleSets).Concat(report.Notices))}";
}
