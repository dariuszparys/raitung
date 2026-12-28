namespace Raitung.Pdf;

/// <summary>
/// Thrown when a PDF cannot be read, when <see cref="HybridPdf.Extract(byte[])"/> finds several competing invoices, or when the pre-flight check rejects a carrier before anything is written. The
/// problems describe the original carrier and any additional findings from the selected repairs.
/// </summary>
public sealed class HybridPdfException : Exception
{
    /// <summary>Creates the exception.</summary>
    public HybridPdfException()
        : this("The PDF cannot be processed.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public HybridPdfException(string message)
        : this(message, innerException: null)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public HybridPdfException(string message, Exception? innerException)
        : base(message, innerException)
    {
        Problems = [];
    }

    /// <summary>Creates the exception from the problems found.</summary>
    /// <param name="problems">The problems; at least one.</param>
    /// <param name="innerException">The cause, if a parser error led to the problems.</param>
    public HybridPdfException(IReadOnlyList<PdfProblem> problems, Exception? innerException = null)
        : base(Describe(problems), innerException)
    {
        Problems = [.. problems];
    }

    /// <summary>The problems found, in the order they were found.</summary>
    public ValueList<PdfProblem> Problems { get; }

    /// <summary>Whether the PDF reader rejected a document, a payload or a font supplied for a repair that exceeded a resource limit.</summary>
    public bool IsLimitExceeded => InnerException is Blattkern.PdfException { Code: Blattkern.PdfErrorCode.LimitExceeded };

    private static string Describe(IReadOnlyList<PdfProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        return problems.Count switch
        {
            0 => "The PDF cannot be processed.",
            1 => $"The PDF cannot be processed: {problems[0]}",
            _ => $"The PDF cannot be processed ({problems.Count} problems): {string.Join("; ", problems)}",
        };
    }
}
