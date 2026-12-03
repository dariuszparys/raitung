using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SchematronSpike.Schematron;

namespace SchematronSpike;

/// <summary>
/// Puts the results of the spike next to the raw output of the oracles (see oracle/oracle.sh).
/// Per file the set of rule ID, severity and location is compared, not just the set of IDs,
/// because mistakes in "first matching rule" only show in count and location.
/// </summary>
public static partial class Comparison
{
    private static readonly XNamespace Svrl = "http://purl.oclc.org/dsdl/svrl";
    private static readonly XNamespace Rep = "http://www.xoev.de/de/validator/varl/1";
    private const string NoId = "(no id)";
    private const string NoFlag = "no flag";
    private const string Recommendation = "(recommendation)";

    /// <summary>A hit in the common form. Severity is each oracle's own scale.</summary>
    private sealed record Hit(string Id, string Severity, string Location) : IComparable<Hit>
    {
        public int CompareTo(Hit? other) => string.CompareOrdinal(ToString(), other?.ToString());

        public override string ToString() => $"{Id} [{Severity}] {Location}";
    }

    /// <summary>Result of one side for one file: hits, or abort with an error code, or not comparable.</summary>
    private sealed record Outcome(List<Hit> Hits, string? Aborted = null, string? NotComparable = null);

    private sealed record Column(string Title, string Oracle, Func<string, Outcome> Spike, Func<string, Outcome> Reference);

    public static int Run(string set, string xmlDirectory)
    {
        var root = Directory.GetCurrentDirectory();
        var output = Path.Combine(root, "out", set);
        var cen = Schema.Load(Path.Combine(root, ".tools/cen-1.3.16/schematron/preprocessed/EN16931-CII-validation-preprocessed.sch"));
        var ferd = Schema.Load(Path.Combine(root, ".tools/mustang/res/schematron/ZF_250/FACTUR-X_EN16931.sch"));
        var xr = Schema.Load(Path.Combine(root, ".tools/xr-schematron/schematron/cii/XRechnung-CII-validation.sch"));
        foreach (var schema in new[] { cen, ferd, xr })
        {
            if (schema.Errors.Count > 0)
            {
                Console.Error.WriteLine($"{Path.GetFileName(schema.File)}: {schema.Errors.Count} expressions not loadable; the comparison would be incomplete.");
                return 1;
            }
        }

        var files = Directory.GetFiles(xmlDirectory, "*.xml").Order(StringComparer.Ordinal).ToList();
        var spikeCen = new Dictionary<string, List<Finding>>();
        var spikeFerd = new Dictionary<string, List<Finding>>();
        var spikeXr = new Dictionary<string, List<Finding>>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var document = XDocument.Load(file, LoadOptions.PreserveWhitespace);
            spikeCen[name] = Runner.Run(cen, document);
            spikeFerd[name] = Runner.Run(ferd, document);
            spikeXr[name] = Runner.Run(xr, document);
        }

        clock.Stop();

