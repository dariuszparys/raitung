using System.Globalization;
using System.Text;

namespace Raitung.Pdf.Tests;

/// <summary>
/// Runs <see cref="HybridPdf.CheckConsistency(byte[])"/> over the public sample files fetched into
/// <c>.tools/corpora/hybrid-samples/</c> and compares each file's status, not-checkable reason and finding IDs with
/// <c>Expected/hybrid-samples.tsv</c>. Skipped when the corpus has not been fetched. It writes the results with the
/// report's notices to <c>eng/out/hybrid-samples.tsv</c>, and with <c>RAITUNG_UPDATE_HYBRID_SAMPLES=1</c>
/// (<c>just update-hybrid-samples</c>) it rewrites the expected table, keeping its leading comment lines.
/// </summary>
public sealed class HybridSampleCorpusTests(ITestOutputHelper output)
{
    private const string UpdateVariable = "RAITUNG_UPDATE_HYBRID_SAMPLES";
    private const int ExpectedFileCount = 104;

    private static readonly string s_repositoryRoot = FindRepositoryRoot();
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static string CorpusDirectory => Path.Combine(s_repositoryRoot, ".tools", "corpora", "hybrid-samples");

    private static string ExpectedFile => Path.Combine(s_repositoryRoot, "tests", "Raitung.Pdf.Tests", "Expected", "hybrid-samples.tsv");

    private static string OutputFile => Path.Combine(s_repositoryRoot, "eng", "out", "hybrid-samples.tsv");

