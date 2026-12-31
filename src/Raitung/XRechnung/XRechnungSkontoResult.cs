namespace Raitung.XRechnung;

/// <summary>What <see cref="XRechnungSkonto.Parse"/> found in the payment terms (BT-20).</summary>
public sealed record XRechnungSkontoResult
{
    internal XRechnungSkontoResult(
        string? input, string text, ValueList<XRechnungCashDiscount> discounts, ValueList<XRechnungSkontoProblem> problems)
    {
        Input = input;
        Text = text;
        Discounts = discounts;
        Problems = problems;
    }

    /// <summary>The payment terms as passed to <see cref="XRechnungSkonto.Parse"/>.</summary>
    public string? Input { get; }

    /// <summary>
    /// Everything except the lines in <see cref="Discounts"/>, with the original line breaks; empty if nothing is left.
    /// A line that looks like a cash discount but can't be read stays here, so that showing <see cref="Text"/> and
    /// <see cref="Discounts"/> hides nothing from the reader.
    /// </summary>
    public string Text { get; }

    /// <summary>The cash discounts in the order of their lines.</summary>
    public ValueList<XRechnungCashDiscount> Discounts { get; }

    /// <summary>What doesn't follow the XRechnung specification or can't be read, in the order of the lines.</summary>
    public ValueList<XRechnungSkontoProblem> Problems { get; }
}

/// <summary>A line of the payment terms (BT-20) that doesn't follow the XRechnung specification or can't be read.</summary>
public sealed record XRechnungSkontoProblem
{
    internal XRechnungSkontoProblem(XRechnungSkontoProblemKind kind, int lineNumber, string line, string message)
    {
        Kind = kind;
        LineNumber = lineNumber;
        Line = line;
        Message = message;
    }

    /// <summary>What is wrong.</summary>
    public XRechnungSkontoProblemKind Kind { get; }

    /// <summary>The line in the payment terms, counted from 1.</summary>
    public int LineNumber { get; }

    /// <summary>The line without its line break. Treat it as invoice data.</summary>
    public string Line { get; }

    /// <summary>A description in English, without the content of the line.</summary>
    public string Message { get; }

    /// <summary>The line number and the message.</summary>
    public override string ToString() => FormattableString.Invariant($"Line {LineNumber}: {Message}");
}

/// <summary>Kinds of <see cref="XRechnungSkontoProblem"/>. Later versions can add more.</summary>
public enum XRechnungSkontoProblemKind
{
    /// <summary>The line starts with <c>#</c> but isn't a cash discount in the required form. BR-DE-18 rejects it.</summary>
    Malformed,

    /// <summary>
    /// A cash discount in the last line has no line break after it. The discount is read unless
    /// <see cref="ValueOutOfRange"/> is reported for the line too, but BR-DE-18 rejects the payment terms.
    /// </summary>
    MissingLineBreak,

    /// <summary>
    /// A cash discount has white space before or after it. The discount is read unless <see cref="ValueOutOfRange"/> is
    /// reported for the line too. The specification rules the white space out, but the published BR-DE-18 ignores it.
    /// </summary>
    SurroundingWhiteSpace,

    /// <summary>
    /// Ordinary text contains <c>#</c>, which the specification reserves for cash discounts. BR-DE-18 rejects the
    /// payment terms only if this text comes after the last cash discount.
    /// </summary>
    NumberSignInText,

    /// <summary>
    /// The line has the required form, but a number is too large for <see cref="XRechnungCashDiscount"/>, so the discount
    /// isn't read.
    /// </summary>
    ValueOutOfRange,
}
