using Raitung.CodeLists;

namespace Raitung.Calculation;

/// <summary>Calculations and independent consistency checks for Factur-X EXTENDED pricing.</summary>
/// <remarks>
/// These operations use the supplied monetary values without changing the invoice. They do not select a
/// release, run XML validation or determine whether the VAT-inclusive method is suitable for a jurisdiction.
/// </remarks>
public static class FacturXPricing
{
    /// <summary>Calculates BT-X-623 from the stored line net amount BT-131 and quantity BT-129 (BR-FXEXT-16).</summary>
    /// <param name="line">The invoice line. The price basis is BT-X-624 if supplied, otherwise BT-149 or one.</param>
    /// <returns>The effective net price at decimal precision, without rounding it to cents.</returns>
    /// <exception cref="ArgumentException">The net amount or the quantity is missing, the quantity is zero or the price basis is not positive.</exception>
    public static decimal CalculateEffectiveNetPrice(InvoiceLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var basis = line.Price.EffectiveNetPrice?.BaseQuantity ?? line.Price.BaseQuantity ?? 1m;
        if (line.Quantity is not { } quantity || quantity == 0m || basis <= 0m || line.NetAmount is not { } netAmount)
        {
            throw new ArgumentException($"Line '{line.Id}' needs BT-131, nonzero BT-129 and a positive price basis (BT-X-624) for BT-X-623.", nameof(line));
        }

        return PriceMath.Product(netAmount, basis, quantity, digits: null);
    }

    /// <summary>Calculates BT-X-330 from the applied price including VAT and line adjustments (BR-FXEXT-18).</summary>
    /// <param name="line">The line supplying BT-X-619 and BT-X-625 / BT-X-626 for each line allowance and charge.</param>
    /// <returns>The amount rounded once, after the line adjustments, half away from zero.</returns>
    /// <exception cref="ArgumentException">The basis is not positive or an input including VAT is missing.</exception>
    /// <exception cref="OverflowException">The rounded line amount cannot fit exactly in a decimal.</exception>
    public static decimal CalculateLineAmountIncludingVat(InvoiceLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return LineIncludingVat(line)?.ToDecimal() ?? throw new ArgumentException(
            $"Line '{line.Id}' needs BT-129, a positive price basis (BT-149), BT-X-619 and all applicable BT-X-625 / BT-X-626 amounts.", nameof(line));
    }

    private static AmountSum? LineIncludingVat(InvoiceLine line)
    {
        var basis = line.Price.BaseQuantity ?? 1m;
        if (basis <= 0m || line.Quantity is not { } quantity || line.Price.NetPriceVat?.PriceIncludingVat is not { } price)
        {
            return null;
        }

        AmountSum? adjustment = new AmountSum();
        foreach (var allowance in line.Allowances)
        {
            adjustment -= allowance.AmountIncludingVat;
        }

        foreach (var charge in line.Charges)
        {
            adjustment += charge.AmountIncludingVat;
        }

        return adjustment is { } offset ? PriceMath.CentProduct(price, quantity, new AmountSum(basis), offset) : null;
    }

    /// <summary>Checks an EXTENDED line's supplied bases, price changes, effective price and VAT price pairs.</summary>
    /// <param name="line">A line with its supplied amounts. One old and one new price denote a price difference.</param>
    /// <returns>
    /// Findings for inconsistent prices, and errors for a billed line without a quantity, net price or VAT category. An isolated
    /// VAT-inclusive price does not select a calculation method.
    /// </returns>
    /// <remarks>
    /// Prices can be checked before the calculation, so a missing net amount (BT-131) matters only for an effective price.
    /// <see cref="VerifyLineAndChargeTotals"/> reports it for the whole invoice.
    /// </remarks>
    public static ValueList<ValidationIssue> VerifyPrices(InvoiceLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var verifier = new Verifier();
        verifier.Prices(line);
        return verifier.Issues.ToValueList();
    }

