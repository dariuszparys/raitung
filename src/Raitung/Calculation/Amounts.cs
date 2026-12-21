namespace Raitung.Calculation;

/// <summary>Rounding of monetary amounts as the calculator applies it.</summary>
public static class Amounts
{
    /// <summary>
    /// Rounds to two decimals, half away from zero (commercial rounding), and never returns a negative zero.
    /// The result has a scale of two when representable, so <c>100</c> becomes <c>100.00</c>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The rounded amount.</returns>
    /// <remarks>
    /// Half away from zero makes a credit note the exact mirror of the invoice. Validators built on Saxon treat an
    /// untyped <c>-0.00</c> as not equal to zero (BR-Z-09, BR-CO-14), hence the normalisation.
    /// </remarks>
    public static decimal Round(decimal value)
    {
        var rounded = Math.Round(value + 0.00m, 2, MidpointRounding.AwayFromZero);
        return rounded == 0m ? 0.00m : rounded;
    }

    /// <summary>
    /// Rounds to two decimals the way the official Schematron rules do (<c>round(x * 100) div 100</c>, where XPath
    /// <c>round</c> rounds halves towards positive infinity).
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The rounded value.</returns>
    public static decimal RoundAsSchematron(decimal value) => new AmountSum(value).RoundAsSchematron().ToDecimal();

    /// <summary>XPath <c>round</c>: the nearest integer, halves towards positive infinity.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The rounded value.</returns>
    public static decimal XPathRound(decimal value)
    {
        var floor = Math.Floor(value);
        return value - floor >= 0.5m ? floor + 1m : floor;
    }
}
