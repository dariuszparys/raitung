namespace Raitung.Calculation;

/// <summary>What the available calculation and payment evidence establishes.</summary>
public enum ReconciliationOutcome
{
    /// <summary>The compared figures agree. This says nothing about XML validity.</summary>
    Match,

    /// <summary>At least one stored figure differs from the calculation. Inspect the first difference.</summary>
    InvoiceDifference,

    /// <summary>The original single-line quote and the trace account for the difference after rounding.</summary>
    QuoteRounding,

    /// <summary>The expected payment differs, but the available inputs do not establish why.</summary>
    UnexplainedCheckoutDifference,

    /// <summary>The calculation or the comparison lacks required detail.</summary>
    InsufficientEvidence,
}

/// <summary>Amounts in the invoice currency. Differences retain their sign.</summary>
/// <param name="Field">Business term and calculated path.</param>
/// <param name="Stored">Amount on the supplied invoice, if known.</param>
/// <param name="Calculated">Result of the trace, if known.</param>
/// <param name="Expected">Checkout amount, applicable to BT-115 only.</param>
/// <param name="StoredField">Corresponding stored field, when its path differs after VAT grouping.</param>
/// <remarks>A difference is null if either input is missing or the exact difference cannot fit in a decimal.</remarks>
public sealed record ReconciledAmount(
    InvoiceField Field, decimal? Stored, decimal? Calculated, decimal? Expected = null, InvoiceField? StoredField = null)
{
    /// <summary>Stored minus calculated.</summary>
    public decimal? StoredMinusCalculated => Difference(Stored, Calculated);

    /// <summary>Expected minus stored.</summary>
    public decimal? ExpectedMinusStored => Difference(Expected, Stored);

    /// <summary>Expected minus calculated.</summary>
    public decimal? ExpectedMinusCalculated => Difference(Expected, Calculated);

    /// <summary>Identifies the business term without printing invoice values.</summary>
    public override string ToString() => $"{Field.Term} ({Field.Path})";

    private static decimal? Difference(decimal? left, decimal? right)
    {
        if (left is not { } a || right is not { } b)
        {
            return null;
        }

        // Differences retain the scale of the supplied operands, including whole units.
        var scale = Math.Max(a.Scale, b.Scale);
        var units = PriceMath.Scaled(a, scale) - PriceMath.Scaled(b, scale);
        return PriceMath.TryToDecimal(units, scale, out var result) ? result : null;
    }
}

/// <summary>Comparison of stored, calculated and optional checkout amounts without modifying any of them.</summary>
public sealed class InvoiceReconciliation
{
    internal InvoiceReconciliation(CalculationTrace trace, decimal? expectedPayable, VatInclusiveLineResult? quote)
    {
        Trace = trace;
        QuotedAmount = quote?.QuotedAmount;
        var stored = trace.Supplied.Totals;
        var calculated = trace.Calculated?.Totals;
        Gross = new(new("Totals.TaxInclusiveTotal", "BT-112"), stored.TaxInclusiveTotal, calculated?.TaxInclusiveTotal);
        Payable = new(new("Totals.AmountDue", "BT-115"), stored.AmountDue, calculated?.AmountDue, expectedPayable);
        if (trace.Calculated is not { } result)
        {
            Outcome = ReconciliationOutcome.InsufficientEvidence;
            return;
        }

        var differences = new List<ReconciledAmount>();
        foreach (var step in trace.Steps)
        {
            if (step.Operation == CalculationOperation.PriceProduct)
            {
                continue;
            }

            // A stale header adjustment can survive even if the corresponding list is empty.
            if (step.Field.Term == "BT-109")
            {
                if (stored.AllowanceTotal is not null and not 0m && result.Totals.AllowanceTotal is null)
                {
                    differences.Add(new(new("Totals.AllowanceTotal", "BT-107"), stored.AllowanceTotal, null));
                }

                if (stored.ChargeTotal is not null and not 0m && result.Totals.ChargeTotal is null)
                {
                    differences.Add(new(new("Totals.ChargeTotal", "BT-108"), stored.ChargeTotal, null));
                }
            }

            if (step.Stored?.Value != step.Result)
            {
                var original = step.Stored?.Field;
                differences.Add(step.Field.Term switch
                {
                    "BT-112" => Gross,
                    "BT-115" => Payable,
                    _ => new(step.Field, step.Stored?.Value, step.Result, StoredField: original != step.Field ? original : null),
                });
            }
        }

        Differences = differences.ToValueList();
        if (Differences.Count > 0)
        {
            Outcome = Differences[0] is { Stored: not null, Calculated: not null }
                ? ReconciliationOutcome.InvoiceDifference : ReconciliationOutcome.InsufficientEvidence;
        }
        else if (trace.Supplied.VatBreakdown.Count != result.VatBreakdown.Count)
        {
            Outcome = ReconciliationOutcome.InsufficientEvidence;
        }
        else if (!expectedPayable.HasValue || expectedPayable == Payable.Stored)
        {
            Outcome = ReconciliationOutcome.Match;
        }
        else
        {
            Outcome = quote is not null && ExplainsCheckout(quote)
                ? ReconciliationOutcome.QuoteRounding : ReconciliationOutcome.UnexplainedCheckoutDifference;
        }
    }

    /// <summary>The calculator run used in this comparison.</summary>
    public CalculationTrace Trace { get; }

    /// <summary>The amount comparison independent of any validation findings.</summary>
    public ReconciliationOutcome Outcome { get; }

    /// <summary>Invoice total with VAT (BT-112), before payments and rounding adjustments.</summary>
    public ReconciledAmount Gross { get; }

    /// <summary>Amount due (BT-115), including any supplied rounding adjustment.</summary>
    public ReconciledAmount Payable { get; }

    /// <summary>The supplied single-line quote, kept separate from expected payment.</summary>
    public decimal? QuotedAmount { get; }

    /// <summary>
    /// Unequal or unavailable stored and derived amounts in trace order, independent of the checkout comparison.
    /// The first identifies where the figures diverge. Confirm the inputs before making a correction.
    /// </summary>
    public ValueList<ReconciledAmount> Differences { get; } = [];

    private bool ExplainsCheckout(VatInclusiveLineResult quote)
    {
        var invoice = Trace.Supplied;
        return invoice.Lines is [var line] && (line == quote.Line || line == quote.ExtendedLine)
            && invoice.Allowances.Count == 0 && invoice.Charges.Count == 0 && invoice.LogisticsServiceCharges.Count == 0
            && invoice.ThirdPartyPayments.Count == 0 && invoice.Totals.PrepaidAmount is null or 0m
            && invoice.Totals.RoundingAmount is null or 0m
            && quote.QuotedAmount == Payable.Expected && quote.IndicativeVat == invoice.Totals.VatTotal
            && Payable.ExpectedMinusCalculated is { } difference && difference != 0m && quote.Difference == difference;
    }
}