        var kositLog = File.Exists(Path.Combine(output, "kosit/log.txt")) ? File.ReadAllText(Path.Combine(output, "kosit/log.txt")) : "";
        var kositXrLog = File.Exists(Path.Combine(output, "kosit-xr/log.txt")) ? File.ReadAllText(Path.Combine(output, "kosit-xr/log.txt")) : "";
        var columns = new List<Column>
        {
            new("CEN, SVRL", "Saxon-HE 12.8 with the CEN XSL from the KoSIT bundle",
                n => FromFindings(spikeCen[n], f => f ?? NoFlag),
                n => FromSvrl(Path.Combine(output, "svrl-cen", n + ".svrl.xml"), Path.Combine(output, "svrl-cen", n + ".errors.txt"))),
            new("CEN, KoSIT report", "KoSIT validator 1.6.3, scenario oracle/scenarios-en16931-cii.xml",
                n => FromFindings(spikeCen[n], ReportLevel),
                n => FromKositReport(Path.Combine(output, "kosit", n + "-report.xml"), kositLog, n)),
            new("FeRD, SVRL", "Saxon-HE 12.8 with the FeRD XSLT from the Mustang JAR",
                n => FromFindings(spikeFerd[n], f => f ?? NoFlag),
                n => FromSvrl(Path.Combine(output, "svrl-ferd", n + ".svrl.xml"), Path.Combine(output, "svrl-ferd", n + ".errors.txt"))),
            new("FeRD, Mustang", "Mustang-CLI 2.26.0, --action validate",
                n => FromFindings(spikeFerd[n], f => f == "warning" ? "warning" : "error"),
                n => FromMustang(Path.Combine(output, "mustang", n + ".xml"))),
            new("XRechnung, SVRL", "Saxon-HE 12.8 with the XRechnung XSL (CII) from the KoSIT bundle",
                n => FromFindings(spikeXr[n], f => f ?? NoFlag),
                n => FromSvrl(Path.Combine(output, "svrl-xr", n + ".svrl.xml"), Path.Combine(output, "svrl-xr", n + ".errors.txt"))),
            new("CEN + XRechnung, KoSIT official", "KoSIT validator 1.6.3 with the official configuration 2026-08-31",
                n => FromFindingsForScenario(Path.Combine(output, "kosit-xr", n + "-report.xml"), spikeCen[n], spikeXr[n]),
                n => FromKositReport(Path.Combine(output, "kosit-xr", n + "-report.xml"), kositXrLog, n, withRecommendation: true)),
        };

        var names = files.Select(f => Path.GetFileNameWithoutExtension(f)!).ToList();
        var markdown = new StringBuilder();
        var mismatches = 0;

        markdown.AppendLine($"## All rules, per file ({set})");
        markdown.AppendLine();
        markdown.AppendLine($"Loaded and executed: CEN {cen.AssertCount} checks in {cen.RuleCount} rules, FeRD EN16931 {ferd.AssertCount} checks in {ferd.RuleCount} rules, XRechnung (CII) {xr.AssertCount} checks in {xr.RuleCount} rules. ");
        markdown.AppendLine("Cell: number of hits (rule ID, severity, location), spike/oracle. ✓ means: both sets are identical. In the last column the recommendation of the validator (accept/reject) counts as one more hit.");
        markdown.AppendLine();
        markdown.AppendLine("| File | " + string.Join(" | ", columns.Select(c => c.Title)) + " |");
        markdown.AppendLine("|---|" + string.Concat(columns.Select(_ => "---|")));
        var details = new StringBuilder();
        foreach (var name in names)
        {
            var cells = new List<string>();
            foreach (var column in columns)
            {
                var spike = column.Spike(name);
                var reference = column.Reference(name);
                var (cell, equal, detail) = Judge(spike, reference);
                cells.Add(cell);
                if (!equal)
                {
                    mismatches++;
                    details.AppendLine($"- **{name}**, {column.Title}: {detail}");
                }
            }

            markdown.AppendLine($"| {name} | " + string.Join(" | ", cells) + " |");
        }

        markdown.AppendLine();
        markdown.AppendLine(mismatches == 0 ? "No deviation." : $"**{mismatches} deviations:**");
        markdown.AppendLine();
        markdown.Append(details);
        markdown.AppendLine();

