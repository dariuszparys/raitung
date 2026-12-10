using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Ubl.Tests;

/// <summary>Compares the public Peppol validator with each independently compiled Saxon layer.</summary>
public sealed partial class PeppolBillingCorpusTests
{
    private const string Authored = "peppol-billing";
    private const string Cen = "CEN EN 16931 UBL";
    private const string Peppol = "Peppol BIS Billing UBL";
    private const string Specification = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";

    [Theory]
    [InlineData(false, "01-invoice.xml", "PB-2026-0001", "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0")]
    [InlineData(true, "02-credit-note-response.xml", "PB-CN-2026-0001", "urn:peppol:bis:billing_with_response")]
    public void The_committed_passing_documents_are_written_by_the_public_UBL_writer(bool creditNote, string file, string number, string process)
    {
        var sample = creditNote ? XRechnungInvoices.CreditNote() : XRechnungInvoices.Simple();
        var invoice = sample with
        {
            Number = number,
            SpecificationIdentifier = Specification,
            BusinessProcessType = process,
            Seller = sample.Seller with { ElectronicAddress = new Identifier("5790000000005", "0088") },
            Buyer = sample.Buyer with { ElectronicAddress = new Identifier("5790000000012", "0088") },
        };

        Assert.Equal(File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory(Authored)!, file)), UblWriter.ToBytes(invoice));
    }

    [Theory]
    [InlineData(PeppolBillingRelease.V3022, Authored, "3.0.22", "1.3.16")]
    [InlineData(PeppolBillingRelease.V310, "peppol-billing-3.1.0", "3.1.0", "1.3.17")]
    public void The_authored_invoices_match_each_Saxon_layer(PeppolBillingRelease release, string expectation, string version, string cenVersion)
    {
        var directory = TestInputs.CorpusDirectory(Authored);
        var reference = TestInputs.ExpectationFile(expectation);
        Assert.NotNull(directory);
        Assert.NotNull(reference);
        AssertReference(ValidateDocuments(directory, release, version), reference, version, cenVersion);
    }

    [Theory]
    [InlineData(PeppolBillingRelease.V3022, "peppol-examples", "3.0.22", "1.3.16")]
    [InlineData(PeppolBillingRelease.V310, "peppol-examples-3.1.0", "3.1.0", "1.3.17")]
    public void All_ten_upstream_examples_pass_both_layers_without_findings(PeppolBillingRelease release, string corpus, string version, string cenVersion)
    {
        var directory = TestInputs.CorpusDirectory(corpus);
        Assert.SkipWhen(directory is null, "Run just fetch-test-inputs.");
        var documents = ValidateDocuments(directory, release, version);
        Assert.Equal(10, documents.Length);
        Assert.All(documents, document =>
        {
            Assert.True(document.Report.IsValid, $"{document.Path}: {document.Report}");
            Assert.Empty(document.Report.Findings);
            Assert.Equal(
                [new RuleSetResult(Cen, cenVersion, RuleSetState.Completed), new RuleSetResult(Peppol, version, RuleSetState.Completed)],
                document.Report.RuleSets);
        });
        if (TestInputs.ExpectationFile(corpus) is { } reference)
        {
            AssertReference(documents, reference, version, cenVersion);
        }
    }

    private static (string Path, InvoiceValidationReport Report)[] ValidateDocuments(string directory, PeppolBillingRelease release, string version)
    {
        var rulesDirectory = Path.Combine(TestInputs.RepositoryRoot, ".tools", "rules", $"peppol-{version}");
        Assert.SkipUnless(Directory.Exists(rulesDirectory), $"Run just fetch-peppol-rules {version}.");
        var validator = new InvoiceValidator(new InvoiceValidatorOptions
        {
            Scenarios = ValidationScenarios.PeppolBilling,
            PeppolBillingRules = PeppolBillingRules.FromDirectory(rulesDirectory, release),
        });
        return Directory.GetFiles(directory, "*.xml").Order(StringComparer.Ordinal)
            .Select(path => (path, validator.Validate(File.ReadAllBytes(path)))).ToArray();
    }

    private static void AssertReference((string Path, InvoiceValidationReport Report)[] documents, string reference, string version, string cenVersion)
    {
        var files = documents.Select(document => document.Path).ToArray();
        var lines = File.ReadAllLines(reference);
        Assert.NotEmpty(files);
        Assert.Contains("# Input digest (sha256 over file names and contents): " + CorpusDigest(files), lines);
        var rows = lines.Where(line => line.Length > 0 && !line.StartsWith('#')).Select(line => line.Split('\t')).ToLookup(row => row[0], StringComparer.Ordinal);
        Assert.Equal(files.Select(Path.GetFileName), rows.Select(group => group.Key).Order(StringComparer.Ordinal));

        Assert.All(documents, document =>
        {
            var name = Path.GetFileName(document.Path);
            var expected = rows[name].ToLookup(row => row[1], StringComparer.Ordinal);
            var report = document.Report;
            Assert.True(report.FormatFindings.Count == 0, $"{name}: {report}");
            Assert.Equal(["cen-ubl", "peppol-ubl"], expected.Select(group => group.Key).Order(StringComparer.Ordinal));
            Assert.Equal([Cen, Peppol], report.RuleSets.Select(layer => layer.Name));
            Assert.All(report.BusinessRuleFindings, finding => Assert.True(finding.Source is Cen or Peppol, finding.ToString()));
            AssertLayer(name, expected["cen-ubl"], report.RuleSets[0], cenVersion, report);
            AssertLayer(name, expected["peppol-ubl"], report.RuleSets[1], version, report);
            var aborted = rows[name].Any(row => row[2] == "abort");
            var hasErrors = rows[name].Any(row => row[2] == "hit" && Severity(row[4]) == IssueSeverity.Error);
            var status = aborted ? ValidationStatus.NotCheckable : hasErrors ? ValidationStatus.Invalid : ValidationStatus.Valid;
            Assert.True(status == report.Status, $"{name}: {report}");
            Assert.Equal(aborted ? NotCheckableReason.RuleErrors : null, report.NotCheckableReason);
        });
    }

    private static void AssertLayer(string file, IEnumerable<string[]> rows, RuleSetResult layer, string version, InvoiceValidationReport report)
    {
        var findings = report.BusinessRuleFindings.Where(finding => finding.Source == layer.Name).ToList();
        var state = Assert.Single(rows, row => row[2] is "run" or "abort");
        Assert.Equal(version, layer.Version);
        if (state[2] == "abort")
        {
            Assert.Equal(RuleSetState.CompletedWithErrors, layer.State);
            Assert.Contains(findings, finding => finding.Outcome == FindingOutcome.Error && finding.ErrorCode == state[3]);
            return;
        }

        Assert.True(layer.State == RuleSetState.Completed, $"{file}, {layer.Name}: {report}");
        var expected = rows.Where(row => row[2] == "hit").Select(row => $"{row[3]}|{row[4]}|{Severity(row[4])}|{row[5]}").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected.Length, int.Parse(state[3], CultureInfo.InvariantCulture));
        var actual = findings.Select(finding =>
            $"{finding.RuleId}|{finding.Flag}|{finding.Severity}|{NamespaceQualifier().Replace(finding.Location ?? string.Empty, string.Empty)}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(expected.SequenceEqual(actual), $"{file}, {layer.Name}\nSaxon: {string.Join("\n", expected)}\nRaitung: {string.Join("\n", actual)}");
    }

    private static IssueSeverity Severity(string flag) => flag switch
    {
        "warning" => IssueSeverity.Warning,
        "information" => IssueSeverity.Information,
        _ => IssueSeverity.Error,
    };

    private static string CorpusDigest(string[] files)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            digest.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(file) + "\0"));
            digest.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return Convert.ToHexStringLower(digest.GetHashAndReset());
    }

    [GeneratedRegex(@"Q\{[^}]*\}|(?<=[/@])[\w.-]+:", RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceQualifier();
}
