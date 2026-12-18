using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Schematron;
using Raitung.Tests;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

/// <summary>
/// Opens, reads and validates the published Factur-X 1.10 example invoices and compares the result of each file with
/// a table under <c>Expected/</c>: the ZUGFeRD 2.6 examples from FeRD and the French examples from FNFE-MPE. The
/// examples are not in the repository: download a package from its publisher and import it with
/// <c>just import-factur-x-examples</c> or <c>just import-factur-x-fr-examples</c>. Without them a test is skipped.
/// </summary>
public sealed class FacturX110ExampleCorpusTests
{
    private const string UpdateVariable = "RAITUNG_UPDATE_FACTUR_X_EXAMPLES";

    private static readonly string s_repositoryRoot = FindRepositoryRoot();
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The ZUGFeRD 2.6 package: <c>NAME_fx.pdf</c> belongs to <c>NAME.xml</c>.</summary>
    private static readonly Corpus s_ferd = new("factur-x-1.10-examples", 130, "_fx.pdf", ".xml", "just import-factur-x-examples PACKAGE_ZIP");

    /// <summary>The French package: <c>NAME.pdf</c> belongs to <c>NAME_CII_Commentee.xml</c>, the same invoice with comments.</summary>
    private static readonly Corpus s_fnfe = new("factur-x-1.10-fr-examples", 204, ".pdf", "_CII_Commentee.xml", "just import-factur-x-fr-examples PACKAGE");

    private static string ReleaseDirectory => Path.Combine(s_repositoryRoot, ".tools", "rules", "factur-x-1.10");

    private static string CenDirectory => Path.Combine(s_repositoryRoot, ".tools", "rules", "cen-1.3.16");

    [Fact]
    public void Official_examples_open_read_and_validate_as_recorded() => AssertRecorded(s_ferd);

    [Fact]
    public void French_examples_open_read_and_validate_as_recorded() => AssertRecorded(s_fnfe);

    [Fact]
    public void Expected_tables_are_well_formed()
    {
        foreach (var corpus in new[] { s_ferd, s_fnfe })
        {
            var expected = ReadExpected(corpus);

            Assert.Equal(corpus.FileCount, expected.Count);
            Assert.All(expected.Values, row => Assert.Equal(6, row.Split('\t').Length));
        }
    }

