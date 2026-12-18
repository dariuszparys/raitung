using Raitung.CodeLists;

namespace Raitung.Calculation;

/// <summary>Component keys for the two EXTENDED breakdown groupings in section 7.6.1.4.</summary>
internal readonly record struct VatKey(string? Category, decimal? Rate, string? Reason, string? Code)
{
    // In category O the line omits its rate and the logistics fee can supply zero.
    // They belong to the same group. The original component and breakdown rates stay on the model.
    public VatKey Group => new(Category, GroupRate(Category, Rate), Normalize(Reason), Normalize(Code));

    public static decimal? GroupRate(string? category, decimal? rate) => category == VatCategoryCodes.OutsideScope && rate == 0m ? null : rate;

    // BR-FXEXT-X-08rev compares reason text and codes using XPath normalize-space().
    private static string? Normalize(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var words = text.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : string.Join(' ', words);
    }

    public static VatKey Of(InvoiceLine line) => new(line.VatCategoryCode, line.VatRate, line.VatExemptionReason, line.VatExemptionReasonCode);

    public static VatKey Of(DocumentAllowanceCharge item) => new(item.VatCategoryCode, item.VatRate, item.VatExemptionReason, item.VatExemptionReasonCode);

    public static VatKey Of(LogisticsChargeVat tax) => new(tax.CategoryCode, tax.Rate, tax.ExemptionReason, tax.ExemptionReasonCode);

    public static VatKey Of(VatBreakdown entry) => new(entry.CategoryCode, entry.Rate, entry.ExemptionReason, entry.ExemptionReasonCode);
}

internal sealed class VatAssignments
{
    private readonly Dictionary<(string? Category, decimal? Rate), VatBreakdown?> _byRate = [];
    private readonly Dictionary<VatKey, VatBreakdown?> _byReason = [];

    public VatAssignments(ValueList<VatBreakdown> entries)
    {
        foreach (var entry in entries)
        {
            var key = VatKey.Of(entry).Group;
            if (!_byRate.TryAdd((key.Category, key.Rate), entry))
            {
                _byRate[(key.Category, key.Rate)] = null;
            }

            if (!_byReason.TryAdd(key, entry))
            {
                _byReason[key] = null;
            }
        }
    }

    // One entry per category and rate is sufficient. When a sender splits by exemption, both
    // reason fields must identify a single entry. No previous entry is normal during calculation.
    public bool TryResolve(VatKey component, out VatBreakdown? entry)
    {
        component = component.Group;
        if (!_byRate.TryGetValue((component.Category, component.Rate), out entry) || entry is not null)
        {
            return true;
        }

        return _byReason.TryGetValue(component, out entry) && entry is not null;
    }
}
