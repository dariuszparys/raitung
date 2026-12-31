using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Raitung.XRechnung;

/// <summary>
/// Writes and reads discounts for early payment (Skonto) in the payment terms (BT-20,
/// <see cref="Invoice.PaymentTerms"/>), in the form that XRechnung 3.0 defines (rule BR-DE-18).
/// </summary>
/// <remarks>
/// Each discount is a line such as <c>#SKONTO#TAGE=14#PROZENT=2.00#</c>, and ordinary text can stand next to these lines.
/// The methods work on a string and are only applied when you call them: the readers, the writers and
/// <see cref="XRechnungInvoice.Check"/> treat the payment terms as before. No amount is calculated.
/// </remarks>
public static partial class XRechnungSkonto
{
    /// <summary>Writes payment terms (BT-20) with cash discounts.</summary>
    /// <param name="discounts">The discounts, written in this order.</param>
    /// <param name="text">
    /// Ordinary text to put before the discounts, for example the net payment term. If a discount follows and the text
    /// doesn't end with a line break, one is added. It must not contain <c>#</c>.
    /// </param>
    /// <returns>The text and one line for each discount, each with a line feed at the end; <see langword="null"/> when there
    /// is neither, as for an invoice without payment terms.</returns>
    /// <exception cref="ArgumentException">
    /// The text contains <c>#</c>, or the form has no place for a value: negative days, a negative percentage, or a
    /// percentage or base amount with more than two decimal places. Nothing is rounded.
    /// </exception>
    public static string? Format(IEnumerable<XRechnungCashDiscount> discounts, string? text = null)
    {
        ArgumentNullException.ThrowIfNull(discounts);
        if (text is not null && text.Contains('#', StringComparison.Ordinal))
        {
            throw new ArgumentException("The text must not contain '#'. XRechnung reserves it for cash discounts in the payment terms (BT-20).", nameof(text));
        }

        var result = new StringBuilder(text);
        var index = 0;
        foreach (var discount in discounts)
        {
            ArgumentException Unsuitable(string reason) =>
                new(string.Create(CultureInfo.InvariantCulture, $"The cash discount at index {index} can't be written: {reason}"), nameof(discounts));

            if (discount is null)
            {
                throw Unsuitable("it is null.");
            }

            if (discount.Days < 0)
            {
                throw Unsuitable("the number of days is negative.");
            }

            if (discount.Percentage < 0)
            {
                throw Unsuitable("the percentage is negative.");
            }

            if (!HasTwoDecimalPlaces(discount.Percentage))
            {
                throw Unsuitable("the percentage has more than two decimal places.");
            }

            if (discount.BaseAmount is { } amount && !HasTwoDecimalPlaces(amount))
            {
                throw Unsuitable("the base amount has more than two decimal places.");
            }

            if (result.Length > 0 && result[^1] != '\n')
            {
                result.Append('\n');
            }

            result.Append(CultureInfo.InvariantCulture, $"#SKONTO#TAGE={discount.Days}#PROZENT={Number(discount.Percentage)}#");
            if (discount.BaseAmount is { } baseAmount)
            {
                result.Append(CultureInfo.InvariantCulture, $"BASISBETRAG={Number(baseAmount)}#");
            }

            result.Append('\n');
            index++;
        }

        return result.Length == 0 ? null : result.ToString();
    }

    /// <summary>Reads the cash discounts in payment terms (BT-20).</summary>
    /// <param name="paymentTerms">The payment terms, for example <see cref="Invoice.PaymentTerms"/>.</param>
    /// <returns>The discounts, the remaining text and the lines with problems.</returns>
    /// <remarks>
    /// Only lines in the form that XRechnung defines become discounts. Prose such as "2 % Skonto innerhalb von 14 Tagen" stays
    /// text and isn't reported.
    /// </remarks>
    public static XRechnungSkontoResult Parse(string? paymentTerms)
    {
        var text = new StringBuilder();
        var discounts = new List<XRechnungCashDiscount>();
        var problems = new List<XRechnungSkontoProblem>();
        var input = paymentTerms ?? string.Empty;
        var lineNumber = 0;
        for (var start = 0; start < input.Length;)
        {
            var feed = input.IndexOf('\n', start);
            var next = feed < 0 ? input.Length : feed + 1;
            var end = feed < 0 ? next : feed > start && input[feed - 1] == '\r' ? feed - 1 : feed;
            var line = input[start..end];
            lineNumber++;
            void Report(XRechnungSkontoProblemKind kind, string message) => problems.Add(new(kind, lineNumber, line, message));

            // BR-DE-18 compares the line without its outer white space, as XML defines it.
            var entry = line.Trim(' ', '\t', '\r', '\n');
            var isDiscount = false;
            if (!entry.StartsWith('#'))
            {
                if (entry.Contains('#', StringComparison.Ordinal))
                {
                    Report(XRechnungSkontoProblemKind.NumberSignInText, "Ordinary text must not contain '#', which is reserved for cash discounts.");
                }
            }
            else if (DiscountLine().Match(entry) is not { Success: true } match)
            {
                Report(XRechnungSkontoProblemKind.Malformed, "The line starts with '#' but doesn't have the form #SKONTO#TAGE=n#PROZENT=n.nn# (optionally #BASISBETRAG=n.nn#).");
            }
            else
            {
                if (Discount(match) is { } discount)
                {
                    discounts.Add(discount);
                    isDiscount = true;
                }
                else
                {
                    Report(XRechnungSkontoProblemKind.ValueOutOfRange, "A number of the cash discount is too large to be read.");
                }

                if (entry.Length < line.Length)
                {
                    Report(XRechnungSkontoProblemKind.SurroundingWhiteSpace, "White space before or after a cash discount is not allowed.");
                }

                if (feed < 0)
                {
                    Report(XRechnungSkontoProblemKind.MissingLineBreak, "A line break must follow the cash discount.");
                }
            }

            if (!isDiscount)
            {
                text.Append(input, start, next - start);
            }

            start = next;
        }

        return new(paymentTerms, text.ToString(), discounts.ToValueList(), problems.ToValueList());
    }

    private static XRechnungCashDiscount? Discount(Match match)
    {
        decimal? baseAmount = null;
        if (match.Groups["base"] is { Success: true } group)
        {
            if (!ExactDecimal.TryParse(group.Value, out var amount))
            {
                return null;
            }

            baseAmount = amount;
        }

        return int.TryParse(match.Groups["days"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            && ExactDecimal.TryParse(match.Groups["percent"].Value, out var percentage)
            ? new() { Days = days, Percentage = percentage, BaseAmount = baseAmount }
            : null;
    }

    private static bool HasTwoDecimalPlaces(decimal value) => decimal.Round(value, 2) == value;

    // Zero is written without the sign that a decimal can carry.
    private static string Number(decimal value) => (value == 0m ? 0m : value).ToString("F2", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^#SKONTO#TAGE=(?<days>[0-9]+)#PROZENT=(?<percent>[0-9]+\.[0-9]{2})(#BASISBETRAG=(?<base>-?[0-9]+\.[0-9]{2}))?#\z", RegexOptions.CultureInvariant)]
    private static partial Regex DiscountLine();
}
