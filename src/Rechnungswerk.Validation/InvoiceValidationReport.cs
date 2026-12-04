using System.Globalization;
using System.Text;

namespace Rechnungswerk.Validation;

/// <summary>The overall verdict of a validation.</summary>
public enum ValidationStatus
{
    /// <summary>The document passed the format check and every rule set of its scenario without an error.</summary>
    Valid,

    /// <summary>
    /// The document is not well-formed, violates the schema, or breaks at least one rule whose effective severity is
    /// <see cref="IssueSeverity.Error"/>.
    /// </summary>
    Invalid,

    /// <summary>
    /// No verdict is possible: no scenario applies to the document, a rule could not be evaluated, or a rule set the
    /// scenario needs was not supplied. <see cref="InvoiceValidationReport.NotCheckableReason"/> says which.
    /// </summary>
    NotCheckable,
}

/// <summary>Why a document could not be checked.</summary>
public enum NotCheckableReason
{
    /// <summary>
    /// No scenario of <see cref="InvoiceValidatorOptions.Scenarios"/> matches the document's syntax and specification
    /// identifier (BT-24), so there are no rules to apply. The format check still ran.
    /// </summary>
    NoScenario,

    /// <summary>
    /// At least one rule raised a dynamic error (a finding with outcome <see cref="FindingOutcome.Error"/>), so the
    /// rule set did not judge the whole document. This takes precedence over any other finding.
    /// </summary>
    RuleErrors,

    /// <summary>
    /// A rule set of the scenario was not supplied (the CEN EN 16931 rules, see <see cref="CenRules"/>) and the rule
    /// sets that ran found no error.
    /// </summary>
    RulesNotSupplied,
}

/// <summary>What a finding records.</summary>
public enum FindingOutcome
{
    /// <summary>A schema constraint or a Schematron assertion (<c>assert</c>) failed.</summary>
    Failed,

    /// <summary>A Schematron report (<c>report</c>) fired.</summary>
    Reported,

    /// <summary>The rule raised a dynamic error and could not be evaluated.</summary>
    Error,
}

/// <summary>How far a rule set got.</summary>
public enum RuleSetState
{
    /// <summary>Every rule was evaluated.</summary>
    Completed,

    /// <summary>The rule set ran, but at least one rule raised a dynamic error.</summary>
    CompletedWithErrors,

    /// <summary>The rule set was not supplied (the CEN EN 16931 rules, see <see cref="CenRules"/>).</summary>
    NotSupplied,

    /// <summary>The rule set did not run because the document failed the format check.</summary>
    Skipped,
}

/// <summary>A rule set of the scenario and how far it got.</summary>
/// <param name="Name">The name, for example <c>XRechnung CII</c>.</param>
/// <param name="Version">The version of the rules, or <see langword="null"/> when it is not known (CEN rules other than the tested release).</param>
/// <param name="State">How far the rule set got.</param>
public sealed record RuleSetResult(string Name, string? Version, RuleSetState State)
{
    /// <inheritdoc />
    public override string ToString() => $"{Name} {Version ?? "(unknown version)"}: {State}";
}

/// <summary>One finding: a format error or a rule that failed, fired or could not be evaluated.</summary>
/// <remarks>Rules that passed are not listed; <see cref="InvoiceValidationReport.RuleSets"/> tells which rule sets ran.</remarks>
public sealed record ValidationFinding
{
    /// <summary><see cref="IssueKind.Format"/> for XML and schema errors, <see cref="IssueKind.BusinessRule"/> for rules.</summary>
    public required IssueKind Kind { get; init; }

    /// <summary>
    /// The effective severity: derived from the rule's <c>flag</c> (and <c>role</c>) as the KoSIT validator does
    /// (<c>fatal</c> and <c>error</c> are errors, <c>warning</c> a warning, <c>information</c> information, anything
    /// else or nothing an error), then overridden by the scenario's <see cref="ValidationScenario.CustomLevels"/>.
    /// </summary>
    public required IssueSeverity Severity { get; init; }

    /// <summary>Whether a constraint failed, a report fired or the rule could not be evaluated.</summary>
    public required FindingOutcome Outcome { get; init; }

    /// <summary>A message for people: the rule's text, or the parser's or schema validator's message.</summary>
    public required string Message { get; init; }

    /// <summary>The rule identifier, for example <c>BR-CO-15</c>, when the rule has one.</summary>
    public string? RuleId { get; init; }

    /// <summary>The <c>flag</c> the rule declares, if any.</summary>
    public string? Flag { get; init; }

    /// <summary>The rule set or schema that produced the finding.</summary>
    public string? Source { get; init; }