        foreach (var (title, selectionFile, column) in new[]
                 {
                     ("Selected CEN rules", "selection-cen.txt", columns[0]),
                     ("Selected FeRD rules", "selection-ferd.txt", columns[2]),
                     ("Selected XRechnung rules", "selection-xr.txt", columns[4]),
                 })
        {
            var selectionPath = Path.Combine(root, selectionFile);
            if (!File.Exists(selectionPath))
            {
                continue;
            }

            var selected = File.ReadLines(selectionPath).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0).ToList();
            markdown.AppendLine($"## {title} ({set})");
            markdown.AppendLine();
            markdown.AppendLine($"Oracle: {column.Oracle}. Cell: severity and number of hits when spike and oracle agree; \"–\" means: fired on neither side; \"abort\" means: runtime error on both sides; \"no flag\" means: fired, the rule carries no severity.");
            markdown.AppendLine();
            markdown.AppendLine("| Rule | " + string.Join(" | ", names.Select(n => n.Split('-')[0])) + " |");
            markdown.AppendLine("|---|" + string.Concat(names.Select(_ => "---|")));
            foreach (var id in selected)
            {
                var row = new List<string>();
                foreach (var name in names)
                {
                    var spike = column.Spike(name);
                    var reference = column.Reference(name);
                    if (spike.Aborted is not null || reference.Aborted is not null)
                    {
                        row.Add(spike.Aborted is not null && reference.Aborted is not null ? "abort" : "**≠**");
                        continue;
                    }

                    var mine = spike.Hits.Where(h => h.Id == id).Order().ToList();
                    var theirs = reference.Hits.Where(h => h.Id == id).Order().ToList();
                    if (!mine.SequenceEqual(theirs))
                    {
                        row.Add($"**≠** S:{mine.Count} O:{theirs.Count}");
                    }
                    else
                    {
                        row.Add(mine.Count == 0 ? "–" : mine.Count == 1 ? mine[0].Severity : $"{mine[0].Severity} ×{mine.Count}");
                    }
                }

                markdown.AppendLine($"| {id} | " + string.Join(" | ", row) + " |");
            }

