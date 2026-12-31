namespace Raitung.XRechnung;

/// <summary>
/// A discount for early payment (Skonto) as XRechnung 3.0 carries it in the payment terms (BT-20), for example
/// <c>#SKONTO#TAGE=14#PROZENT=2.00#</c>. <see cref="XRechnungSkonto"/> writes and reads it.
/// </summary>
public sealed record XRechnungCashDiscount
{
    /// <summary>
    /// The number of days in which the buyer can pay with this discount (<c>TAGE</c>). The specification doesn't say
    /// from which date they count, so state it in the ordinary text if it isn't agreed otherwise.
    /// </summary>
    public required int Days { get; init; }

    /// <summary>The discount in percent (<c>PROZENT</c>), for example <c>2.25m</c> for 2.25 %.</summary>
    public required decimal Percentage { get; init; }

    /// <summary>
    /// The amount that the percentage applies to (<c>BASISBETRAG</c>), if it is only a part of the amount due, for example
    /// the material. <see langword="null"/> stands for the whole amount due (BT-115). It can be negative.
    /// </summary>
    public decimal? BaseAmount { get; init; }
}
