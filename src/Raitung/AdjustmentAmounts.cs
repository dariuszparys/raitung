namespace Raitung;

/// <summary>The amount that every allowance and charge needs. A missing one is unknown and never zero.</summary>
internal static class AdjustmentAmounts
{
    /// <summary>Why a writer refuses an adjustment without an amount.</summary>
    public const string MissingReason =
        "The allowance or charge has no amount. Set it, or set a base amount and a percentage and use InvoiceCalculator for a profile with invoice lines.";

    /// <summary>The term of the amount of a document level allowance or charge.</summary>
    public static string DocumentTerm(bool charge) => charge ? "BT-99" : "BT-92";

    /// <summary>The term of the amount of a line allowance or charge.</summary>
    public static string LineTerm(bool charge) => charge ? "BT-141" : "BT-136";

    /// <summary>The supplied amount, or the one that a base amount and a percentage give. Null if neither is there.</summary>
    public static decimal? Resolve(decimal? amount, decimal? baseAmount, decimal? percentage) =>
        baseAmount is { } basis && percentage is { } rate ? Calculation.PriceMath.Product(basis, rate, 100m) : amount;

    /// <summary>Whether neither the amount nor the values that give it are there.</summary>
    public static bool IsMissing(decimal? amount, decimal? baseAmount, decimal? percentage) =>
        amount is null && (baseAmount is null || percentage is null);
}
