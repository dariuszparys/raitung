namespace Rechnungswerk.Pdf;

/// <summary>A reason why a PDF cannot be read or cannot become a PDF/A-3b hybrid invoice by an appended update.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Message">A description for people, naming the object or page where it helps.</param>
public sealed record PdfProblem(PdfProblemKind Kind, string Message)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Kind}: {Message}";
}