    [Fact]
    public void The_metadata_of_public_hybrid_samples_never_contradicts_their_invoice()
    {
        Assert.SkipWhen(!Directory.Exists(CorpusDirectory), $"The hybrid PDF sample corpus is not in {CorpusDirectory}; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");

        var statuses = Directory.GetFiles(CorpusDirectory, "*.pdf", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .ToDictionary(path => Path.GetFileName(path), path => HybridPdf.CheckMetadata(File.ReadAllBytes(path)).Status);

        // Eight files have an identifier outside InvoiceProfiles: seven XRechnung 1.2 and 2.1, one early Factur-X BASIC.
        Assert.Equal(ExpectedFileCount, statuses.Count);
        Assert.Equal(8, statuses.Values.Count(x => x == PdfMetadataStatus.Incomplete));
        Assert.Equal(ExpectedFileCount - 8, statuses.Values.Count(x => x == PdfMetadataStatus.Consistent));
    }

    [Fact]
    public void Check_consistency_of_public_hybrid_samples()
    {
        Assert.SkipWhen(!Directory.Exists(CorpusDirectory), $"The hybrid PDF sample corpus is not in {CorpusDirectory}; run eng/fetch-test-inputs.sh (just fetch-test-inputs).");

        var files = Directory.GetFiles(CorpusDirectory, "*.pdf", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(files);

        var actual = new SortedDictionary<string, Row>(StringComparer.Ordinal);
        var notices = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in files)
        {
            var fileName = Path.GetFileName(path);
            PdfConsistencyReport report;
            try
            {
                report = HybridPdf.CheckConsistency(File.ReadAllBytes(path));
            }
            catch (HybridPdfException exception)
            {
                // One unreadable file must not hide the results of the others, nor which file it was.
                errors.Add(fileName, exception.Message);
                continue;
            }

            var row = new Row(report.Status, report.NotCheckableReason?.ToString() ?? string.Empty, string.Join(",", report.Findings.Select(x => x.Id)));
            actual.Add(fileName, row);
            notices.Add(fileName, string.Join(" ", report.Notices));
            if (row.Status != PdfConsistencyStatus.Consistent || row.FindingIds.Length > 0 || notices[fileName].Length > 0)
            {
                output.WriteLine($"{fileName}\t{row}\t{notices[fileName]}");
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Checked {files.Count} files: {Count(PdfConsistencyStatus.Consistent)} Consistent, {Count(PdfConsistencyStatus.Inconsistent)} Inconsistent, {Count(PdfConsistencyStatus.NotCheckable)} NotCheckable, {errors.Count} not readable."));

        WriteResults(actual, notices, errors);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Assert.True(errors.Count == 0, $"Not rewriting {ExpectedFile}: {string.Join("; ", errors.Select(x => $"{x.Key}: {x.Value}"))}");
            WriteExpected(actual);
        }

        Assert.True(File.Exists(ExpectedFile), $"The expected status file was not found: {ExpectedFile}");
        var expected = ReadExpected();

        var differences = new List<string>();
        foreach (var (fileName, message) in errors)
        {
            differences.Add($"  {fileName}: CheckConsistency threw: {message}");
        }

        foreach (var (fileName, expectedRow) in expected)
        {
            if (errors.ContainsKey(fileName))
            {
                continue;
            }

            if (!actual.TryGetValue(fileName, out var actualRow))
            {
                differences.Add($"  missing file: {fileName} (expected {expectedRow.Describe()})");
            }
            else if (actualRow != expectedRow)
            {
                var notice = notices[fileName].Length > 0 ? $" ({notices[fileName]})" : string.Empty;
                differences.Add($"  {fileName}: expected {expectedRow.Describe()}, got {actualRow.Describe()}{notice}");
            }
        }

        foreach (var (fileName, actualRow) in actual)
        {
            if (!expected.ContainsKey(fileName))
            {
                differences.Add($"  unexpected file: {fileName} (got {actualRow.Describe()})");
            }
        }

        Assert.True(
            differences.Count == 0,
            $"Public hybrid sample results differ from {ExpectedFile} (columns: status, reason, finding IDs); after an intended change run just update-hybrid-samples:{Environment.NewLine}{string.Join(Environment.NewLine, differences)}");

        int Count(PdfConsistencyStatus status) => actual.Values.Count(x => x.Status == status);
    }

    [Fact]
    public void Expected_status_table_is_well_formed()
    {
        Assert.True(File.Exists(ExpectedFile), $"The expected status file was not found: {ExpectedFile}");
        var expected = ReadExpected();
        Assert.Equal(ExpectedFileCount, expected.Count);
    }

    [Theory]
    [InlineData("Avoir_FR_type381_BASIC.pdf", 8)]
    [InlineData("Facture_DOM_BASICWL.pdf", 10)]
    [InlineData("Facture_DOM_MINIMUM.pdf", 8)]
    [InlineData("Facture_FR_BASICWL.pdf", 10)]
    [InlineData("Facture_FR_MINIMUM.pdf", 8)]
    [InlineData("Facture_UE_BASICWL.pdf", 10)]
    [InlineData("Facture_UE_MINIMUM.pdf", 8)]
    public void Contact_icons_leave_fully_readable_invoice_values_on_page_one(string fileName, int fields)
    {
        Assert.SkipWhen(!Directory.Exists(CorpusDirectory), "Fetch the hybrid PDF samples with just fetch-test-inputs.");
        var pdf = File.ReadAllBytes(Path.Combine(CorpusDirectory, fileName));
        var report = HybridPdf.CheckConsistency(pdf);
        var selected = HybridPdf.CheckConsistencyWithXmp(pdf);

        Assert.Equal("factur-x.xml", selected.AttachmentName);
        Assert.Equal(report, selected.Report);
        Assert.True(report.IsConsistent);
        Assert.Equal([1], report.UnresolvedGlyphPages);
        Assert.Single(report.Notices);
        Assert.Equal(fields, report.Checks.Count);
        Assert.All(report.Checks, check =>
        {
            Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome);
            Assert.Equal(1, check.Page);
        });
    }

    /// <summary>The measurement table for people: the expected table's columns, then the notices (or the exception).</summary>
    private static void WriteResults(
        SortedDictionary<string, Row> actual,
        Dictionary<string, string> notices,
        SortedDictionary<string, string> errors)
    {
        var rows = actual.Select(x => (Name: x.Key, Line: $"{x.Value}\t{notices[x.Key]}"))
            .Concat(errors.Select(x => (Name: x.Key, Line: $"Error\t\t\t{x.Value}")))
            .OrderBy(x => x.Name, StringComparer.Ordinal);
        var table = new StringBuilder("file\tstatus\treason\tfinding_ids\tnotices\n");
        foreach (var (name, line) in rows)
        {
            table.Append(name).Append('\t').Append(line.ReplaceLineEndings(" ")).Append('\n');
        }

        Directory.CreateDirectory(Path.GetDirectoryName(OutputFile)!);
        File.WriteAllText(OutputFile, table.ToString(), s_utf8NoBom);
    }

    private static void WriteExpected(SortedDictionary<string, Row> actual)
    {
        var table = new StringBuilder();
        if (File.Exists(ExpectedFile))
        {
            foreach (var line in File.ReadLines(ExpectedFile).TakeWhile(x => x.StartsWith('#')))
            {
                table.Append(line).Append('\n');
            }
        }

        foreach (var (fileName, row) in actual)
        {
            table.Append(fileName).Append('\t').Append(row.ToString()).Append('\n');
        }

        File.WriteAllText(ExpectedFile, table.ToString(), s_utf8NoBom);
    }

    private static Dictionary<string, Row> ReadExpected()
    {
        var result = new Dictionary<string, Row>(StringComparer.Ordinal);
        string? previous = null;
        var lineNumber = 0;

        foreach (var line in File.ReadLines(ExpectedFile))
        {
            lineNumber++;
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var where = $"{ExpectedFile}:{lineNumber}";
            var columns = line.Split('\t');
            Assert.True(columns.Length == 4, $"{where}: expected 4 tab-separated columns (file, status, reason, finding IDs), got {columns.Length}.");

            var fileName = columns[0];
            Assert.True(fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase), $"{where}: '{fileName}' does not end with .pdf.");
            Assert.True(
                previous is null || StringComparer.Ordinal.Compare(previous, fileName) < 0,
                $"{where}: '{fileName}' is not strictly after '{previous}' in ordinal order.");
            previous = fileName;

            var status = ParseName<PdfConsistencyStatus>(columns[1], where);
            if (status == PdfConsistencyStatus.NotCheckable)
            {
                ParseName<PdfConsistencyNotCheckableReason>(columns[2], where);
            }
            else
            {
                Assert.True(columns[2].Length == 0, $"{where}: a {status} file has no not-checkable reason, got '{columns[2]}'.");
            }

            if (columns[3].Length > 0)
            {
                foreach (var id in columns[3].Split(','))
                {
                    Assert.True(
                        id.StartsWith("PDF-", StringComparison.Ordinal)
                            && (id.EndsWith("-NOTFOUND", StringComparison.Ordinal) || id.EndsWith("-MISMATCH", StringComparison.Ordinal)),
                        $"{where}: '{id}' is not a finding ID such as PDF-BT-84-MISMATCH.");
                }
            }

            result.Add(fileName, new Row(status, columns[2], columns[3]));
        }

        return result;
    }

    /// <summary>Parses an enum member by its exact name; <see cref="Enum.TryParse{TEnum}(string, out TEnum)"/> also takes numbers and lists.</summary>
    private static TEnum ParseName<TEnum>(string text, string where)
        where TEnum : struct, Enum
    {
        Assert.True(
            Enum.TryParse<TEnum>(text, ignoreCase: false, out var value) && Enum.IsDefined(value) && string.Equals(value.ToString(), text, StringComparison.Ordinal),
            $"{where}: '{text}' is not a {typeof(TEnum).Name}.");
        return value;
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

    /// <summary>One file's result as the table records it; the reason and the finding IDs are empty when there are none.</summary>
    private readonly record struct Row(PdfConsistencyStatus Status, string Reason, string FindingIds)
    {
        public override string ToString() => $"{Status}\t{Reason}\t{FindingIds}";

        /// <summary>The row for a failure message, without tabs.</summary>
        public string Describe() => $"{Status} (reason: {(Reason.Length > 0 ? Reason : "none")}; findings: {(FindingIds.Length > 0 ? FindingIds : "none")})";
    }
}
