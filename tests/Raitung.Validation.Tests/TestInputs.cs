namespace Raitung.Validation.Tests;

/// <summary>
/// The oracle corpora and expectations (tests/oracle, or .tools for the fetched ones) and the CEN rules, which are
/// EUPL-1.2 and only present after eng/fetch-cen-rules.sh.
/// </summary>
internal static class TestInputs
{
    private static readonly Lazy<CenRules?> s_cen = new(() =>
        Directory.Exists(CenDirectory) ? CenRules.FromDirectory(CenDirectory) : null);

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string CenDirectory => Path.Combine(RepositoryRoot, ".tools", "rules", "cen-1.3.16");

    /// <summary>The CEN rules of release 1.3.16, loaded once, or <see langword="null"/> when not fetched.</summary>
    public static CenRules? Cen => s_cen.Value;

    public static string CenMissingMessage =>
        $"The CEN EN 16931 rules (EUPL-1.2, not in the repository) are not in {CenDirectory}; run eng/fetch-cen-rules.sh (just fetch-cen-rules).";

    public static readonly string[] Corpora =
    [
        "cii-testdata", "cii-random", "cii-generated", "cii-xr-testsuite", "cii-xr-mutants", "cii-cen-examples",
        "ubl-testdata", "ubl-random", "ubl-generated", "ubl-xr-testsuite", "ubl-xr-mutants", "ubl-cen-examples",
    ];

    public static string KositScenarios => Path.Combine(RepositoryRoot, ".tools", "oracle", "kosit", "config", "scenarios.xml");

    /// <summary>The fixtures for what Factur-X 1.10 changes; their expectations hold the verdicts of both Mustang versions.</summary>
    public static readonly string[] FacturXReleaseCorpora = ["cii-facturx-1.10", "cii-facturx-1.10-receipt", "cii-facturx-1.10-pricing"];

    public static string? CorpusDirectory(string corpus) =>
        corpus == "cii-facturx-1.10-receipt"
            ? Path.Combine(RepositoryRoot, "tests", "Raitung.Documents.Tests", "Fixtures", "factur-x-1.10")
            : new[] { Path.Combine(RepositoryRoot, "tests", "oracle", "corpora", corpus), Path.Combine(RepositoryRoot, ".tools", "corpora", corpus) }
                .FirstOrDefault(Directory.Exists);

    public static string? ExpectationFile(string corpus) =>
        new[] { Path.Combine(RepositoryRoot, "tests", "oracle", "expected", corpus + ".tsv"), Path.Combine(RepositoryRoot, ".tools", "oracle", "expected", corpus + ".tsv") }
            .FirstOrDefault(File.Exists);

    /// <summary>The KoSIT validator's result for one document: verdict, scenario name and schema verdict.</summary>
    public sealed record KositRow(string File, string Verdict, string Scenario, string Schema);

    /// <summary>The rows of rule set <c>kosit</c>: file, kosit, kosit, verdict, scenario, xsd-valid|xsd-invalid.</summary>
    public static List<KositRow> KositRows(string expectationFile) =>
        File.ReadLines(expectationFile)
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('\t'))
            .Where(columns => columns[1] == "kosit")
            .Select(columns => new KositRow(columns[0], columns[3], columns[4], columns[5]))
            .ToList();

    /// <summary>Mustang's result for one document: verdict, the profile it detected and schema verdict.</summary>
    public sealed record MustangRow(string File, string Verdict, string Profile, string Schema);

    /// <summary>The rows of one Mustang version: file, mustang-version, mustang, valid|invalid, profile, xsd-valid|xsd-invalid.</summary>
    public static List<MustangRow> MustangRows(string expectationFile, string version) =>
        File.ReadLines(expectationFile)
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('\t'))
            .Where(columns => columns[1] == "mustang-" + version)
            .Select(columns => new MustangRow(columns[0], columns[3], columns[4], columns[5]))
            .ToList();

    public static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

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
}
