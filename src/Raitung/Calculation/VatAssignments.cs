namespace Raitung.Calculation;

/// <summary>Component keys for the two EXTENDED breakdown groupings in section 7.6.1.4.</summary>
internal readonly record struct VatKey(string? Category, decimal? Rate, string? Reason, string? Code)
{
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
            var key = VatKey.Of(entry);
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
        if (!_byRate.TryGetValue((component.Category, component.Rate), out entry) || entry is not null)
        {
            return true;
        }

        return _byReason.TryGetValue(component, out entry) && entry is not null;
    }
}