    /// <summary>Checks EXTENDED detail lines against BT-106 and document charges and logistics fees against BT-108.</summary>
    /// <param name="invoice">The supplied Factur-X 1.09.2 or 1.10 EXTENDED invoice. Inclusive prices are optional.</param>
    /// <returns>BR-FXEXT-CO-10 and BR-FXEXT-CO-12 discrepancies at the profile's per-component tolerances.</returns>
    /// <exception cref="ArgumentException">The profile is not EXTENDED or a line has an unknown subtype.</exception>
    public static ValueList<ValidationIssue> VerifyLineAndChargeTotals(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (!InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier))
        {
            throw new ArgumentException("The line and charge checks require Factur-X EXTENDED.", nameof(invoice));
        }

        var verifier = new Verifier();
        verifier.LineTotal(invoice);
        verifier.ChargeTotal(invoice);
        return verifier.Issues.ToValueList();
    }

    /// <summary>Checks the complete VAT-inclusive method in section 7.6.3, including <see cref="VerifyPrices"/>.</summary>
    /// <param name="invoice">The EXTENDED invoice. Each component must have exactly one applicable VAT breakdown.</param>
    /// <returns>Findings for inconsistencies, missing inputs or ambiguous VAT assignments. Does not replace XML validation.</returns>
    /// <exception cref="ArgumentException">The profile is not EXTENDED or a line has an unknown subtype.</exception>
    public static ValueList<ValidationIssue> VerifyVatInclusive(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (!InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier))
        {
            throw new ArgumentException("The complete VAT-inclusive method requires Factur-X EXTENDED.", nameof(invoice));
        }

        var verifier = new Verifier();
        verifier.InclusiveTotals(invoice);
        return verifier.Issues.ToValueList();
    }

    private sealed class Verifier
    {
        public List<ValidationIssue> Issues { get; } = [];

        private void Report(string? rule, string message, IssueSeverity? severity = null) => Issues.Add(new ValidationIssue
        {
            Kind = IssueKind.BusinessRule,
            Severity = severity ?? (rule is "BR-FX-01" or "BR-FX-02" or "BR-CO-14" || rule?.StartsWith("BR-FXEXT-CO-", StringComparison.Ordinal) == true
                ? IssueSeverity.Error : IssueSeverity.Information),
            RuleId = rule,
            Message = message,
        });

        public void Prices(InvoiceLine line)
        {
            var price = line.Price;
            var id = line.Id;
            var heading = LineOmissions.Permitted(line.SubtypeCode);
            if (!heading)
            {
                // Prices can be checked before the calculation, which supplies the net amount.
                foreach (var (path, term) in LineOmissions.Missing(line).Where(value => value.Term != "BT-131"))
                {
                    Report(null, $"Line '{id}' has no {path} ({term}).", IssueSeverity.Error);
                }
            }

            Basis(price.BaseQuantity, price.BaseQuantityUnitCode, "BT-149");
            if (price.EffectiveNetPrice is { } effective)
            {
                Basis(effective.BaseQuantity, effective.BaseQuantityUnitCode, "BT-X-624");
                if ((price.NetPrice.HasValue || price.GrossPrice.HasValue) && effective.BaseQuantity != price.BaseQuantity)
                {
                    Report("BR-FX-01", $"Line '{id}' has different applied and effective price bases (BT-149 / BT-X-624).");
                }

                // Check both directions. Reconstructing cents alone can hide a large error on a small quantity.
                var basis = effective.BaseQuantity ?? price.BaseQuantity ?? 1m;
                if (line is { NetAmount: { } netAmount, Quantity: { } quantity } && (basis <= 0m || quantity == 0m
                    || !PriceMath.Matches(netAmount, effective.Amount, quantity, new AmountSum(basis), 2)
                    || !PriceMath.Matches(effective.Amount, netAmount, basis, new AmountSum(quantity), Precision(effective.Amount))))
                {
                    Report("BR-FXEXT-16", $"Line '{id}' cannot reproduce BT-131 from its effective price (BT-X-623) and quantity.");
                }
                else if (!heading && line.NetAmount is null)
                {
                    Report("BR-FXEXT-16", $"Line '{id}' needs BT-131 to check its effective price (BT-X-623).");
                }
            }

            // A heading can leave out its VAT category. The VAT of the price and the rate of the line are then all there is.
            var lineCategory = LineOmissions.Category(line);
            var rate = lineCategory is null ? VariationRate(price.NetPriceVat) : ConversionRate(lineCategory, line.VatRate);
            if (price.NetPrice is { } netPrice)
            {
                Net(netPrice, price.NetPriceVat, applied: true);
            }

            if (price.GrossPrice is { } gross)
            {
                Gross(gross, price.GrossPriceIncludingVat, price.Adjustments, rate, HasVat(price.NetPriceVat));
                // When every amount has an inclusive counterpart, those are the exact inputs.
                // The separately converted net prices may differ in their last decimal place.
                if (price.GrossPriceIncludingVat is { } inclusive && price.NetPriceVat?.PriceIncludingVat is { } net
                    && price.PriceDiscount is null && price.Adjustments.All(item => item.AmountIncludingVat.HasValue))
                {
                    if (!Adjusted(inclusive, net, includingVat: true))
                    {
                        Report("BR-FXEXT-26", $"Line '{id}' has inconsistent gross, adjustment and net prices including VAT (BT-X-619 to BT-X-622).");
                    }
                }
                else if (price.NetPrice is { } result && !Adjusted(gross, result, includingVat: false))
                {
                    Report(null, $"Line '{id}' has a net price (BT-146) different from gross less discounts plus charges.");
                }
            }

            foreach (var variation in price.GrossPriceVariations)
            {
                Basis(variation.BaseQuantity, variation.BaseQuantityUnitCode, "BT-149-1");
                var matching = price.NetPriceVariations.Where(p => p.TypeCode == variation.TypeCode
                    && p.BaseQuantity == variation.BaseQuantity && p.BaseQuantityUnitCode == variation.BaseQuantityUnitCode).ToArray();
                var ownRate = matching is [var corresponding] ? VariationRate(corresponding.Vat) : matching.Length == 0 ? rate : null;
                Gross(variation.Amount, variation.PriceIncludingVat, variation.Adjustments, ownRate, HasVat(price.NetPriceVat) || matching.Any(p => HasVat(p.Vat)));
            }

            foreach (var variation in price.NetPriceVariations)
            {
                Basis(variation.BaseQuantity, variation.BaseQuantityUnitCode, "BT-149");
                Net(variation.Amount, variation.Vat, applied: false);
            }

            if (price is { NetPrice: { } appliedNet, NetPriceVariations: [var first, var second] })
            {
                Difference(first.TypeCode, first.Amount, first.BaseQuantity, first.BaseQuantityUnitCode,
                    second.TypeCode, second.Amount, second.BaseQuantity, second.BaseQuantityUnitCode, appliedNet, "BT-146");
            }

            if (price.GrossPrice is { } applied && price.GrossPriceVariations is [var a, var b])
            {
                Difference(a.TypeCode, a.Amount, a.BaseQuantity, a.BaseQuantityUnitCode,
                    b.TypeCode, b.Amount, b.BaseQuantity, b.BaseQuantityUnitCode, applied, "BT-148");
            }

            bool Adjusted(decimal start, decimal result, bool includingVat)
            {
                var sum = PriceMath.Scaled(start) - PriceMath.Scaled(price.PriceDiscount ?? 0m);
                foreach (var item in price.Adjustments)
                {
                    var value = PriceMath.Scaled(includingVat ? item.AmountIncludingVat!.Value : item.Amount);
                    sum += item.IsCharge ? value : -value;
                }

                return sum == PriceMath.Scaled(result);
            }

            void Basis(decimal? quantity, string? unit, string term)
            {
                if (quantity is <= 0m)
                {
                    Report("BR-FX-07", $"Line '{id}' needs a positive price basis ({term}).");
                }

                if (quantity is not null && (line.Quantity is not null || !heading) && (string.IsNullOrWhiteSpace(unit) || unit != line.UnitCode))
                {
                    Report("BR-FX-02", $"Line '{id}' needs the invoiced unit (BT-130) on the price basis ({term}).");
                }
            }

            void Difference(string type1, decimal amount1, decimal? basis1, string? unit1, string type2,
                decimal amount2, decimal? basis2, string? unit2, decimal applied, string term)
            {
                if ((type1, type2) is not ((PriceTypeCodes.NewPrice, PriceTypeCodes.OldPrice) or (PriceTypeCodes.OldPrice, PriceTypeCodes.NewPrice)))
                {
                    return;
                }

                var difference = PriceMath.Scaled(amount1) - PriceMath.Scaled(amount2);
                if (basis1 != basis2 || unit1 != unit2 || basis1 != price.BaseQuantity || unit1 != price.BaseQuantityUnitCode
                    || PriceMath.Scaled(applied) != (type1 == PriceTypeCodes.NewPrice ? difference : -difference))
                {
                    Report("BR-FXEXT-15", $"Line '{id}' needs {term} to be new (AAK) minus old (AAL) on the same basis.");
                }
            }

            void Net(decimal amount, PriceVat? vat, bool applied)
            {
                if (vat?.PriceIncludingVat is { } inclusive && HasVat(vat))
                {
                    if (applied && ((vat.CategoryCode is not null && lineCategory is not null && vat.CategoryCode != lineCategory)
                        || (vat.Rate is not null && (lineCategory is not null || line.VatRate is not null) && VatKey.GroupRate(line.VatCategoryCode, vat.Rate) != VatKey.GroupRate(line.VatCategoryCode, line.VatRate))))
                    {
                        Report("BR-FXEXT-26", $"Line '{id}' has conflicting price and line VAT treatment (BG-X-4 / BG-30).");
                    }

                    var ownRate = applied ? rate : VariationRate(vat);
                    Pair(amount, inclusive, ownRate, "BT-146 / BT-X-619");
                }
            }

            decimal? VariationRate(PriceVat? vat)
            {
                var percent = vat?.Rate ?? line.VatRate;
                return (vat?.CategoryCode ?? lineCategory) is { } category ? ConversionRate(category, percent) : percent >= 0m ? percent : null;
            }

            // Without any VAT there is nothing to check a price including VAT against. That is no fault of a heading.
            bool HasVat(PriceVat? vat) => (lineCategory ?? vat?.CategoryCode) is not null || (vat?.Rate ?? line.VatRate) is not null;

            void Gross(decimal amount, decimal? inclusive, ValueList<PriceAdjustment> adjustments, decimal? percent, bool hasVat)
            {
                if (!hasVat)
                {
                    return;
                }

                Pair(amount, inclusive, percent, "BT-148 / BT-X-621");
                foreach (var adjustment in adjustments)
                {
                    Pair(adjustment.Amount, adjustment.AmountIncludingVat, percent, adjustment.IsCharge ? "BT-X-302 / BT-X-622" : "BT-147 / BT-X-620");
                }
            }

            void Pair(decimal amount, decimal? inclusive, decimal? percent, string terms)
            {
                // Prices have no fixed scale. Compare at the supplied net precision, at least cents.
                if (inclusive is { } value && (percent is null
                    || !PriceMath.Matches(amount, value, 100m, new AmountSum(100m) + percent.Value, Precision(amount))))
                {
                    Report("BR-FXEXT-26", $"Line '{id}' has inconsistent or unverifiable prices ({terms}).");
                }
            }
        }

        private static decimal? ConversionRate(string? category, decimal? rate) =>
            category is not null && VatCategories.IsExemptFromTax(category) ? 0m
            : category is not null && VatCategories.IsSplitByRate(category) && rate >= 0m ? rate : null;

        private static int Precision(decimal amount) => Math.Max(2, (int)amount.Scale);

        private static AmountSum ExcludingVat(decimal inclusive, decimal rate) =>
            PriceMath.CentProduct(inclusive, 100m, new AmountSum(100m) + rate);

        public void InclusiveTotals(Invoice invoice)
        {
            var assignments = new VatAssignments(invoice.VatBreakdown);
            var contributions = new Dictionary<VatKey, AmountSum?>();
            foreach (var entry in invoice.VatBreakdown)
            {
                var key = VatKey.Of(entry).Group;
                if (!contributions.TryAdd(key, new AmountSum()))
                {
                    contributions[key] = null;
                    Report("BR-FXEXT-25", $"Duplicate VAT breakdown for category '{entry.CategoryCode}', rate and exemption.");
                }
            }

            AmountSum? total = new AmountSum();
            var count = 0;
            foreach (var line in invoice.Lines.Where(InvoiceCalculator.Contributes))
            {
                Prices(line);
                if (LineIncludingVat(line) is not { } expected || !expected.Matches(line.AmountIncludingVat))
                {
                    Report("BR-FXEXT-18", $"Line '{line.Id}' cannot reproduce BT-X-330 from BT-X-619 and its line adjustments.");
                }

                Add(VatKey.Of(line), line.AmountIncludingVat, line.NetAmount, $"Line '{line.Id}' (BT-X-330)", isLine: true);
            }

            foreach (var allowance in invoice.Allowances)
            {
                Add(VatKey.Of(allowance), -allowance.AmountIncludingVat, -allowance.Amount, "Allowance (BT-X-627)");
            }

            foreach (var charge in invoice.Charges)
            {
                Add(VatKey.Of(charge), charge.AmountIncludingVat, charge.Amount, "Charge (BT-X-628)");
            }

            foreach (var fee in invoice.LogisticsServiceCharges)
            {
                if (fee.Taxes is not [var tax])
                {
                    Report("BR-FXEXT-25", "Each logistics charge (BG-X-42) needs one VAT assignment for calculation.");
                    return;
                }

                Add(VatKey.Of(tax), tax.AmountIncludingVat, fee.Amount, "Logistics charge (BT-X-630)");
            }

            foreach (var entry in invoice.VatBreakdown)
            {
                if (contributions[VatKey.Of(entry).Group] is { } sum && !sum.Round().Matches(entry.TaxableAmountIncludingVat))
                {
                    Report("BR-FXEXT-21", $"VAT category '{entry.CategoryCode}' has a missing or inconsistent total including VAT (BT-X-629).");
                }

                if (entry.TaxableAmountIncludingVat is { } inclusive && !SupportedSplit(entry, inclusive))
                {
                    Report("BR-FXEXT-22", $"VAT category '{entry.CategoryCode}' cannot reproduce BT-116 and BT-117 from BT-X-629.");
                }
            }

            var totals = invoice.Totals;
            if (total is { } grand && !grand.Matches(totals.TaxInclusiveTotal))
            {
                Report("BR-FXEXT-23", "BT-112 differs from the sum of contributing amounts including VAT.");
            }

            NetTotals(invoice, count);

            void Add(VatKey key, decimal? inclusive, decimal? net, string source, bool isLine = false)
            {
                count++;
                total += inclusive;
                if (!assignments.TryResolve(key, out var entry) || entry is null)
                {
                    Report("BR-FXEXT-25", $"{source} needs a unique matching VAT breakdown.");
                    return;
                }

                contributions[VatKey.Of(entry).Group] += inclusive;
                if (inclusive is null)
                {
                    Report("BR-FXEXT-25", $"{source} needs a VAT-inclusive amount.");
                }
                else if (ConversionRate(key.Category, key.Rate) is not { } percent
                    || (net is not null && !ExcludingVat(inclusive.Value, percent).Matches(net)))
                {
                    Report(isLine ? "BR-FXEXT-19" : "BR-FXEXT-20", $"{source} does not reproduce the net amount at its VAT rate.");
                }
            }
        }

        // Null if a billed line has no net amount. The sum is then unknown.
        public AmountSum? LineTotal(Invoice invoice)
        {
            // CO-10 counts every line for its tolerance, even when only detail contributes to the sum.
            var lines = AmountSum.Sum(invoice.Lines, line => InvoiceCalculator.Contributes(line) ? line.NetAmount ?? 0m : 0m).RoundAsSchematron();
            var complete = true;
            foreach (var line in LineOmissions.WithoutNetAmount(invoice))
            {
                complete = false;
                Report("BR-FXEXT-CO-10", $"Line '{line.Id}' has no net amount (BT-131), so its share of BT-106 is unknown.");
            }

            if (!complete)
            {
                return null;
            }

            Check("BR-FXEXT-CO-10", "BT-106", invoice.Totals.LineNetTotal, lines, invoice.Lines.Count);
            return lines;
        }

        // Null if an adjustment has no amount. The sum is then unknown.
        public AmountSum? ChargeTotal(Invoice invoice)
        {
            if (AdjustmentSum(invoice.Charges, "BR-FXEXT-CO-12", charge: true) is not { } sum)
            {
                return null;
            }

            var charges = sum
                + AmountSum.Sum(invoice.LogisticsServiceCharges, item => item.Amount).RoundAsSchematron();
            Check("BR-FXEXT-CO-12", "BT-108", invoice.Totals.ChargeTotal, charges, invoice.Charges.Count + invoice.LogisticsServiceCharges.Count);
            return charges;
        }

        private AmountSum? AdjustmentSum(ValueList<DocumentAllowanceCharge> items, string rule, bool charge)
        {
            if (items.Any(item => item.Amount is null))
            {
                Report(rule, $"{(charge ? "A charge" : "An allowance")} has no amount ({AdjustmentAmounts.DocumentTerm(charge)}), so its share of {(charge ? "BT-108" : "BT-107")} is unknown.");
                return null;
            }

            return AmountSum.Sum(items, item => item.Amount!.Value).RoundAsSchematron();
        }

        private void Check(string rule, string term, decimal? supplied, AmountSum expected, int components)
        {
            if (supplied is null ? components > 0 : !expected.Matches(supplied, components))
            {
                Report(rule, $"The supplied {term} does not agree with its components.");
            }
        }

        private void NetTotals(Invoice invoice, int count)
        {
            var totals = invoice.Totals;
            var lines = LineTotal(invoice);
            var allowances = AdjustmentSum(invoice.Allowances, "BR-FXEXT-CO-11", charge: false);
            if (allowances is { } allowanceSum)
            {
                Check("BR-FXEXT-CO-11", "BT-107", totals.AllowanceTotal, allowanceSum, invoice.Allowances.Count);
            }

            var charges = ChargeTotal(invoice);
            if (lines - allowances + charges is { } taxExclusive)
            {
                Check("BR-FXEXT-CO-13", "BT-109", totals.TaxExclusiveTotal, taxExclusive, count);
            }

            Check("BR-FXEXT-CO-15", "BT-109", totals.TaxExclusiveTotal, new AmountSum(totals.TaxInclusiveTotal) - (totals.VatTotal ?? 0m), count);
            if (invoice.VatBreakdown.Any(entry => entry.TaxAmount is null)
                || !AmountSum.Sum(invoice.VatBreakdown, entry => entry.TaxAmount ?? 0m).Matches(totals.VatTotal))
            {
                Report("BR-CO-14", "BT-110 must equal the sum of the VAT amounts (BT-117).");
            }

            if (invoice.VatBreakdown.Any(entry => entry.TaxableAmount is null)
                || !AmountSum.Sum(invoice.VatBreakdown, entry => entry.TaxableAmount ?? 0m).Matches(totals.TaxExclusiveTotal, count))
            {
                Report("BR-FXEXT-24", "BT-109 must agree with the sum of taxable amounts (BT-116).");
            }
        }

        private static bool SupportedSplit(VatBreakdown entry, decimal inclusive)
        {
            if (ConversionRate(entry.CategoryCode, entry.Rate) is not { } rate
                || entry.TaxableAmount is not { } net || entry.TaxAmount is not { } tax)
            {
                return false;
            }

            // Section 7.6.3.3 allows either residual, VAT on the rounded base or both shares rounded independently.
            var balances = (new AmountSum(net) + tax).Matches(inclusive);
            var taxMatches = PriceMath.CentProduct(inclusive, rate, new AmountSum(100m) + rate).Matches(tax);
            return (taxMatches && balances)
                || (ExcludingVat(inclusive, rate).Matches(net)
                    && (balances || taxMatches || PriceMath.CentProduct(net, rate, new AmountSum(100m)).Matches(tax)));
        }
    }
}
