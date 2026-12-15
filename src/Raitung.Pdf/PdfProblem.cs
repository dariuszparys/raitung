namespace Raitung.Pdf;

/// <summary>A reason why a PDF cannot be read or cannot become a PDF/A-3b hybrid invoice by an appended update.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Message">A description for people, naming the object or page where it helps.</param>
public sealed record PdfProblem(PdfProblemKind Kind, string Message)
{
    /// <summary>The carrier's BaseFont name when a requested font embedding was refused.</summary>
    public string? BaseFont { get; init; }

    /// <summary>The indirect font dictionary's object number for a font embedding refusal.</summary>
    public int? ObjectNumber { get; init; }

    /// <summary>The indirect font dictionary's generation for a font embedding refusal.</summary>
    public int? Generation { get; init; }

    /// <summary>For a font embedding refusal, the first one-based page where the font paints or clips text.</summary>
    public int? Page { get; init; }

    /// <inheritdoc/>
    public override string ToString() => $"{Kind}: {Message}";
}
