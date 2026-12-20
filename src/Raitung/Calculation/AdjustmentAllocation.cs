using System.Numerics;
using Raitung.CodeLists;

namespace Raitung.Calculation;

/// <summary>A category and rate selected for a document adjustment.</summary>
/// <param name="CategoryCode">Line VAT category (BT-151).</param>
/// <param name="Rate">Line VAT rate (BT-152). Use null for category O.</param>
public sealed record VatAllocationGroup(string CategoryCode, decimal? Rate);

/// <summary>One contribution to a group's allocation basis.</summary>
/// <param name="LineIndex">Zero-based index in <see cref="Invoice.Lines"/>.</param>
/// <param name="NetAmount">Calculated BT-131 after line allowances and charges.</param>
public sealed record AllocationLine(int LineIndex, decimal NetAmount);

/// <summary>A document adjustment apportioned to one VAT group.</summary>
/// <param name="Adjustment">The assigned allowance (BG-20) or charge (BG-21), including a possible zero share.</param>
/// <param name="Basis">Sum of the participating line net amounts, before document adjustments.</param>
/// <param name="Lines">The contributing invoice lines in document order.</param>
/// <param name="ReceivedResidualCent">Whether one more cent in magnitude was assigned after truncation.</param>
public sealed record AllocationShare(
    DocumentAllowanceCharge Adjustment, decimal Basis, ValueList<AllocationLine> Lines, bool ReceivedResidualCent);

/// <summary>An explicit split of a fixed document-level net amount across selected VAT groups.</summary>
/// <remarks>
/// Shares use the absolute net basis of each selected group. All selected bases must have the same sign.
/// Distribute residual cents by descending fractional remainder, then ordinal category and ascending rate.
/// Preserve the caller's amount sign. No existing adjustment is reassigned.
/// </remarks>
public sealed class AdjustmentAllocation
{
    private static readonly BigInteger s_cent = PriceMath.Scaled(0.01m);

    private AdjustmentAllocation(Invoice source, DocumentAllowanceCharge original, bool isCharge, ValueList<AllocationShare> shares)
    {
        Original = original;
        IsCharge = isCharge;
        Shares = shares;
        var added = shares.Select(s => s.Adjustment).Where(a => a.Amount != 0m);
        Invoice = isCharge
            ? source with { Charges = [.. source.Charges, .. added] }
            : source with { Allowances = [.. source.Allowances, .. added] };
    }

    /// <summary>The unassigned net amount and reason supplied by the caller.</summary>
    public DocumentAllowanceCharge Original { get; }

    /// <summary>True for a charge (BG-21), false for an allowance (BG-20).</summary>
    public bool IsCharge { get; }

    /// <summary>All selected groups in ordinal category and ascending rate order, including zero shares.</summary>
    public ValueList<AllocationShare> Shares { get; }

    /// <summary>A copy with nonzero shares appended. Call <see cref="InvoiceCalculator.Calculate"/> to update totals.</summary>
    public Invoice Invoice { get; }

    /// <summary>Splits and appends an allowance (BG-20).</summary>
    /// <param name="invoice">Source invoice. Its contributing lines supply the bases.</param>
    /// <param name="allowance">Fixed unassigned amount (BT-92) in whole cents, with its reason and optional code.</param>
    /// <param name="groups">Distinct eligible VAT groups.</param>
    /// <returns>The allocation and invoice with the assigned allowances.</returns>
    /// <exception cref="ArgumentException">The adjustment or a requested basis is missing or unsuitable.</exception>
    public static AdjustmentAllocation ForAllowance(Invoice invoice, DocumentAllowanceCharge allowance, ValueList<VatAllocationGroup> groups) =>
        Allocate(invoice, allowance, groups, isCharge: false);

    /// <summary>Splits and appends a charge (BG-21).</summary>
    /// <param name="invoice">Source invoice. Its contributing lines supply the bases.</param>
    /// <param name="charge">Fixed unassigned amount (BT-99) in whole cents, with its reason and optional code.</param>
    /// <param name="groups">Distinct eligible VAT groups.</param>
    /// <returns>The allocation and invoice with the assigned charges.</returns>
    /// <exception cref="ArgumentException">The adjustment or a requested basis is missing or unsuitable.</exception>
    public static AdjustmentAllocation ForCharge(Invoice invoice, DocumentAllowanceCharge charge, ValueList<VatAllocationGroup> groups) =>
        Allocate(invoice, charge, groups, isCharge: true);

    private static AdjustmentAllocation Allocate(
        Invoice invoice, DocumentAllowanceCharge item, ValueList<VatAllocationGroup> groups, bool isCharge)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(groups);
        if (item.VatCategoryCode is not null || item.VatRate is not null || item.VatExemptionReason is not null
            || item.VatExemptionReasonCode is not null || item.BaseAmount is not null || item.Percentage is not null
            || item.AmountIncludingVat is not null || item.Amount != Amounts.Round(item.Amount))
        {
            throw new ArgumentException("Supply an unassigned fixed net amount in whole cents.", nameof(item));
        }

