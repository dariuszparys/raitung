using System.Runtime.CompilerServices;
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
/// Their allowances and charges only get an amount where none is stored and a base amount and a percentage give it. To
/// recalculate one after changing its percentage, reset its amount to <see langword="null"/> first.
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
    /// <exception cref="ArgumentException">
    /// The invoice cannot be calculated, for example because a sales line leaves out its quantity, net price or VAT category,
    /// or an allowance or charge has neither an amount nor both a base amount and a percentage.
    /// </exception>
    /// <exception cref="OverflowException">A calculated amount cannot be represented exactly as a decimal.</exception>
    public static Invoice Calculate(Invoice invoice) => CalculateCore(invoice, null);

    /// <summary>Runs the same calculation with a structured record of the contributing amounts.</summary>
    /// <param name="invoice">The invoice before calculation.</param>
    /// <param name="allocations">Optional allocations used to build this invoice, including earlier splits.</param>
    /// <returns>Supplied and calculated figures with steps, or the fields missing for recalculation.</returns>
    /// <exception cref="ArgumentException">A supplied allocation no longer matches or the calculator rejects the invoice.</exception>
    /// <exception cref="OverflowException">A calculated amount or recorded price product cannot fit exactly in a decimal.</exception>
    public static CalculationTrace Trace(Invoice invoice, ValueList<AdjustmentAllocation>? allocations = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        allocations ??= [];
        var recorder = new CalculationRecorder(invoice, allocations);
        var missing = recorder.MissingInputs();
        if (missing.Count > 0)
        {
            return new(invoice, null, [], allocations, missing);
        }

        var calculated = CalculateCore(invoice, recorder);
        return new(invoice, calculated, recorder.Steps.ToValueList(), allocations, []);
    }

    private static Invoice CalculateCore(Invoice invoice, CalculationRecorder? trace)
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

        var lines = invoice.Lines.Select((line, index) => Contributes(line) ? CalculateLine(line, index, trace) : WithPercentages(line)).ToValueList();
        var allowances = invoice.Allowances.Select(item => CalculateDocumentAdjustment(item, charge: false)).ToValueList();
        var charges = invoice.Charges.Select(item => CalculateDocumentAdjustment(item, charge: true)).ToValueList();
        var fees = invoice.LogisticsServiceCharges;
        var isXRechnung = XRechnungInvoice.IsXRechnung(invoice.SpecificationIdentifier);
        trace?.Adjustments(allowances, charges);
        var breakdown = CalculateVatBreakdown(lines, allowances, charges, fees, invoice.VatBreakdown, extended, isXRechnung, trace);

        var lineTotal = Total(106, AmountSum.Sum(lines, line => Contributes(line) ? line.NetAmount!.Value : 0m));
        decimal? allowanceTotal = allowances.Count > 0 ? Total(107, AmountSum.Sum(allowances, a => a.Amount!.Value)) : null;
        decimal? chargeTotal = charges.Count + fees.Count > 0
            ? Total(108, AmountSum.Sum(charges, c => c.Amount!.Value) + AmountSum.Sum(fees, f => f.Amount)) : null;
        var taxExclusive = Total(109, new AmountSum(lineTotal) - (allowanceTotal ?? 0m) + (chargeTotal ?? 0m));
        var vatTotal = Total(110, AmountSum.Sum(breakdown, entry => entry.TaxAmount ?? 0m));
        var taxInclusive = Total(112, new AmountSum(taxExclusive) + vatTotal);
        var previous = invoice.Totals;
        var due = new AmountSum(taxInclusive) - (previous.PrepaidAmount ?? 0m) + (previous.RoundingAmount ?? 0m);
        if (invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
        {
            due += AmountSum.Sum(invoice.ThirdPartyPayments, payment => payment.Amount ?? 0m);
        }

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
            AmountDue = Total(115, due),
        };

        return invoice with
        {
            Lines = lines,
            Allowances = allowances,
            Charges = charges,
            VatBreakdown = breakdown,
            Totals = totals,
        };

        decimal Total(int term, AmountSum amount)
        {
            var result = amount.Round().ToDecimal();
            trace?.Total(term, result, !amount.Matches(result));
            return result;
        }
    }

    /// <summary>
    /// Computes the line net amount (BT-131): quantity × (net price ÷ base quantity), rounded, plus line charges minus
    /// line allowances.
    /// </summary>
    /// <param name="line">The line. Percentage-based allowances and charges must already be computed.</param>
    /// <returns>The line net amount, rounded to two decimals.</returns>
    /// <exception cref="ArgumentException">
    /// The line has no quantity or net price, one of its allowances or charges has no amount, or its price base quantity is not positive.
    /// </exception>
    /// <exception cref="OverflowException">The line amount cannot be represented exactly as a decimal.</exception>
    public static decimal CalculateLineNetAmount(InvoiceLine line) => LineNetAmount(line, 0, null);

    private static decimal LineNetAmount(InvoiceLine line, int index, CalculationRecorder? trace)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Quantity is not { } quantity || line.Price.NetPrice is not { } netPrice)
        {
            throw new ArgumentException($"Line '{line.Id}' leaves out the quantity (BT-129) or the net price (BT-146).", nameof(line));
        }

        var baseQuantity = line.Price.BaseQuantity ?? 1m;
        if (baseQuantity <= 0m)
        {
            throw new ArgumentException($"Line '{line.Id}' needs a positive price base quantity (BT-149).", nameof(line));
        }

        if (line.Charges.Any(item => item.Amount is null) || line.Allowances.Any(item => item.Amount is null))
        {
            throw new ArgumentException($"Line '{line.Id}' has an allowance or charge without an amount (BT-136 / BT-141).", nameof(line));
        }

        if (line.Charges.Count == 0 && line.Allowances.Count == 0)
        {
            var amount = PriceMath.Product(netPrice, quantity, baseQuantity);
            trace?.Line(index, line, amount, amount, rounded: false);
            return amount;
        }

        var product = PriceMath.CentProduct(netPrice, quantity, new AmountSum(baseQuantity));
        var sum = product + AmountSum.Sum(line.Charges, charge => charge.Amount!.Value)
            - AmountSum.Sum(line.Allowances, allowance => allowance.Amount!.Value);
        var result = sum.Round().ToDecimal();
        trace?.Line(index, line, product.ToDecimal(), result, !sum.Matches(result));
        return result;
    }

    private static InvoiceLine CalculateLine(InvoiceLine line, int index, CalculationRecorder? trace)
    {
        if (LineOmissions.Category(line) is null)
        {
            throw new ArgumentException($"Line '{line.Id}' leaves out the VAT category (BT-151).", nameof(line));
        }

        var completed = line with
        {
            Allowances = line.Allowances.Select(item => CalculateLineAdjustment(item, line.Id, charge: false)).ToValueList(),
            Charges = line.Charges.Select(item => CalculateLineAdjustment(item, line.Id, charge: true)).ToValueList(),
            SubLines = WithPercentages(line.SubLines),
        };
        return completed with
        {
            NetAmount = LineNetAmount(completed, index, trace),
        };
    }

    internal static bool Contributes(InvoiceLine line) => line.SubtypeCode switch
    {
        null or LineSubtypeCodes.Detail => true,
        LineSubtypeCodes.Group or LineSubtypeCodes.Information => false,
        _ => throw new ArgumentException($"Line '{line.Id}' has an unknown subtype (BT-X-8).", nameof(line)),
    };

    private static LineAllowanceCharge CalculateLineAdjustment(LineAllowanceCharge item, string lineId, bool charge) => item with
    {
        Amount = AdjustmentAmounts.Resolve(item.Amount, item.BaseAmount, item.Percentage)
            ?? throw MissingAmount($"A{(charge ? " charge" : "n allowance")} of line '{lineId}'", AdjustmentAmounts.LineTerm(charge)),
    };

    private static DocumentAllowanceCharge CalculateDocumentAdjustment(DocumentAllowanceCharge item, bool charge) => item with
    {
        Amount = AdjustmentAmounts.Resolve(item.Amount, item.BaseAmount, item.Percentage)
            ?? throw MissingAmount($"A document level {(charge ? "charge" : "allowance")}", AdjustmentAmounts.DocumentTerm(charge)),
    };

    // Headings, remarks and sub-lines add nothing to the totals, and their other amounts stay as supplied. A percentage
    // still gives the amount of their allowances and charges if none was supplied, because the writers need it.
    private static T WithPercentages<T>(T line)
        where T : InvoiceLineBase => line with
        {
            Allowances = WithPercentages(line.Allowances),
            Charges = WithPercentages(line.Charges),
            SubLines = WithPercentages(line.SubLines),
        };

    private static ValueList<SubInvoiceLine> WithPercentages(ValueList<SubInvoiceLine> lines)
    {
        if (lines.Count == 0)
        {
            return lines;
        }

        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new ArgumentException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to calculate.", nameof(lines));
        }

        return lines.Select(WithPercentages).ToValueList();
    }

    private static ValueList<LineAllowanceCharge> WithPercentages(ValueList<LineAllowanceCharge> items) => items
        .Select(item => item.Amount is null ? item with { Amount = AdjustmentAmounts.Resolve(null, item.BaseAmount, item.Percentage) } : item)
        .ToValueList();

    private static ArgumentException MissingAmount(string subject, string term) =>
        new($"{subject} has no amount ({term}). Set it, or set a base amount and a percentage.");

    private static ValueList<VatBreakdown> CalculateVatBreakdown(
        ValueList<InvoiceLine> lines,
        ValueList<DocumentAllowanceCharge> allowances,
        ValueList<DocumentAllowanceCharge> charges,
        ValueList<LogisticsServiceCharge> fees,
        ValueList<VatBreakdown> previous,
        bool extended,
        bool isXRechnung,
        CalculationRecorder? trace)
    {
        // Keep first appearance order independently of the lookup. EXTENDED can split a single rate
        // into many different exemptions, so scanning all prior groups for each line is costly.
        var groups = new List<VatGroup>();
        var index = new Dictionary<VatKey, VatGroup>();
        var assignments = extended ? new VatAssignments(previous) : null;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Contributes(line))
            {
                // Outside EXTENDED a reason on one line is not the reason of the whole group (BT-120).
                var group = Find(extended ? VatKey.Of(line) : new VatKey(line.VatCategoryCode, line.VatRate, null, null));
                group.Taxable += line.NetAmount!.Value;
                trace?.Contribute(group.Index, trace.Lines[i], i);
            }
        }

        for (var i = 0; i < allowances.Count; i++)
        {
            var group = Find(VatKey.Of(allowances[i]));
            group.Taxable -= allowances[i].Amount!.Value;
            trace?.Contribute(group.Index, trace.Allowances[i] with { Subtract = true }, i);
        }

        for (var i = 0; i < charges.Count; i++)
        {
            var group = Find(VatKey.Of(charges[i]));
            group.Taxable += charges[i].Amount!.Value;
            trace?.Contribute(group.Index, trace.Charges[i], i);
        }

        for (var i = 0; i < fees.Count; i++)
        {
            var fee = fees[i];
            if (fee.Taxes is not [var vat])
            {
                throw new ArgumentException("A logistics charge (BG-X-42) needs one VAT assignment for calculation.", nameof(fees));
            }

            var group = Find(VatKey.Of(vat));
            group.Taxable += fee.Amount;
            trace?.Contribute(group.Index, trace.Fees[i], i);
        }

        return groups.Select(group =>
        {
            var taxable = group.Taxable.Round().ToDecimal();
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
            if (!extended && previous.Where(entry => entry.CategoryCode == group.Category && SameGroup(group, entry.Rate))
                .Select(entry => VatKey.Of(entry).Group).Distinct().Skip(1).Any())
            {
                // An EXTENDED split by reason becomes one group here. No single reason explains all of it.
                reason = new VatKey(group.Category, group.Rate, null, null);
            }

            var breakdownRate = group.Supplied?.Rate ?? group.Rate;
            if (breakdownRate is null && isXRechnung && group.Category == VatCategoryCodes.OutsideScope)
            {
                // BR-DE-14 requires BT-119 even when BR-O-05 forbids BT-152 on the lines.
                breakdownRate = 0m;
            }

            var entry = new VatBreakdown
            {
                TaxableAmount = taxable,
                TaxableAmountIncludingVat = group.Supplied?.TaxableAmountIncludingVat,
                TaxAmount = tax,
                CategoryCode = group.Category,
                Rate = breakdownRate,
                ExemptionReason = reason.Reason,
                ExemptionReasonCode = reason.Code,
            };
            trace?.Vat(group.Index, entry, group.Rate, !group.Taxable.Matches(taxable));
            return entry;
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

            var created = new VatGroup(selected, supplied, groups.Count);
            index.Add(lookup, created);
            groups.Add(created);
            return created;
        }
    }

    private static bool SameGroup(VatGroup group, decimal? rate) =>
        !VatCategories.IsSplitByRate(group.Category) || group.Rate == rate;

    private sealed class VatGroup(VatKey key, VatBreakdown? supplied, int index)
    {
        public int Index { get; } = index;

        public VatKey Key { get; } = key;

        public VatBreakdown? Supplied { get; } = supplied;

        public string Category => Key.Category!;

        public decimal? Rate => Key.Rate;

        public AmountSum Taxable { get; set; }
    }
}
