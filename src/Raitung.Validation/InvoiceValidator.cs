using System.Xml;
using Raitung.Cii;
using Raitung.Schematron;
using Raitung.Validation.Internal;

namespace Raitung.Validation;

/// <summary>
/// Validates e-invoices (CII and UBL): the format first (well-formedness and XSD; a format error ends the
/// validation), then the Schematron rule sets of the selected scenario, then Raitung's own
/// <see cref="AdditionalChecks"/>, which never change the verdict.
/// </summary>
/// <remarks>
/// The package Raitung.Validation.Pdf adds <c>ValidatePdf</c> for the invoice embedded in a hybrid PDF.
/// The verdict follows the KoSIT validator: a finding is an error when its rule's flag says <c>fatal</c> or
/// <c>error</c> or nothing, unless the scenario's custom levels say otherwise; any error makes the document invalid.
/// Rules are compiled once per process or caller-supplied rule instance. The validator is thread-safe.
/// </remarks>
public sealed class InvoiceValidator
{
    private readonly InvoiceValidatorOptions _options;

    /// <summary>Creates a validator.</summary>
    /// <param name="options">The settings; the defaults without CEN rules when <see langword="null"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="InvoiceValidatorOptions.FacturXRelease"/> is an unknown release.</exception>
    public InvoiceValidator(InvoiceValidatorOptions? options = null)
    {
        _options = options ?? new InvoiceValidatorOptions();
        if (_options.FacturXRelease is not (FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.FacturXRelease, "Unsupported Factur-X release.");
        }
    }

    /// <summary>The settings.</summary>
    public InvoiceValidatorOptions Options => _options;

    /// <summary>Validates an invoice document.</summary>
    /// <param name="xml">The XML document.</param>
    /// <returns>The report.</returns>
    public InvoiceValidationReport Validate(byte[] xml) => ValidateCore(xml, out _);

    /// <summary>Validates once and explains supported amount findings from the same XML, in report order.</summary>
    /// <param name="xml">The original XML document.</param>
    /// <returns>The unmodified report alongside any available German and English explanations.</returns>
    public ExplainedValidationReport ValidateWithExplanations(byte[] xml)
    {
        var report = ValidateCore(xml, out var document);
        return AmountExplainer.Explain(report, document);
    }

    private InvoiceValidationReport ValidateCore(byte[] xml, out XdmDocument? document)
    {
        ArgumentNullException.ThrowIfNull(xml);
        document = null;
        try
        {
            document = XdmDocument.Load(xml);
        }
        catch (XmlException exception)
        {
            return FormatFailure($"The document is not well-formed XML: {exception.Message}", exception.LineNumber, exception.LinePosition);
        }

        if (Query.Syntax(document) is not { } syntax)
        {
            return FormatFailure(
                $"The root element {{{document.RootElementNamespace}}}{document.RootElementName} is neither a CII invoice nor a UBL 2.1 Invoice or CreditNote.",
                null,
                null);
        }

        var identifier = Query.SpecificationIdentifier(document, syntax);
        var parsed = document;
        var scenario = _options.Scenarios.FirstOrDefault(s => s.Syntax == syntax && s.Matches(parsed));
        var findings = (scenario?.FormatCheck ?? FormatCheck.ForSyntax(syntax)).Check(xml, _options);
        var notices = new List<string>();
        var ruleSets = new List<RuleSetResult>();

        if (findings.Count > 0)
        {
            foreach (var source in scenario?.RuleSources ?? [])
            {
                ruleSets.Add(new RuleSetResult(source.Name, source.Version(_options), RuleSetState.Skipped));
            }

            return Report(ValidationStatus.Invalid, null);
        }

        if (scenario is null)
        {
            notices.Add($"No scenario applies to a {syntax} document with the specification identifier '{identifier}'; only the format was checked.");
            return Report(ValidationStatus.NotCheckable, NotCheckableReason.NoScenario);
        }

        foreach (var source in scenario.RuleSources)
        {
            var version = source.Version(_options);
            if (source.Resolve(_options) is not { } schema)
            {
                ruleSets.Add(new RuleSetResult(source.Name, null, RuleSetState.NotSupplied));
                notices.Add($"The {source.Name} rules were not supplied ({source.SupplyHint}); the document cannot be found valid without them.");
                continue;
            }

            if (version is null)
            {
                notices.Add($"The {source.Name} rules are not the tested release {CenRules.TestedVersion}; verdicts may differ from the KoSIT validator.");
            }

            var result = schema.Validate(document);
            foreach (var finding in result.Findings)
            {
                findings.Add(Convert(finding, source.Name, scenario));
            }

            foreach (var notice in result.Notices)
            {
                var text = $"{source.Name}: {notice}";
                if (!notices.Contains(text))
                {
                    notices.Add(text);
                }
            }

            ruleSets.Add(new RuleSetResult(source.Name, version, result.HasErrors ? RuleSetState.CompletedWithErrors : RuleSetState.Completed));
        }

        // Only warnings and information, so they leave the verdict below to the rule sets.
        findings.AddRange(AdditionalCheckRunner.Run(xml, document, syntax, scenario, findings));

        if (findings.Any(f => f.Outcome == FindingOutcome.Error))
        {
            return Report(ValidationStatus.NotCheckable, NotCheckableReason.RuleErrors);
        }

        if (findings.Any(f => f.Severity == IssueSeverity.Error))
        {
            return Report(ValidationStatus.Invalid, null);
        }

        return ruleSets.Any(r => r.State == RuleSetState.NotSupplied)
            ? Report(ValidationStatus.NotCheckable, NotCheckableReason.RulesNotSupplied)
            : Report(ValidationStatus.Valid, null);

        InvoiceValidationReport Report(ValidationStatus status, NotCheckableReason? reason) => new()
        {
            Status = status,
            NotCheckableReason = reason,
            Syntax = syntax,
            SpecificationIdentifier = identifier,
            Scenario = scenario,
            Findings = findings.ToValueList(),
            RuleSets = ruleSets.ToValueList(),
            Notices = notices.ToValueList(),
        };
    }