    /// <summary>The location in the document as an XPath, when known.</summary>
    public string? Location { get; init; }

    /// <summary>The 1-based line in the document, when known.</summary>
    public int? LineNumber { get; init; }

    /// <summary>The 1-based position in the line, when known.</summary>
    public int? LinePosition { get; init; }

    /// <summary>The rule's test expression.</summary>
    public string? Test { get; init; }

    /// <summary>The XPath error code for outcome <see cref="FindingOutcome.Error"/>, for example <c>XPTY0004</c>.</summary>
    public string? ErrorCode { get; init; }

    /// <inheritdoc />
    public override string ToString()
    {
        var builder = new StringBuilder();
        builder.Append(Kind).Append(' ').Append(Severity);
        if (Outcome == FindingOutcome.Error)
        {
            builder.Append(" (rule error ").Append(ErrorCode).Append(')');
        }

        if (LineNumber is { } line)
        {
            builder.Append(" (line ").Append(line.ToString(CultureInfo.InvariantCulture)).Append(", position ")
                .Append((LinePosition ?? 0).ToString(CultureInfo.InvariantCulture)).Append(')');
        }

        builder.Append(": ");
        if (RuleId is not null)
        {
            builder.Append('[').Append(RuleId).Append("] ");
        }

        return builder.Append(Message).ToString();
    }
}

/// <summary>The result of <see cref="InvoiceValidator"/>: a verdict, every finding and how it was reached.</summary>
public sealed record InvoiceValidationReport
{
    /// <summary>The verdict.</summary>
    public required ValidationStatus Status { get; init; }

    /// <summary>Why the document could not be checked; set only when <see cref="Status"/> is <see cref="ValidationStatus.NotCheckable"/>.</summary>
    public NotCheckableReason? NotCheckableReason { get; init; }

    /// <summary>The syntax of the document, or <see langword="null"/> when it is not an invoice at all.</summary>
    public InvoiceSyntax? Syntax { get; init; }

    /// <summary>The specification identifier (BT-24: CII guideline ID, UBL <c>CustomizationID</c>) as written.</summary>
    public string? SpecificationIdentifier { get; init; }

    /// <summary>The scenario that selected the schema and the rule sets, or <see langword="null"/> when none matched.</summary>
    public ValidationScenario? Scenario { get; init; }

    /// <summary>The file name of the XML attachment, when the document was extracted from a hybrid PDF.</summary>
    public string? AttachmentName { get; init; }

    /// <summary>Every finding, format findings first, then the rule sets in scenario order.</summary>
    public ValueList<ValidationFinding> Findings { get; init; } = [];

    /// <summary>The rule sets of the scenario and how far each got.</summary>
    public ValueList<RuleSetResult> RuleSets { get; init; } = [];

    /// <summary>
    /// Notes on how the verdict was reached, for example where the rules were evaluated as Saxon evaluates them
    /// although the XPath specification says otherwise, or that a rule set was not supplied.
    /// </summary>
    public ValueList<string> Notices { get; init; } = [];

    /// <summary><see langword="true"/> when <see cref="Status"/> is <see cref="ValidationStatus.Valid"/>.</summary>
    public bool IsValid => Status == ValidationStatus.Valid;

    /// <summary>Findings of kind <see cref="IssueKind.Format"/>: the document is not an e-invoice of its syntax.</summary>
    public ValueList<ValidationFinding> FormatFindings => Findings.Where(f => f.Kind == IssueKind.Format).ToValueList();

    /// <summary>Findings of kind <see cref="IssueKind.BusinessRule"/>.</summary>
    public ValueList<ValidationFinding> BusinessRuleFindings => Findings.Where(f => f.Kind == IssueKind.BusinessRule).ToValueList();

    /// <summary>Findings whose effective severity is <see cref="IssueSeverity.Error"/>.</summary>
    public ValueList<ValidationFinding> Errors => Findings.Where(f => f.Severity == IssueSeverity.Error).ToValueList();

    /// <inheritdoc />
    public override string ToString()
    {
        var builder = new StringBuilder();
        builder.Append(Status);
        if (NotCheckableReason is { } reason)
        {
            builder.Append(" (").Append(reason).Append(')');
        }

        builder.Append(", scenario ").Append(Scenario?.Name ?? "none").Append(", ")
            .Append(Findings.Count(f => f.Severity == IssueSeverity.Error).ToString(CultureInfo.InvariantCulture)).Append(" errors, ")
            .Append(Findings.Count(f => f.Severity == IssueSeverity.Warning).ToString(CultureInfo.InvariantCulture)).Append(" warnings");
        return builder.ToString();
    }
}
