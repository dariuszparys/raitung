namespace Raitung.Schematron;

/// <summary>Options for loading a schema.</summary>
public sealed record SchematronOptions
{
    /// <summary>
    /// The phase to run: a phase id, <c>#ALL</c> for every pattern, or <see langword="null"/> for the schema's
    /// <c>defaultPhase</c> (all patterns if it has none).
    /// </summary>
    public string? Phase { get; init; }

    /// <summary>
    /// Whether to reproduce Saxon-HE where it departs from the XPath specification (default <see langword="true"/>), so
    /// that results match the KoSIT validator and Mustang. Every departure that changed a result is reported in
    /// <see cref="SchematronResult.Notices"/>.
    /// </summary>
    public bool SaxonCompatible { get; init; } = true;

    // The XSLT used by the Peppol oracle recovers from dynamic errors in rule-match predicates.
    internal bool RecoverMatchErrors { get; init; }
}

/// <summary>What happened to one assertion at one node.</summary>
public enum SchematronOutcome
{
    /// <summary>An <c>assert</c> whose test was false: the document violates the rule.</summary>
    Failed,

    /// <summary>A <c>report</c> whose test was true.</summary>
    Reported,

    /// <summary>The test could not be evaluated (a dynamic error, such as a value that is not a number): the rule is not checkable.</summary>
    Error,
}

/// <summary>A failed assertion, a successful report or an evaluation error.</summary>
public sealed record SchematronFinding
{
    /// <summary>What happened.</summary>
    public required SchematronOutcome Outcome { get; init; }

    /// <summary>The <c>id</c> of the assertion, such as <c>BR-01</c>; <see langword="null"/> if it has none.</summary>
    public string? Id { get; init; }

    /// <summary>The <c>flag</c> of the assertion, such as <c>fatal</c> or <c>warning</c>; <see langword="null"/> if it has none.</summary>
    public string? Flag { get; init; }

    /// <summary>The <c>role</c> of the assertion, if any.</summary>
    public string? Role { get; init; }

    /// <summary>The message text with <c>value-of</c> and <c>name</c> evaluated and white space normalized; for errors, the error.</summary>
    public required string Message { get; init; }

    /// <summary>The XPath of the node the rule fired on, such as <c>/rsm:CrossIndustryInvoice[1]/rsm:ExchangedDocument[1]</c>.</summary>
    public required string Location { get; init; }

    /// <summary>The line of the node in the document (1-based), or 0 if unknown.</summary>
    public int LineNumber { get; init; }

    /// <summary>The column of the node in the document (1-based), or 0 if unknown.</summary>
    public int LinePosition { get; init; }

    /// <summary>The test expression of the assertion.</summary>
    public string? Test { get; init; }

    /// <summary>The <c>id</c> of the pattern, if any.</summary>
    public string? PatternId { get; init; }

    /// <summary>The <c>context</c> of the rule.</summary>
    public string? RuleContext { get; init; }

    /// <summary>For <see cref="SchematronOutcome.Error"/>: the XPath error code, such as <c>FORG0001</c>.</summary>
    public string? ErrorCode { get; init; }
}

/// <summary>The result of validating one document against a schema.</summary>
public sealed class SchematronResult
{
    internal SchematronResult(IReadOnlyList<SchematronFinding> findings, IReadOnlyList<string> notices, int firedRules)
    {
        Findings = findings;
        Notices = notices;
        FiredRules = firedRules;
    }

    /// <summary>All findings in the order they were found (pattern by pattern, nodes in document order).</summary>
    public IReadOnlyList<SchematronFinding> Findings { get; }

    /// <summary>
    /// Where Saxon's behavior, which this engine reproduces, departed from the XPath specification and changed a
    /// result. Empty in most cases.
    /// </summary>
    public IReadOnlyList<string> Notices { get; }

    /// <summary>How many times a rule fired (matched a node).</summary>
    public int FiredRules { get; }

    /// <summary>Whether a test could not be evaluated; the document is then not fully checkable.</summary>
    public bool HasErrors => Findings.Any(f => f.Outcome == SchematronOutcome.Error);
}

/// <summary>A problem in a rule file found while loading it.</summary>
/// <param name="File">The rule file.</param>
/// <param name="LineNumber">The line of the element in the rule file.</param>
/// <param name="Where">The element and its id, such as <c>assert BR-01</c>.</param>
/// <param name="Expression">The expression or construct concerned.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Code">The XPath error code, or <c>RWSC0001</c> for an unsupported construct.</param>
/// <param name="ExpressionPosition">The 0-based character position in <paramref name="Expression"/>, if known.</param>
public sealed record SchematronLoadError(string File, int LineNumber, string Where, string Expression, string Message, string? Code, int ExpressionPosition)
{
    /// <inheritdoc/>
    public override string ToString()
    {
        var expression = string.Join(' ', Expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (expression.Length > 200)
        {
            expression = expression[..200] + " ...";
        }

        return $"{File}:{LineNumber} [{Where}] {(Code is null ? string.Empty : Code + ": ")}{Message}{(expression.Length == 0 ? string.Empty : $" (at character {ExpressionPosition + 1} of: {expression})")}";
    }
}

/// <summary>A rule file could not be loaded: a syntax error, an unsupported construct or a missing file.</summary>
public sealed class SchematronLoadException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SchematronLoadException()
        : this([])
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public SchematronLoadException(string message)
        : base(message)
    {
        Errors = [];
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public SchematronLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = [];
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="errors">The problems found.</param>
    public SchematronLoadException(IReadOnlyList<SchematronLoadError> errors)
        : base(BuildMessage(errors))
    {
        Errors = errors;
    }

    /// <summary>Every problem found; loading reports all of them, not only the first.</summary>
    public IReadOnlyList<SchematronLoadError> Errors { get; }

    private static string BuildMessage(IReadOnlyList<SchematronLoadError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            return "The Schematron schema could not be loaded.";
        }

        var shown = string.Join(Environment.NewLine, errors.Take(10).Select(e => "  " + e));
        var more = errors.Count > 10 ? $"{Environment.NewLine}  ... and {errors.Count - 10} more" : string.Empty;
        return $"The Schematron schema could not be loaded ({errors.Count} problem{(errors.Count == 1 ? string.Empty : "s")}):{Environment.NewLine}{shown}{more}";
    }
}