    /// <summary>Validates an invoice document read from a stream.</summary>
    /// <param name="xml">The stream; read to its end.</param>
    /// <returns>The report.</returns>
    public InvoiceValidationReport Validate(Stream xml) => Validate(ReadAll(xml));

    /// <summary>The severity the KoSIT report stylesheet gives a Schematron finding, before custom levels.</summary>
    /// <param name="flag">The rule's <c>flag</c>.</param>
    /// <param name="role">The rule's <c>role</c>.</param>
    /// <returns><c>fatal</c> or <c>error</c> in either: error; <c>warning</c> or <c>warn</c>: warning; <c>information</c> or <c>info</c>: information; else error.</returns>
    internal static IssueSeverity Level(string? flag, string? role)
    {
        if (Either("fatal", "error"))
        {
            return IssueSeverity.Error;
        }

        if (Either("warning", "warn"))
        {
            return IssueSeverity.Warning;
        }

        return Either("information", "info") ? IssueSeverity.Information : IssueSeverity.Error;

        bool Either(string a, string b) => flag == a || flag == b || role == a || role == b;
    }

    private static ValidationFinding Convert(SchematronFinding finding, string source, ValidationScenario scenario)
    {
        // KoSIT's custom levels look a rule up by its id; a rule without one has the code UNSPECIFIC.
        var severity = finding.Outcome == SchematronOutcome.Error
            ? IssueSeverity.Error
            : scenario.CustomLevels.TryGetValue(finding.Id ?? "UNSPECIFIC", out var custom) ? custom : Level(finding.Flag, finding.Role);
        return new ValidationFinding
        {
            Kind = IssueKind.BusinessRule,
            Severity = severity,
            Outcome = finding.Outcome switch
            {
                SchematronOutcome.Failed => FindingOutcome.Failed,
                SchematronOutcome.Reported => FindingOutcome.Reported,
                _ => FindingOutcome.Error,
            },
            Message = finding.Message,
            RuleId = finding.Id,
            Flag = finding.Flag,
            Source = source,
            Location = finding.Location,
            LineNumber = finding.LineNumber > 0 ? finding.LineNumber : null,
            LinePosition = finding.LinePosition > 0 ? finding.LinePosition : null,
            Test = finding.Test,
            ErrorCode = finding.ErrorCode,
        };
    }

    private static InvoiceValidationReport FormatFailure(string message, int? line, int? position) => new()
    {
        Status = ValidationStatus.Invalid,
        Findings =
        [
            new ValidationFinding
            {
                Kind = IssueKind.Format,
                Severity = IssueSeverity.Error,
                Outcome = FindingOutcome.Failed,
                Message = message,
                LineNumber = line,
                LinePosition = position,
            },
        ],
    };

    private static byte[] ReadAll(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