        if (groups.Count == 0 || InvoiceProfiles.BasicWl.Matches(invoice.SpecificationIdentifier)
            || InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier))
        {
            throw new ArgumentException("Allocation needs selected VAT groups and a profile with invoice lines.", nameof(groups));
        }

        var selected = new Dictionary<VatAllocationGroup, Basis>();
        foreach (var group in groups)
        {
            if (group is null || string.IsNullOrWhiteSpace(group.CategoryCode) || !VatCategories.IsLineRate(group.CategoryCode, group.Rate)
                || !selected.TryAdd(group, new Basis(group)))
            {
                throw new ArgumentException("Select distinct VAT categories with matching line rates.", nameof(groups));
            }
        }

        // Reuse the calculator's treatment of line discounts, informational lines and exemption splits.
        // Document charges, fees and prior allocations never increase a line's weight.
        var calculated = InvoiceCalculator.Calculate(invoice);
        for (var index = 0; index < calculated.Lines.Count; index++)
        {
            var line = calculated.Lines[index];
            if (InvoiceCalculator.Contributes(line) && selected.TryGetValue(new(line.VatCategoryCode, line.VatRate), out var basis))
            {
                if (line.Price.BaseQuantityUnitCode is { } unit && unit != line.UnitCode)
                {
                    throw new ArgumentException($"Line '{line.Id}' has incompatible quantity and price units.", nameof(invoice));
                }

                basis.Lines.Add(new(index, line.NetAmount));
                basis.Cents += PriceMath.Scaled(line.NetAmount) / s_cent;
            }
        }

        if (InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier))
        {
            foreach (var entry in calculated.VatBreakdown)
            {
                if (selected.TryGetValue(new(entry.CategoryCode, VatKey.GroupRate(entry.CategoryCode, entry.Rate)), out var basis))
                {
                    if (basis.Entry is not null)
                    {
                        throw new ArgumentException("Assign adjustments for split EXTENDED exemption groups explicitly.", nameof(groups));
                    }

                    basis.Entry = entry;
                }
            }
        }

        var ordered = selected.Values.OrderBy(b => b.Group.CategoryCode, StringComparer.Ordinal).ThenBy(b => b.Group.Rate).ToArray();
        BigInteger total = 0;
        foreach (var basis in ordered)
        {
            if (basis.Cents.IsZero)
            {
                throw new ArgumentException(FormattableString.Invariant(
                    $"VAT group {basis.Group.CategoryCode} at {basis.Group.Rate}% has no lines or a zero net basis."), nameof(groups));
            }

            if (basis.Cents.Sign != ordered[0].Cents.Sign)
            {
                throw new ArgumentException("Selected VAT group bases must have the same sign.", nameof(groups));
            }

            total += BigInteger.Abs(basis.Cents);
        }

        var amount = BigInteger.Abs(PriceMath.Scaled(item.Amount)) / s_cent;
        var remaining = amount;
        foreach (var basis in ordered)
        {
            basis.Share = BigInteger.DivRem(amount * BigInteger.Abs(basis.Cents), total, out var remainder);
            basis.Remainder = remainder;
            remaining -= basis.Share;
        }

        // The leftover cents are fewer than the number of groups. OrderByDescending is stable on ties.
        foreach (var basis in ordered.OrderByDescending(b => b.Remainder).Take((int)remaining))
        {
            basis.Share++;
            basis.ExtraCent = true;
        }

        return new AdjustmentAllocation(invoice, item, isCharge, ordered.Select(b => b.ToShare(item)).ToValueList());
    }

    private sealed class Basis(VatAllocationGroup group)
    {
        public VatAllocationGroup Group { get; } = group;
        public List<AllocationLine> Lines { get; } = [];
        public VatBreakdown? Entry { get; set; }
        public BigInteger Cents { get; set; }
        public BigInteger Share { get; set; }
        public BigInteger Remainder { get; set; }
        public bool ExtraCent { get; set; }

        public AllocationShare ToShare(DocumentAllowanceCharge item)
        {
            var assigned = item with
            {
                Amount = FromCents(item.Amount < 0m ? -Share : Share),
                VatCategoryCode = Group.CategoryCode,
                VatRate = Group.Rate,
                VatExemptionReason = Entry?.ExemptionReason,
                VatExemptionReasonCode = Entry?.ExemptionReasonCode,
            };
            return new(assigned, FromCents(Cents), Lines.ToValueList(), ExtraCent);
        }

        private static decimal FromCents(BigInteger cents)
        {
            var units = BigInteger.DivRem(cents, 100, out var remainder);
            var amount = (decimal)units + ((decimal)remainder / 100m);
            if (PriceMath.Scaled(amount) != cents * s_cent)
            {
                throw new OverflowException("An allocation amount cannot be represented exactly as a decimal.");
            }

            return Amounts.Round(amount);
        }
    }
}