            markdown.AppendLine();
        }

        var target = Path.Combine(output, "comparison.md");
        File.WriteAllText(target, markdown.ToString());
        Console.WriteLine(markdown.ToString());
        var summary = $"{names.Count} files × {columns.Count} oracle outputs = {names.Count * columns.Count} comparisons, {mismatches} deviations. "
            + $"Spike: {clock.ElapsedMilliseconds} ms for all three rule sets ({clock.ElapsedMilliseconds / Math.Max(1, names.Count)} ms per file, cold), "
            + $"{Runner.RulesFired} rule applications, {Runner.SkippedByFirstMatch} displaced by \"first matching rule\", "
            + $"{XPath.Dec.PrecisionLossCount} decimal roundings to 28 digits (of which from xs:double: {XPath.Dec.PrecisionLossFromDoubleCount}).";
        File.AppendAllText(target, summary + Environment.NewLine);
        Console.WriteLine($"Written: {target}");
        Console.WriteLine(summary);
        return mismatches == 0 ? 0 : 1;
    }

    private static (string Cell, bool Equal, string Detail) Judge(Outcome spike, Outcome reference)
    {
        if (reference.NotComparable is { } reason)
        {
            return ($"n/a ({reason})", true, "");
        }

        if (reference.Aborted is not null || spike.Aborted is not null)
        {
            var same = reference.Aborted is not null && spike.Aborted is not null && spike.Aborted.Contains(reference.Aborted, StringComparison.Ordinal);
            return same
                ? ($"✓ abort {reference.Aborted}", true, "")
                : ("**≠**", false, $"spike {(spike.Aborted is null ? $"{spike.Hits.Count} hits" : "abort " + spike.Aborted)}, oracle {(reference.Aborted is null ? $"{reference.Hits.Count} hits" : "abort " + reference.Aborted)}");
        }

        var mine = spike.Hits.Order().ToList();
        var theirs = reference.Hits.Order().ToList();
        if (mine.SequenceEqual(theirs))
        {
            return ($"✓ {mine.Count}/{theirs.Count}", true, "");
        }

        var onlyMine = Subtract(mine, theirs);
        var onlyTheirs = Subtract(theirs, mine);
        var detail = new StringBuilder();
        if (onlyMine.Count > 0)
        {
            detail.Append("spike only: ").AppendJoin("; ", onlyMine.Take(6)).Append(onlyMine.Count > 6 ? $" … (+{onlyMine.Count - 6})" : "").Append(". ");
        }

        if (onlyTheirs.Count > 0)
        {
            detail.Append("oracle only: ").AppendJoin("; ", onlyTheirs.Take(6)).Append(onlyTheirs.Count > 6 ? $" … (+{onlyTheirs.Count - 6})" : "").Append('.');
        }

        return ($"**≠** {mine.Count}/{theirs.Count}", false, detail.ToString());
    }

    private static List<Hit> Subtract(List<Hit> left, List<Hit> right)
    {
        var remaining = new List<Hit>(right);
        var result = new List<Hit>();
        foreach (var hit in left)
        {
            if (!remaining.Remove(hit))
            {
                result.Add(hit);
            }
        }

        return result;
    }

    private static Outcome FromFindings(List<Finding> findings, Func<string?, string> severity)
    {
        var problems = findings.Where(f => f.Kind is FindingKind.DynamicError or FindingKind.Unsupported).ToList();
        if (problems.Count > 0)
        {
            return new Outcome([], Aborted: string.Join(", ", problems.Select(p => p.Kind == FindingKind.Unsupported ? "not supported" : p.Detail.Split(':')[0]).Distinct()));
        }

        return new Outcome(findings.Select(f => new Hit(f.Id.StartsWith("(no id", StringComparison.Ordinal) ? NoId : f.Id, severity(f.Flag), f.Location)).ToList());
    }

    /// <summary>
    /// The official configuration picks a scenario per file: CEN only or CEN plus XRechnung, and it re-grades
    /// single rules for the recommendation (customLevel). Both are in the report and belong to the configuration,
    /// not to the rule engine. The recommendation (accept/reject) is compared as a hit of its own.
    /// </summary>
    private static Outcome FromFindingsForScenario(string reportFile, List<Finding> cen, List<Finding> xr)
    {
        if (!File.Exists(reportFile))
        {
            return new Outcome([]);
        }

        XNamespace scenarios = "http://www.xoev.de/de/validator/framework/1/scenarios";
        var report = XDocument.Load(reportFile);
        var withXr = report.Descendants(scenarios + "location").Any(l => l.Value.Contains("XRechnung-CII-validation", StringComparison.Ordinal));
        var levels = report.Descendants(scenarios + "customLevel")
            .GroupBy(l => l.Value.Trim())
            .ToDictionary(g => g.Key, g => (string)g.First().Attribute("level")!);
        var findings = withXr ? cen.Concat(xr).ToList() : cen;
        var outcome = FromFindings(findings, ReportLevel);
        if (outcome.Aborted is not null)
        {
            return outcome;
        }

        // customLevel does not re-grade the message in the report; it only takes part in whether the validator recommends acceptance.
        var rejected = outcome.Hits.Any(h => (levels.TryGetValue(h.Id, out var level) ? level : h.Severity) == "error");
        outcome.Hits.Add(new Hit(Recommendation, rejected ? "reject" : "accept", "/"));
        return outcome;
    }

    private static string ReportLevel(string? flag) => flag == "warning" ? "warning" : flag == "information" ? "information" : "error";

    private static Outcome FromSvrl(string svrlFile, string errorFile)
    {
        if (File.Exists(errorFile) && ErrorCode().Match(File.ReadAllText(errorFile)) is { Success: true } match)
        {
            return new Outcome([], Aborted: match.Value);
        }

        if (!File.Exists(svrlFile))
        {
            return new Outcome([], NotComparable: "no oracle output");
        }

        var hits = new List<Hit>();
        foreach (var element in XDocument.Load(svrlFile).Descendants())
        {
            if (element.Name == Svrl + "failed-assert" || element.Name == Svrl + "successful-report")
            {
                hits.Add(new Hit((string?)element.Attribute("id") ?? NoId, (string?)element.Attribute("flag") ?? NoFlag, NormalizeLocation((string?)element.Attribute("location") ?? "")));
            }
        }

        return new Outcome(hits);
    }

    private static Outcome FromKositReport(string reportFile, string log, string name, bool withRecommendation = false)
    {
        if (!File.Exists(reportFile))
        {
            return new Outcome([], NotComparable: "no report");
        }

        // A runtime error is not a message in the report, only "UNDEFINED" in the log of the command line.
        var row = log.Split('\n').FirstOrDefault(l => l.Contains($"/{name}.xml", StringComparison.Ordinal));
        if (row is not null && row.Contains("UNDEFINED", StringComparison.Ordinal))
        {
            return new Outcome([], Aborted: "");
        }

        var report = XDocument.Load(reportFile);
        if (report.Descendants(Rep + "noScenarioMatched").Any())
        {
            return new Outcome([], NotComparable: "no scenario");
        }

        var steps = report.Descendants(Rep + "validationStepResult").ToList();
        if (steps.Any(s => (string?)s.Attribute("id") == "val-xsd" && (string?)s.Attribute("valid") == "false"))
        {
            return new Outcome([], NotComparable: "schema error");
        }

        var hits = steps.Where(s => ((string?)s.Attribute("id") ?? "").StartsWith("val-sch", StringComparison.Ordinal))
            .SelectMany(s => s.Elements(Rep + "message"))
            .Select(m => new Hit((string?)m.Attribute("code") ?? "?", (string?)m.Attribute("level") ?? "?", NormalizeLocation((string?)m.Attribute("xpathLocation") ?? "")))
            .ToList();
        if (withRecommendation)
        {
            var assessment = report.Descendants(Rep + "assessment").Elements().FirstOrDefault()?.Name.LocalName ?? "?";
            hits.Add(new Hit(Recommendation, assessment, "/"));
        }

        return new Outcome(hits);
    }

    private static Outcome FromMustang(string resultFile)
    {
        if (!File.Exists(resultFile))
        {
            return new Outcome([], NotComparable: "no output");
        }

        var result = XDocument.Load(resultFile);
        var messages = result.Descendants("xml").Elements("messages").Elements().ToList();
        if (messages.Any(m => (string?)m.Attribute("type") == "18"))
        {
            return new Outcome([], NotComparable: "schema error");
        }

        if ((string?)result.Descendants("profile").FirstOrDefault() != "urn:cen.eu:en16931:2017")
        {
            // Mustang picks the rule file by the identifier in the document; only this one leads to FACTUR-X_EN16931.
            return new Outcome([], NotComparable: "other profile");
        }

        // Type 4 are the Schematron hits; other types come from Mustang's own checks.
        var hits = new List<Hit>();
        foreach (var message in messages.Where(m => (string?)m.Attribute("type") == "4"))
        {
            var id = MustangId().Match(message.Value);
            hits.Add(new Hit(id.Success ? id.Groups[1].Value : NoId, message.Name.LocalName, NormalizeLocation((string?)message.Attribute("location") ?? "")));
        }

        return new Outcome(hits);
    }

    /// <summary>Brings the locations of SchXslt (<c>Q{ns}Name[n]</c>) and ISO Schematron (<c>*:Name[namespace-uri()='ns'][n]</c>) to <c>/Name[n]</c>.</summary>
    private static string NormalizeLocation(string location)
    {
        location = BracedNamespace().Replace(location, "");
        location = IsoStep().Replace(location, "$1");
        return IsoAttribute().Replace(location, "@$1");
    }

    [GeneratedRegex(@"Q\{[^}]*\}")]
    private static partial Regex BracedNamespace();

    [GeneratedRegex(@"\*:([^\[/]+)\[namespace-uri\(\)='[^']*'\]")]
    private static partial Regex IsoStep();

    [GeneratedRegex(@"@\*\[local-name\(\)='([^']+)' and namespace-uri\(\)='[^']*'\]")]
    private static partial Regex IsoAttribute();

    [GeneratedRegex(@"\b[A-Z]{4}[0-9]{4}\b")]
    private static partial Regex ErrorCode();

    [GeneratedRegex(@"\[ID ([^\]]+)\] from /xslt/")]
    private static partial Regex MustangId();
}
