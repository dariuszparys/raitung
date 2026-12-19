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
/// of rounded amounts. <see cref="TotalsVerifier"/> checks the ordinary EN 16931 rules BR-CO-10 to BR-CO-17.
/// See <see cref="FacturXPricing"/> for EXTENDED checks. Only top-level detail lines contribute to document and VAT totals.
/// XRechnung extension sub-lines and EXTENDED subtotal and informational lines retain their stored amounts.
/// For XRechnung category O, the VAT breakdown carries a zero rate (BT-119) even though
/// the invoice lines omit the rate (BT-152).
/// This calculation always starts from BT-146. It does not derive prices from variations, reapply price
/// adjustments, or use supplied VAT-inclusive amounts to replace net amounts.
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
    /// The completed invoice. Factur-X MINIMUM and BASIC WL invoices are returned unchanged because
    /// these profiles omit the lines needed to derive totals.
    /// </returns>
    public static Invoice Calculate(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier)
            || InvoiceProfiles.BasicWl.Matches(invoice.SpecificationIdentifier))
        {
            return invoice;
        }

        var extended = InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier);
        if (!extended && invoice.VatBreakdown.Any(entry => entry.TaxableAmountIncludingVat is not null))
        {
            throw new ArgumentException("Rebuilding a non-EXTENDED VAT breakdown would discard BT-X-629.", nameof(invoice));
        }

        var lines = invoice.Lines.Select(line => Contributes(line) ? CalculateLine(line) : line).ToValueList();
        var allowances = invoice.Allowances.Select(CalculateAllowanceCharge).ToValueList();
        var charges = invoice.Charges.Select(CalculateAllowanceCharge).ToValueList();
        var fees = invoice.LogisticsServiceCharges;
        var isXRechnung = XRechnungInvoice.IsXRechnung(invoice.SpecificationIdentifier);
        var breakdown = CalculateVatBreakdown(lines, allowances, charges, fees, invoice.VatBreakdown, extended, isXRechnung);

        var lineTotal = Sum(lines.Where(Contributes).Select(line => line.NetAmount));
        decimal? allowanceTotal = allowances.Count > 0 ? Sum(allowances.Select(a => a.Amount)) : null;
        decimal? chargeTotal = charges.Count + fees.Count > 0 ? Amounts.Round(charges.Sum(c => c.Amount) + fees.Sum(f => f.Amount)) : null;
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
        if (baseQuantity <= 0m)
        {
            throw new ArgumentException($"Line '{line.Id}' needs a positive price base quantity (BT-149).", nameof(line));
        }

        var priceAmount = PriceMath.Product(line.Price.NetPrice, line.Quantity, baseQuantity);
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

    internal static bool Contributes(InvoiceLine line) => line.SubtypeCode switch
    {
        null or LineSubtypeCodes.Detail => true,
        LineSubtypeCodes.Group or LineSubtypeCodes.Information => false,
        _ => throw new ArgumentException($"Line '{line.Id}' has an unknown subtype (BT-X-8).", nameof(line)),
    };

    private static LineAllowanceCharge CalculateAllowanceCharge(LineAllowanceCharge item) =>
        item is { BaseAmount: { } baseAmount, Percentage: { } percentage }
            ? item with { Amount = PriceMath.Product(baseAmount, percentage, 100m) }
            : item;

    private static DocumentAllowanceCharge CalculateAllowanceCharge(DocumentAllowanceCharge item) =>
        item is { BaseAmount: { } baseAmount, Percentage: { } percentage }
            ? item with { Amount = PriceMath.Product(baseAmount, percentage, 100m) }
            : item;

    private static ValueList<VatBreakdown> CalculateVatBreakdown(
        ValueList<InvoiceLine> lines,
        ValueList<DocumentAllowanceCharge> allowances,
        ValueList<DocumentAllowanceCharge> charges,
        ValueList<LogisticsServiceCharge> fees,
        ValueList<VatBreakdown> previous,
        bool extended,
        bool isXRechnung)
    {
        // Keep first appearance order independently of the lookup. EXTENDED can split a single rate
        // into many different exemptions, so scanning all prior groups for each line is costly.
        var groups = new List<VatGroup>();
        var index = new Dictionary<VatKey, VatGroup>();
        var assignments = extended ? new VatAssignments(previous) : null;

        foreach (var line in lines)
        {
            if (Contributes(line))
            {
                Find(VatKey.Of(line)).Taxable += line.NetAmount;
            }
        }

        foreach (var allowance in allowances)
        {
            Find(VatKey.Of(allowance)).Taxable -= allowance.Amount;
        }

        foreach (var charge in charges)
        {
            Find(VatKey.Of(charge)).Taxable += charge.Amount;
        }

        foreach (var fee in fees)
        {
            if (fee.Taxes is not [var vat])
            {
                throw new ArgumentException("A logistics charge (BG-X-42) needs one VAT assignment for calculation.", nameof(fees));
            }

            Find(VatKey.Of(vat)).Taxable += fee.Amount;
        }

        return groups.Select(group =>
        {
            var taxable = Amounts.Round(group.Taxable);
            var tax = group.Rate is { } rate && !VatCategories.IsExemptFromTax(group.Category)
                ? PriceMath.Product(taxable, rate, 100m)
                : 0.00m;
            var earlier = group.Supplied;
            if (earlier is null && group.Key is { Reason: null, Code: null })
            {
                earlier = previous.FirstOrDefault(entry => entry.CategoryCode == group.Category && SameGroup(group, entry.Rate))
                    ?? previous.FirstOrDefault(entry => entry.CategoryCode == group.Category);
            }

            var reason = earlier is null ? group.Key : VatKey.Of(earlier);
            var breakdownRate = group.Supplied?.Rate ?? group.Rate;
            if (breakdownRate is null && isXRechnung && group.Category == VatCategoryCodes.OutsideScope)
            {
                // BR-DE-14 requires BT-119 even when BR-O-05 forbids BT-152 on the lines.
                breakdownRate = 0m;
            }

            return new VatBreakdown
            {
                TaxableAmount = taxable,
                TaxableAmountIncludingVat = group.Supplied?.TaxableAmountIncludingVat,
                TaxAmount = tax,
                CategoryCode = group.Category,
                Rate = breakdownRate,
                ExemptionReason = reason.Reason,
                ExemptionReasonCode = reason.Code,
            };
        }).ToValueList();

        VatGroup Find(VatKey key)
        {
            if (key.Category is null)
            {
                throw new ArgumentException(
                    "A document level allowance or charge has no VAT category code (BT-95 / BT-102); the VAT breakdown cannot be computed.");
            }

            VatBreakdown? supplied = null;
            if (assignments is not null && !assignments.TryResolve(key, out supplied))
            {
                throw new ArgumentException("An EXTENDED VAT assignment is ambiguous (BG-23).", nameof(previous));
            }

            var selected = extended ? (supplied is null ? key : VatKey.Of(supplied)).Group : key;
            var lookup = extended
                ? selected
                : new VatKey(key.Category, VatCategories.IsSplitByRate(key.Category) ? key.Rate : null, null, null);
            if (index.TryGetValue(lookup, out var group))
            {
                return group;
            }

            var created = new VatGroup(selected, supplied);
            index.Add(lookup, created);
            groups.Add(created);
            return created;
        }
    }

    private static bool SameGroup(VatGroup group, decimal? rate) =>
        !VatCategories.IsSplitByRate(group.Category) || group.Rate == rate;

    private static decimal Sum(IEnumerable<decimal> amounts) => Amounts.Round(amounts.Sum());

    private sealed class VatGroup(VatKey key, VatBreakdown? supplied)
    {
        public VatKey Key { get; } = key;

        public VatBreakdown? Supplied { get; } = supplied;

        public string Category => Key.Category!;

        public decimal? Rate => Key.Rate;

        public decimal Taxable { get; set; }
    }
}
