namespace Raitung.Calculation;

/// <summary>How the calculator obtained an operand.</summary>
public enum CalculationOrigin
{
    /// <summary>A value present on the supplied invoice.</summary>
    Supplied,

    /// <summary>The implicit unit price basis of one.</summary>
    Default,

    /// <summary>The result of an earlier step in this trace.</summary>
    Calculated,

    /// <summary>A document adjustment from a supplied allocation.</summary>
    Allocated,
}

/// <summary>The arithmetic performed by one calculator step.</summary>
public enum CalculationOperation
{
    /// <summary>Net price times quantity divided by price basis.</summary>
    PriceProduct,

    /// <summary>Base amount times percentage divided by 100.</summary>
    Percentage,

    /// <summary>Add the operands, subtracting those marked for subtraction.</summary>
    Sum,

    /// <summary>The category has no VAT, independently of the sign of the basis.</summary>
    Exempt,
}

/// <summary>An operand in the actual calculation.</summary>
/// <param name="Field">Business term and indexed path in the supplied invoice or a preceding step.</param>
/// <param name="Value">Signed amount, quantity, basis or rate, before any subtraction.</param>
/// <param name="Origin">How the calculator obtained this value.</param>
/// <param name="Subtract">Subtract this operand in a sum.</param>
/// <param name="Share">The contributing allocation share, when supplied.</param>
public sealed record CalculationInput(
    InvoiceField Field, decimal Value, CalculationOrigin Origin = CalculationOrigin.Supplied,
    bool Subtract = false, AllocationShare? Share = null)
{
    /// <summary>Identifies the operand without disclosing amounts.</summary>
    public override string ToString() => $"{Origin} {Field.Path}";
}

/// <summary>A calculated amount with its operands and any corresponding stored amount.</summary>
/// <param name="Field">Result path and business term. A price product is an intermediate value without its own BT.</param>
/// <param name="Operation">How to combine the inputs before rounding to cents.</param>
/// <param name="Inputs">Operands in calculation order. A calculated operand references an earlier step.</param>
/// <param name="Result">The actual result after rounding.</param>
/// <param name="Rounded">True when rounding changed the numeric value.</param>
/// <param name="Stored">Value on the supplied model, when present and uniquely matched.</param>
public sealed record CalculationStep(
    InvoiceField Field, CalculationOperation Operation, ValueList<CalculationInput> Inputs,
    decimal Result, bool Rounded, CalculationInput? Stored)
{
    /// <summary>Identifies the step without disclosing amounts.</summary>
    public override string ToString() => $"{Operation} {Field.Path}";
}

/// <summary>A single run of the invoice calculator with the evidence needed to explain the balance.</summary>
public sealed class CalculationTrace
{
    internal CalculationTrace(Invoice supplied, Invoice? calculated, ValueList<CalculationStep> steps,
        ValueList<AdjustmentAllocation> allocations, ValueList<InvoiceField> missingInputs)
    {
        Supplied = supplied;
        Calculated = calculated;
        Steps = steps;
        Allocations = allocations;
        MissingInputs = missingInputs;
    }

    /// <summary>The original invoice, including its stored amounts.</summary>
    public Invoice Supplied { get; }

    /// <summary>The same result as <see cref="InvoiceCalculator.Calculate"/>, or null for insufficient detail.</summary>
    public Invoice? Calculated { get; }

    /// <summary>Steps in dependency order. Empty when a required input is missing.</summary>
    public ValueList<CalculationStep> Steps { get; }

    /// <summary>Explicitly supplied allocations, including groups with a zero share.</summary>
    public ValueList<AdjustmentAllocation> Allocations { get; }

    /// <summary>Fields that prevent a supported recalculation, such as missing detail lines or a taxable rate.</summary>
    public ValueList<InvoiceField> MissingInputs { get; }

    /// <summary>Compares the supplied amounts with this calculation and an optional checkout amount.</summary>
    /// <param name="expectedPayable">Expected payment in the invoice currency, with its sign.</param>
    /// <param name="quote">Original pricing evidence for a single-item checkout, if available.</param>
    /// <returns>Read-only comparisons. No amount is adjusted and no validation verdict is inferred.</returns>
    public InvoiceReconciliation Reconcile(decimal? expectedPayable = null, VatInclusiveLineResult? quote = null) =>
        new(this, expectedPayable, quote);
}
