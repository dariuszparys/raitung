using System.Xml;
using Rechnungswerk.Pdf;
using Rechnungswerk.Schematron;
using Rechnungswerk.Validation.Internal;

namespace Rechnungswerk.Validation;

/// <summary>
/// Validates e-invoices (CII and UBL, also embedded in a hybrid PDF): the format first (well-formedness and XSD; a
/// format error ends the validation), then the Schematron rule sets of the scenario the document's specification
/// identifier (BT-24) selects.
/// </summary>
/// <remarks>
/// The verdict follows the KoSIT validator: a finding is an error when its rule's flag says <c>fatal</c> or
/// <c>error</c> or nothing, unless the scenario's custom levels say otherwise; any error makes the document invalid.
/// Rules are compiled once per process (or per <see cref="CenRules"/> instance) and an instance is thread-safe.
/// </remarks>
public sealed class InvoiceValidator
{
    private readonly InvoiceValidatorOptions _options;

    /// <summary>Creates a validator.</summary>
    /// <param name="options">The settings; the defaults without CEN rules when <see langword="null"/>.</param>
    public InvoiceValidator(InvoiceValidatorOptions? options = null) => _options = options ?? new InvoiceValidatorOptions();

    /// <summary>The settings.</summary>
    public InvoiceValidatorOptions Options => _options;

    /// <summary>Validates an invoice document.</summary>
    /// <param name="xml">The XML document.</param>
    /// <returns>The report.</returns>
    public InvoiceValidationReport Validate(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        XdmDocument document;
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
        var scenario = _options.Scenarios.FirstOrDefault(s => s.Syntax == syntax && s.Matches(document));
        var findings = (scenario?.FormatCheck ?? FormatCheck.ForSyntax(syntax)).Check(xml);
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
                notices.Add($"The {source.Name} rules were not supplied (InvoiceValidatorOptions.CenRules, EUPL-1.2, release {CenRules.TestedVersion}); the document cannot be found valid without them.");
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

    /// <summary>
    /// Validates the invoice embedded in a hybrid PDF (Factur-X, ZUGFeRD, XRechnung attachment). Only the XML is
    /// validated; the PDF/A conformance of the container is not checked.
    /// </summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>
    /// The report of the embedded XML, with <see cref="InvoiceValidationReport.AttachmentName"/> set; a format error
    /// when the PDF cannot be read or has no invoice attachment.
    /// </returns>
    public InvoiceValidationReport ValidatePdf(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        EmbeddedInvoice? embedded;
        try
        {
            embedded = HybridPdf.Extract(pdf);
        }
        catch (HybridPdfException exception)
        {
            return FormatFailure($"The PDF cannot be read: {exception.Message}", null, null);
        }

        if (embedded is null)
        {
            return FormatFailure(
                "The PDF has no invoice attachment (factur-x.xml, zugferd-invoice.xml, ZUGFeRD-invoice.xml or xrechnung.xml).",
                null,
                null);
        }

        return Validate(embedded.Xml.ToArray()) with { AttachmentName = embedded.FileName };
    }

    /// <summary>Validates the invoice embedded in a hybrid PDF read from a stream.</summary>
    /// <param name="pdf">The stream; read to its end.</param>
    /// <returns>The report of the embedded XML.</returns>
    public InvoiceValidationReport ValidatePdf(Stream pdf) => ValidatePdf(ReadAll(pdf));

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
