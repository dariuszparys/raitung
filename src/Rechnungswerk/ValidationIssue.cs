namespace Rechnungswerk;

/// <summary>What kind of problem a validation issue describes.</summary>
public enum IssueKind
{
    /// <summary>
    /// The document is not well-formed XML or violates the schema. Such a document is not an e-invoice at all.
    /// </summary>
    Format,

    /// <summary>The document is an e-invoice but violates a business rule (EN 16931, CIUS or profile rules).</summary>
    BusinessRule,
}

/// <summary>How serious a validation issue is.</summary>
public enum IssueSeverity
{
    /// <summary>The document must be rejected.</summary>
    Error,

    /// <summary>The document is accepted, but the issue should be fixed.</summary>
    Warning,

    /// <summary>A note without effect on acceptance.</summary>
    Information,
}

/// <summary>One finding of a validation.</summary>
public sealed record ValidationIssue
{
    /// <summary>Format or business rule.</summary>
    public required IssueKind Kind { get; init; }

    /// <summary>The severity.</summary>
    public required IssueSeverity Severity { get; init; }

    /// <summary>A message for people.</summary>
    public required string Message { get; init; }

    /// <summary>The rule identifier, for example <c>BR-CO-15</c>, when the issue comes from a named rule.</summary>
    public string? RuleId { get; init; }

    /// <summary>The 1-based line in the document, when known.</summary>
    public int? LineNumber { get; init; }

    /// <summary>The 1-based position in the line, when known.</summary>
    public int? LinePosition { get; init; }

    /// <summary>The location in the document as a path, when known.</summary>
    public string? Location { get; init; }

    /// <inheritdoc />
    public override string ToString()
    {
        var where = LineNumber is { } line ? $" (line {line}, position {LinePosition ?? 0})" : string.Empty;
        var rule = RuleId is null ? string.Empty : $"[{RuleId}] ";
        return $"{Kind} {Severity}{where}: {rule}{Message}";
    }
}

/// <summary>The result of a validation: all issues found, format issues apart from business-rule issues.</summary>
/// <param name="Issues">All issues in document order.</param>
public sealed record ValidationReport(ValueList<ValidationIssue> Issues)
{
    /// <summary>A report without issues.</summary>
    public static ValidationReport Valid { get; } = new(ValueList.Empty<ValidationIssue>());

    /// <summary><see langword="true"/> when no issue has severity <see cref="IssueSeverity.Error"/>.</summary>
    public bool IsValid => !Issues.Any(issue => issue.Severity == IssueSeverity.Error);

    /// <summary>Issues of kind <see cref="IssueKind.Format"/>.</summary>
    public ValueList<ValidationIssue> FormatIssues => Issues.Where(issue => issue.Kind == IssueKind.Format).ToValueList();

    /// <summary>Issues of kind <see cref="IssueKind.BusinessRule"/>.</summary>
    public ValueList<ValidationIssue> BusinessRuleIssues =>
        Issues.Where(issue => issue.Kind == IssueKind.BusinessRule).ToValueList();
}
