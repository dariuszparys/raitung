using System.Collections.Frozen;

namespace Raitung.CodeLists;

/// <summary>How the EN 16931 rules treat each VAT category in the VAT breakdown.</summary>
public static class VatCategories
{
    // S, L and M have one breakdown entry per rate (BR-S-08, BR-IG-08, BR-IP-08); the others one entry per category.
    private static readonly FrozenSet<string> s_splitByRate =
        new[] { VatCategoryCodes.StandardRate, VatCategoryCodes.CanaryIslands, VatCategoryCodes.CeutaMelilla }
            .ToFrozenSet(StringComparer.Ordinal);

    // In these categories the VAT category tax amount is zero (BR-Z-09, BR-E-09, BR-AE-09, BR-IC-09, BR-G-09, BR-O-09).
    private static readonly FrozenSet<string> s_exemptFromTax =
        new[]
        {
            VatCategoryCodes.ZeroRated, VatCategoryCodes.Exempt, VatCategoryCodes.ReverseCharge,
            VatCategoryCodes.IntraCommunitySupply, VatCategoryCodes.Export, VatCategoryCodes.OutsideScope,
        }.ToFrozenSet(StringComparer.Ordinal);

    internal static bool IsLineRate(string category, decimal? rate) => category switch
    {
        VatCategoryCodes.OutsideScope => rate is null,
        VatCategoryCodes.StandardRate => rate > 0m,
        _ when IsExemptFromTax(category) => rate == 0m,
        _ => IsSplitByRate(category) && rate >= 0m,
    };

    /// <summary>Tells whether the VAT breakdown has one entry per rate for this category (S, L, M).</summary>
    /// <param name="categoryCode">The VAT category code.</param>
    /// <returns><see langword="true"/> for categories split by rate.</returns>
    public static bool IsSplitByRate(string categoryCode) => s_splitByRate.Contains(categoryCode);

    /// <summary>Tells whether the VAT category tax amount must be zero for this category (Z, E, AE, K, G, O).</summary>
    /// <param name="categoryCode">The VAT category code.</param>
    /// <returns><see langword="true"/> for categories without tax.</returns>
    public static bool IsExemptFromTax(string categoryCode) => s_exemptFromTax.Contains(categoryCode);
}
