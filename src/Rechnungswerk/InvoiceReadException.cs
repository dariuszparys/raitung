namespace Rechnungswerk;

/// <summary>
/// Thrown when a document cannot be read into the model: it is not well-formed XML, is not an invoice of the expected
/// syntax, lacks an element the schema requires, or holds a value that cannot be parsed. The issues have kind
/// <see cref="IssueKind.Format"/>.
/// </summary>
public sealed class InvoiceReadException : Exception
{
    /// <summary>Creates the exception.</summary>
    public InvoiceReadException()
        : this("The document could not be read.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public InvoiceReadException(string message)
        : this(message, innerException: null)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public InvoiceReadException(string message, Exception? innerException)
        : base(message, innerException)
    {
        Issues = [new ValidationIssue { Kind = IssueKind.Format, Severity = IssueSeverity.Error, Message = message }];
    }

    /// <summary>Creates the exception from one issue.</summary>
    /// <param name="issue">The issue.</param>
    /// <param name="innerException">The cause.</param>
    public InvoiceReadException(ValidationIssue issue, Exception? innerException = null)
        : base(issue?.ToString(), innerException)
    {
        ArgumentNullException.ThrowIfNull(issue);
        Issues = [issue];
    }

    /// <summary>The format issues that stopped reading.</summary>
    public ValueList<ValidationIssue> Issues { get; }
}
