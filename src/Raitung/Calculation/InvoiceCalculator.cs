using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Calculation;

/// <summary>
/// Computes the derived amounts of an invoice the way EN 16931 defines them: line net amounts (BT-131), allowance and
/// charge amounts given as a percentage, the VAT breakdown (BG-23) and the document totals (BG-22).
/// </summary>
/// <remarks>
/// <para>
/// Every amount is rounded to two decimals where EN 16931 defines it (<see cref="Amounts.Round"/>); sums are exact sums
/// of rounded amounts. That keeps the result consistent with the rules BR-CO-10 to BR-CO-17, which
/// <see cref="TotalsVerifier"/> checks. Only top-level lines contribute to document and VAT totals.
/// XRechnung extension sub-lines retain their stored amounts.
/// </para>
/// <para>
/// Inputs that cannot be derived are taken from the invoice passed in: the paid amount (BT-113), the rounding amount
/// (BT-114), third party payments (BT-DEX-002) on XRechnung extension invoices, the VAT total in accounting currency
/// (BT-111), and the exemption reasons (BT-120, BT-121) of existing VAT
/// breakdown entries with the same category (and rate, for categories that are split by rate).
/// </para>
/// </remarks>
public static class InvoiceCalculator
{
    /// <summary>Returns a copy of the invoice with all derived amounts computed.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>
    /// The completed invoice. A Factur-X MINIMUM invoice is returned unchanged: it has no lines to derive its totals from.
    /// </returns>
    public static Invoice Calculate(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier))
        {
            return invoice;
        }

        var lines = invoice.Lines.Select(CalculateLine).ToValueList();
        var allowances = invoice.Allowances.Select(CalculateAllowanceCharge).ToValueList();
        var charges = invoice.Charges.Select(CalculateAllowanceCharge).ToValueList();
        var breakdown = CalculateVatBreakdown(lines, allowances, charges, invoice.VatBreakdown);

        var lineTotal = Sum(lines.Select(line => line.NetAmount));
        decimal? allowanceTotal = allowances.Count > 0 ? Sum(allowances.Select(a => a.Amount)) : null;
        decimal? chargeTotal = charges.Count > 0 ? Sum(charges.Select(c => c.Amount)) : null;
        var taxExclusive = Amounts.Round(lineTotal - (allowanceTotal ?? 0m) + (chargeTotal ?? 0m));
        var vatTotal = Sum(breakdown.Select(entry => entry.TaxAmount ?? 0m));
        var taxInclusive = Amounts.Round(taxExclusive + vatTotal);
        var previous = invoice.Totals;
        var thirdPartyTotal = invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier
            ? invoice.ThirdPartyPayments.Sum(payment => payment.Amount ?? 0m)
            : 0m;
        var amountDue = Amounts.Round(taxInclusive - (previous.PrepaidAmount ?? 0m) + (previous.RoundingAmount ?? 0m) + thirdPartyTotal);

        var totals = new DocumentTotals
        {
            LineNetTotal = lineTotal,
            AllowanceTotal = allowanceTotal,
            ChargeTotal = chargeTotal,
            TaxExclusiveTotal = taxExclusive,
            VatTotal = vatTotal,
            VatTotalInAccountingCurrency = previous.VatTotalInAccountingCurrency,
            TaxInclusiveTotal = taxInclusive,
            PrepaidAmount = previous.PrepaidAmount,
            RoundingAmount = previous.RoundingAmount,
            AmountDue = amountDue,
        };

        return invoice with
        {
            Lines = lines,
            Allowances = allowances,
            Charges = charges,
            VatBreakdown = breakdown,
            Totals = totals,
        };
    }

    /// <summary>
    /// Computes the line net amount (BT-131): quantity × (net price ÷ base quantity), rounded, plus line charges minus
    /// line allowances.
    /// </summary>
    /// <param name="line">The line. Percentage-based allowances and charges must already be computed.</param>
    /// <returns>The line net amount, rounded to two decimals.</returns>
    public static decimal CalculateLineNetAmount(InvoiceLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var baseQuantity = line.Price.BaseQuantity ?? 1m;
        if (baseQuantity == 0m)
        {
            throw new ArgumentException($"Line '{line.Id}' has a price base quantity (BT-149) of zero.", nameof(line));
        }

        var priceAmount = Amounts.Round(line.Quantity * line.Price.NetPrice / baseQuantity);
        var charges = line.Charges.Sum(charge => charge.Amount);
        var allowances = line.Allowances.Sum(allowance => allowance.Amount);
        return Amounts.Round(priceAmount + charges - allowances);
    }

    private static InvoiceLine CalculateLine(InvoiceLine line)
    {
        var completed = line with
        {
            Allowances = line.Allowances.Select(CalculateAllowanceCharge).ToValueList(),
            Charges = line.Charges.Select(CalculateAllowanceCharge).ToValueList(),
        };
        return completed with { NetAmount = CalculateLineNetAmount(completed) };
    }

    private static LineAllowanceCharge CalculateAllowanceCharge(LineAllowanceCharge item) =>
        item is { BaseAmount: { } baseAmount, Percentage: { } percentage }
            ? item with { Amount = Amounts.Round(baseAmount * percentage / 100m) }
            : item;

    private static DocumentAllowanceCharge CalculateAllowanceCharge(DocumentAllowanceCharge item) =>
        item is { BaseAmount: { } baseAmount, Percentage: { } percentage }
            ? item with { Amount = Amounts.Round(baseAmount * percentage / 100m) }
            : item;

    private static ValueList<VatBreakdown> CalculateVatBreakdown(
        ValueList<InvoiceLine> lines,
        ValueList<DocumentAllowanceCharge> allowances,
        ValueList<DocumentAllowanceCharge> charges,
        ValueList<VatBreakdown> previous)
    {
        // Groups in order of first appearance: lines, then allowances, then charges.
        var groups = new List<VatGroup>();

        foreach (var line in lines)
        {
            Find(groups, line.VatCategoryCode, line.VatRate).Taxable += line.NetAmount;
        }

        foreach (var allowance in allowances)
        {
            Find(groups, allowance.VatCategoryCode, allowance.VatRate).Taxable -= allowance.Amount;
        }

        foreach (var charge in charges)
        {
            Find(groups, charge.VatCategoryCode, charge.VatRate).Taxable += charge.Amount;
        }

        return groups.Select(group =>
        {
            var taxable = Amounts.Round(group.Taxable);
            var tax = group.Rate is { } rate && !VatCategories.IsExemptFromTax(group.Category)
                ? Amounts.Round(taxable * rate / 100m)
                : 0.00m;
            var earlier = previous.FirstOrDefault(entry => entry.CategoryCode == group.Category && SameGroup(group, entry.Rate))
                ?? previous.FirstOrDefault(entry => entry.CategoryCode == group.Category);
            return new VatBreakdown
            {
                TaxableAmount = taxable,
                TaxAmount = tax,
                CategoryCode = group.Category,
                Rate = group.Rate,
                ExemptionReason = earlier?.ExemptionReason,
                ExemptionReasonCode = earlier?.ExemptionReasonCode,
            };
        }).ToValueList();
    }

    private static VatGroup Find(List<VatGroup> groups, string? category, decimal? rate)
    {
        if (category is null)
        {
            throw new ArgumentException(
                "A document level allowance or charge has no VAT category code (BT-95 / BT-102); the VAT breakdown cannot be computed.");
        }

        foreach (var group in groups)
        {
            if (group.Category == category && SameGroup(group, rate))
            {
                return group;
            }
        }

        var created = new VatGroup(category, rate);
        groups.Add(created);
        return created;
    }

    private static bool SameGroup(VatGroup group, decimal? rate) =>
        !VatCategories.IsSplitByRate(group.Category) || group.Rate == rate;

    private static decimal Sum(IEnumerable<decimal> amounts) => Amounts.Round(amounts.Sum());

    private sealed class VatGroup(string category, decimal? rate)
    {
        public string Category { get; } = category;

        public decimal? Rate { get; } = rate;

        public decimal Taxable { get; set; }
    }
}