    private static void AssertRecorded(Corpus corpus)
    {
        Assert.SkipUnless(Directory.Exists(corpus.Directory), $"Import the examples with {corpus.ImportCommand}.");
        Assert.SkipUnless(Directory.Exists(ReleaseDirectory) && Directory.Exists(CenDirectory), "Run just fetch-test-inputs for the Factur-X 1.10 and CEN rules.");
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = CenRules.FromDirectory(CenDirectory) });
        var release = new Dictionary<string, (XmlSchemaSet Schemas, SchematronSchema Rules)>(StringComparer.Ordinal);

        var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(corpus.Directory).Where(path => Path.GetExtension(path) is ".xml" or ".pdf"))
        {
            // macOS can return a decomposed name for a file that was written with a composed one.
            actual.Add(Path.GetFileName(path).Normalize(NormalizationForm.FormC), Row(corpus, path, validator, release));
        }

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            var header = File.Exists(corpus.ExpectedFile) ? File.ReadLines(corpus.ExpectedFile).TakeWhile(line => line.StartsWith('#')) : [];
            File.WriteAllText(corpus.ExpectedFile, string.Concat(header.Concat(actual.Select(row => $"{row.Key}\t{row.Value}")).Select(line => line + "\n")), s_utf8NoBom);
        }

        var expected = ReadExpected(corpus);
        var differences = expected.Keys.Union(actual.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Where(file => expected.GetValueOrDefault(file) != actual.GetValueOrDefault(file))
            .Select(file => $"  {file}: expected {expected.GetValueOrDefault(file) ?? "(no row)"}, got {actual.GetValueOrDefault(file) ?? "(no file)"}")
            .ToList();
        Assert.True(
            differences.Count == 0,
            $"Results differ from {corpus.ExpectedFile}; after an intended change run just update-factur-x-examples:{Environment.NewLine}{string.Join(Environment.NewLine, differences)}");
    }

    /// <summary>Columns: profile, container, embedded XML against the XML file of the same example, model, 1.09.2 verdict, 1.10 verdict.</summary>
    private static string Row(Corpus corpus, string path, InvoiceValidator validator, Dictionary<string, (XmlSchemaSet Schemas, SchematronSchema Rules)> release)
    {
        var document = InvoiceReader.Open(File.ReadAllBytes(path));
        var xml = document.Xml.ToArray();
        var profile = InvoiceProfiles.Find(document.SpecificationIdentifier);
        var name = ProfileName(profile);
        return string.Join('\t', name, document.AttachmentName ?? "xml", Embedded(corpus, path, xml), Model(document, xml), Verdict(validator.Validate(xml)),
            profile is null || profile == InvoiceProfiles.XRechnung ? "-" : Release110(name, xml, release));
    }

    private static string ProfileName(InvoiceProfile? profile) =>
        profile == InvoiceProfiles.Minimum ? "MINIMUM"
        : profile == InvoiceProfiles.BasicWl ? "BASIC-WL"
        : profile == InvoiceProfiles.Basic ? "BASIC"
        : profile == InvoiceProfiles.En16931 ? "EN16931"
        : profile == InvoiceProfiles.Extended ? "EXTENDED"
        : profile == InvoiceProfiles.XRechnung ? "XRECHNUNG"
        : "unknown";

    private static string Embedded(Corpus corpus, string path, byte[] xml)
    {
        if (!path.EndsWith(corpus.PdfSuffix, StringComparison.Ordinal) || path[..^corpus.PdfSuffix.Length] + corpus.XmlSuffix is var sibling && !File.Exists(sibling))
        {
            return "-";
        }

        var standalone = File.ReadAllBytes(path[..^corpus.PdfSuffix.Length] + corpus.XmlSuffix);
        return xml.AsSpan().SequenceEqual(standalone) ? "same bytes"
            : WithoutCarriageReturns(xml).SequenceEqual(WithoutCarriageReturns(standalone)) ? "same but line endings"
            : XmlCanonical.Lines(xml).SequenceEqual(XmlCanonical.Lines(standalone)) ? "same elements"
            : "different";

        static byte[] WithoutCarriageReturns(byte[] bytes) => [.. bytes.Where(value => value != (byte)'\r')];
    }

    /// <summary>The number of elements with text that reading and writing the model does not keep, or the read error.</summary>
    private static string Model(InvoiceDocument document, byte[] xml)
    {
        Invoice invoice;
        try
        {
            invoice = document.ReadInvoice();
        }
        catch (InvoiceReadException exception)
        {
            return $"not read: {exception.Message}";
        }

        var written = XmlCanonical.Lines(CiiWriter.ToBytes(invoice)).Select(Normalize).ToList();
        var lost = XmlCanonical.Lines(xml).Where(line => line.Contains(" = ", StringComparison.Ordinal)).Select(Normalize).Count(line => !written.Remove(line));
        return string.Create(CultureInfo.InvariantCulture, $"read, {lost} elements not kept");
    }

    /// <summary>Writes a number without trailing zeros, so 1.0000 and 1 compare equal.</summary>
    private static string Normalize(string line)
    {
        var separator = line.LastIndexOf(" = ", StringComparison.Ordinal);
        return separator >= 0 && decimal.TryParse(line.AsSpan(separator + 3), NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            ? string.Create(CultureInfo.InvariantCulture, $"{line.AsSpan(0, separator + 3)}{number / 1.000000000000000000000000000000m}")
            : line;
    }

    private static string Verdict(InvoiceValidationReport report)
    {
        var rules = report.Findings.Where(finding => finding.Severity == IssueSeverity.Error)
            .Select(finding => finding.RuleId ?? finding.Kind.ToString()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return report.Status switch
        {
            ValidationStatus.Valid => "Valid",
            ValidationStatus.NotCheckable => $"NotCheckable: {report.NotCheckableReason}",
            _ => $"{report.Status}: {string.Join(",", rules)}",
        };
    }

    private static string Release110(string profile, byte[] xml, Dictionary<string, (XmlSchemaSet Schemas, SchematronSchema Rules)> release)
    {
        if (!release.TryGetValue(profile, out var loaded))
        {
            var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
            schemas.Add(null, Path.Combine(ReleaseDirectory, "schema", profile, $"Factur-X_{profile.Replace("-", string.Empty, StringComparison.Ordinal)}.xsd"));
            loaded = (schemas, SchematronSchema.Load(Path.Combine(ReleaseDirectory, "schematron", $"FACTUR-X_{profile}.sch")));
            release.Add(profile, loaded);
        }

        var schemaErrors = 0;
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = loaded.Schemas };
        settings.ValidationEventHandler += (_, _) => schemaErrors++;
        using (var stream = new MemoryStream(xml))
        using (var reader = XmlReader.Create(stream, settings))
        {
            while (reader.Read())
            {
            }
        }

        if (schemaErrors > 0)
        {
            return "Invalid: schema";
        }

        var failed = loaded.Rules.Validate(XdmDocument.Load(xml)).Findings.Where(finding => finding.Outcome == SchematronOutcome.Error)
            .Select(finding => finding.Id ?? "rule").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return failed.Count == 0 ? "Valid" : $"Invalid: {string.Join(",", failed)}";
    }

    private static Dictionary<string, string> ReadExpected(Corpus corpus)
    {
        Assert.True(File.Exists(corpus.ExpectedFile), $"The expected table was not found: {corpus.ExpectedFile}");
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(corpus.ExpectedFile).Where(line => line.Length > 0 && !line.StartsWith('#')))
        {
            var separator = line.IndexOf('\t', StringComparison.Ordinal);
            Assert.True(separator > 0, $"Expected a file name and its columns: {line}");
            rows.Add(line[..separator], line[(separator + 1)..]);
        }

        return rows;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Raitung.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Raitung.slnx) was not found.");
    }

    /// <summary>An imported example package and how a hybrid PDF's file name maps to the XML file of the same example.</summary>
    private sealed record Corpus(string Name, int FileCount, string PdfSuffix, string XmlSuffix, string ImportCommand)
    {
        public string Directory => Path.Combine(s_repositoryRoot, ".tools", "corpora", Name);

        public string ExpectedFile => Path.Combine(s_repositoryRoot, "tests", "Raitung.Documents.Tests", "Expected", Name + ".tsv");
    }
}
