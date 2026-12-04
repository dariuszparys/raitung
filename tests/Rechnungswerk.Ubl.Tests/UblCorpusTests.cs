using Rechnungswerk.Validation;
using Rechnungswerk.Validation.Tests;
using Rechnungswerk.XRechnung;

namespace Rechnungswerk.Ubl.Tests;

/// <summary>
/// The reader against UBL written by others: the CEN examples, the XRechnung test suite, the M3 test data, random and
/// mutated documents. Every document is read, written again, and, with the CEN rules, validated before and after.
/// </summary>
public sealed class UblCorpusTests
{
    /// <summary>Corpora of documents that are valid or meant to be: every one must read, and keep its verdict.</summary>
    public static TheoryData<string> CuratedCorpora => new("ubl-xr-testsuite", "ubl-cen-examples");

    /// <summary>
    /// Corpora of rule test data, random and mutated documents: they may lack required terms or break the XSD, and a
    /// rewrite may drop what made them invalid, so only a valid document must stay valid.
    /// </summary>
    public static TheoryData<string> OtherCorpora => new("ubl-testdata", "ubl-random", "ubl-xr-mutants");

    private static readonly InvoiceValidator s_formatOnly = new(new InvoiceValidatorOptions { Scenarios = ValidationScenarios.KoSit });

    [Theory]
    [MemberData(nameof(CuratedCorpora))]
    public void Every_document_reads_and_is_written_back_schema_valid(string corpus)
    {
        foreach (var (file, xml) in Documents(corpus))
        {
            Assert.Empty(s_formatOnly.Validate(xml).FormatFindings);
            Invoice invoice;
            try
            {
                invoice = UblReader.Read(xml);
            }
            catch (InvoiceReadException exception)
            {
                Assert.Fail($"{file}: {exception.Message}");
                throw;
            }

            var rewritten = UblWriter.ToBytes(invoice);
            var report = s_formatOnly.Validate(rewritten);
            Assert.True(report.FormatFindings.Count == 0, $"{file}: {string.Join("; ", report.FormatFindings)}");
            Assert.Equal(invoice, UblReader.Read(rewritten));
        }
    }

    [Theory]
    [MemberData(nameof(CuratedCorpora))]
    public void Rewritten_documents_keep_their_verdict(string corpus)
    {
        var documents = Documents(corpus);
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var validator = Validator();

        var deviations = new List<string>();
        var compared = 0;
        foreach (var (file, xml) in documents)
        {
            var invoice = UblReader.Read(xml);
            if (invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
            {
                continue;
            }

            var before = validator.Validate(xml);
            var after = validator.Validate(UblWriter.ToBytes(invoice));
            compared++;
            if (before.Status != after.Status || before.Scenario != after.Scenario)
            {
                deviations.Add($"  {file}: before {before}, after {after}; errors after: {string.Join("; ", after.Errors.Take(3))}");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{corpus}: {compared} of {documents.Count} documents compared (XRechnung extension documents excluded).");
        Assert.True(deviations.Count == 0, $"{corpus}: {deviations.Count} verdicts changed by a rewrite:{Environment.NewLine}{string.Join(Environment.NewLine, deviations)}");
    }

    [Theory]
    [MemberData(nameof(OtherCorpora))]
    public void Other_documents_read_or_fail_with_a_read_exception_and_valid_ones_stay_valid(string corpus)
    {
        var validator = TestInputs.Cen is null ? null : Validator();
        var read = 0;
        foreach (var (file, xml) in Documents(corpus))
        {
            Invoice invoice;
            try
            {
                invoice = UblReader.Read(xml);
            }
            catch (InvoiceReadException)
            {
                continue;
            }

            read++;
            var rewritten = UblWriter.ToBytes(invoice);
            Assert.Equal(invoice, UblReader.Read(rewritten));
            var extension = invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier;
            if (validator is not null && !extension && validator.Validate(xml).IsValid)
            {
                var after = validator.Validate(rewritten);
                Assert.True(after.IsValid, $"{file}: valid before the rewrite, after: {after}; {string.Join("; ", after.Errors.Take(3))}");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{corpus}: {read} documents read.");
    }

    private static InvoiceValidator Validator() =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    private static List<(string File, byte[] Xml)> Documents(string corpus)
    {
        var directory = TestInputs.CorpusDirectory(corpus);
        Assert.SkipWhen(directory is null, $"The corpus {corpus} is not available; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");
        return Directory.GetFiles(directory!, "*.xml", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileName(path), File.ReadAllBytes(path)))
            .ToList();
    }
}
