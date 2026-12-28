using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Calculation;

/// <summary>Collects operands and results at the calculator's rounding and group assignment points.</summary>
internal sealed class CalculationRecorder
{
    private readonly Invoice _invoice;
    private readonly Dictionary<(bool Charge, int Index), AllocationShare> _shares = [];
    private readonly Dictionary<int, (List<CalculationInput> Inputs, InvoiceField Rate)> _contributions = [];
    private readonly Dictionary<VatKey, int?> _storedGroups = [];
    private readonly Dictionary<int, CalculationInput> _totals = [];
    private readonly List<CalculationInput> _taxes = [];
    private readonly List<CalculationInput> _detail = [];

    public CalculationRecorder(Invoice invoice, ValueList<AdjustmentAllocation> allocations)
    {
        _invoice = invoice;
        Lines = new CalculationInput[invoice.Lines.Count];
        Allowances = new CalculationInput[invoice.Allowances.Count];
        Charges = new CalculationInput[invoice.Charges.Count];
        Fees = invoice.LogisticsServiceCharges.Select((fee, i) =>
            new CalculationInput(new(At("LogisticsServiceCharges", i) + ".Amount", "BT-X-272"), fee.Amount)).ToArray();
        foreach (var allocation in allocations)
        {
            ArgumentNullException.ThrowIfNull(allocation);
            var charge = allocation.IsCharge;
            var assigned = charge ? allocation.Invoice.Charges : allocation.Invoice.Allowances;
            var present = charge ? invoice.Charges : invoice.Allowances;
            if (allocation.Invoice.Lines != invoice.Lines || allocation.Invoice.CurrencyCode != invoice.CurrencyCode
                || allocation.Invoice.SpecificationIdentifier != invoice.SpecificationIdentifier
                || !present.Take(assigned.Count).SequenceEqual(assigned))
            {
                throw new ArgumentException("The invoice lines or adjustments no longer match the allocation.", nameof(allocations));
            }

            var index = assigned.Count;
            for (var i = allocation.Shares.Count - 1; i >= 0; i--)
            {
                var share = allocation.Shares[i];
                if (share.Adjustment.Amount != 0m && !_shares.TryAdd((charge, --index), share))
                {
                    throw new ArgumentException("Each assigned adjustment can only be traced once.", nameof(allocations));
                }
            }
        }

        for (var i = 0; i < invoice.VatBreakdown.Count; i++)
        {
            var key = Key(invoice.VatBreakdown[i]);
            if (!_storedGroups.TryAdd(key, i))
            {
                _storedGroups[key] = null;
            }
        }
    }

    public List<CalculationStep> Steps { get; } = [];

    public CalculationInput[] Lines { get; }

    public CalculationInput[] Allowances { get; }

    public CalculationInput[] Charges { get; }

    public CalculationInput[] Fees { get; }

    public ValueList<InvoiceField> MissingInputs()
    {
        if (InvoiceProfiles.BasicWl.Matches(_invoice.SpecificationIdentifier)
            || InvoiceProfiles.Minimum.Matches(_invoice.SpecificationIdentifier)
            || !_invoice.Lines.Any(InvoiceCalculator.Contributes))
        {
            return [new("Lines", "BG-25")];
        }

        var missing = new List<InvoiceField>();
        for (var i = 0; i < _invoice.Lines.Count; i++)
        {
            var line = _invoice.Lines[i];
            if (InvoiceCalculator.Contributes(line))
            {
                if (line.Quantity is null)
                {
                    missing.Add(new(At("Lines", i) + ".Quantity", "BT-129"));
                }

                if (line.Price.NetPrice is null)
                {
                    missing.Add(new(At("Lines", i) + ".Price.NetPrice", "BT-146"));
                }

                CheckVat(line.VatCategoryCode, line.VatRate, At("Lines", i), "BT-151", "BT-152");
                CheckLineAdjustments(line.Allowances, At("Lines", i), charge: false);
                CheckLineAdjustments(line.Charges, At("Lines", i), charge: true);
            }
        }

        CheckAdjustments(_invoice.Allowances, false);
        CheckAdjustments(_invoice.Charges, true);
        for (var i = 0; i < _invoice.LogisticsServiceCharges.Count; i++)
        {
            var path = At("LogisticsServiceCharges", i) + ".Taxes";
            if (_invoice.LogisticsServiceCharges[i].Taxes is not [var vat])
            {
                missing.Add(new(path, "BT-X-273-00"));
            }
            else if (string.IsNullOrWhiteSpace(vat.CategoryCode))
            {
                missing.Add(new(path + "[0].CategoryCode", "BT-X-273"));
            }
            else if (vat.Rate is null && !VatCategories.IsExemptFromTax(vat.CategoryCode))
            {
                missing.Add(new(path + "[0].Rate", "BT-X-274"));
            }
        }

        if (_invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
        {
            for (var i = 0; i < _invoice.ThirdPartyPayments.Count; i++)
            {
                if (_invoice.ThirdPartyPayments[i].Amount is null)
                {
                    missing.Add(new(At("ThirdPartyPayments", i) + ".Amount", "BT-DEX-002"));
                }
            }
        }

        return missing.ToValueList();

        void CheckAdjustments(ValueList<DocumentAllowanceCharge> entries, bool charge)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var path = At(charge ? "Charges" : "Allowances", i);
                if (AdjustmentAmounts.IsMissing(entry.Amount, entry.BaseAmount, entry.Percentage))
                {
                    missing.Add(new(path + ".Amount", AdjustmentAmounts.DocumentTerm(charge)));
                }

                CheckVat(entry.VatCategoryCode, entry.VatRate, path,
                    charge ? "BT-102" : "BT-95", charge ? "BT-103" : "BT-96");
            }
        }

        void CheckLineAdjustments(ValueList<LineAllowanceCharge> entries, string line, bool charge)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (AdjustmentAmounts.IsMissing(entries[i].Amount, entries[i].BaseAmount, entries[i].Percentage))
                {
                    missing.Add(new(At(line + (charge ? ".Charges" : ".Allowances"), i) + ".Amount", AdjustmentAmounts.LineTerm(charge)));
                }
            }
        }

        void CheckVat(string? code, decimal? rate, string path, string categoryTerm, string rateTerm)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                missing.Add(new(path + ".VatCategoryCode", categoryTerm));
            }
            else if (rate is null && !VatCategories.IsExemptFromTax(code))
            {
                missing.Add(new(path + ".VatRate", rateTerm));
            }
        }
    }

    public void Line(int index, InvoiceLine line, decimal product, decimal result, bool rounded)
    {
        var path = At("Lines", index);
        var price = new CalculationInput(new(path + ".Price.NetPrice", "BT-146"), line.Price.NetPrice!.Value);
        var quantity = new CalculationInput(new(path + ".Quantity", "BT-129"), line.Quantity!.Value);
        var basis = new CalculationInput(new(path + ".Price.BaseQuantity", "BT-149"), line.Price.BaseQuantity ?? 1m,
            line.Price.BaseQuantity.HasValue ? CalculationOrigin.Supplied : CalculationOrigin.Default);
        var extended = Record(new(path + ".PriceProduct"), CalculationOperation.PriceProduct, [price, quantity, basis],
            product, Changed(price.Value, quantity.Value, basis.Value, product), null);

        var inputs = new List<CalculationInput> { extended };
        Add(true, line.Charges, _invoice.Lines[index].Charges);
        Add(false, line.Allowances, _invoice.Lines[index].Allowances);
        var field = new InvoiceField(path + ".NetAmount", "BT-131");
        Lines[index] = Record(field, CalculationOperation.Sum, inputs.ToValueList(), result, rounded, line.NetAmount is { } supplied ? new(field, supplied) : null);
        _detail.Add(Lines[index]);

        void Add(bool charge, ValueList<LineAllowanceCharge> items, ValueList<LineAllowanceCharge> supplied)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var term = charge ? 141 : 136;
                var entry = Adjustment(At(path + (charge ? ".Charges" : ".Allowances"), i), term, item.Amount!.Value,
                    supplied[i].Amount, item.BaseAmount, item.Percentage, null);
                inputs.Add(charge ? entry : entry with { Subtract = true });
            }
        }
    }

    public void Adjustments(ValueList<DocumentAllowanceCharge> allowances, ValueList<DocumentAllowanceCharge> charges)
    {
        Add(false, allowances, _invoice.Allowances, Allowances);
        Add(true, charges, _invoice.Charges, Charges);

        void Add(bool charge, ValueList<DocumentAllowanceCharge> items, ValueList<DocumentAllowanceCharge> supplied,
            CalculationInput[] target)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                target[i] = Adjustment(At(charge ? "Charges" : "Allowances", i), charge ? 99 : 92, item.Amount!.Value,
                    supplied[i].Amount, item.BaseAmount, item.Percentage, _shares.GetValueOrDefault((charge, i)));
            }
        }
    }

    private CalculationInput Adjustment(string path, int term, decimal amount, decimal? stored,
        decimal? basis, decimal? percentage, AllocationShare? share)
    {
        var field = new InvoiceField(path + ".Amount", Term(term));
        if (basis is not { } value || percentage is not { } rate)
        {
            return new(field, amount, share is null ? CalculationOrigin.Supplied : CalculationOrigin.Allocated, Share: share);
        }

        return Record(field, CalculationOperation.Percentage,
            [new(new(path + ".BaseAmount", Term(term + 1)), value), new(new(path + ".Percentage", Term(term + 2)), rate)],
            amount, Changed(value, rate, 100m, amount), stored is { } supplied ? new(field, supplied) : null);
    }

    public void Contribute(int group, CalculationInput input, int index)
    {
        if (!_contributions.TryGetValue(group, out var entries))
        {
            // The first contributing item supplies the group's rate. Its index can differ from
            // both the derived group index and the position in a supplier's stored breakdown.
            InvoiceField rate = input.Field.Term switch
            {
                "BT-131" => new(At("Lines", index) + ".VatRate", "BT-152"),
                "BT-92" => new(At("Allowances", index) + ".VatRate", "BT-96"),
                "BT-99" => new(At("Charges", index) + ".VatRate", "BT-103"),
                "BT-X-272" => new(At("LogisticsServiceCharges", index) + ".Taxes[0].Rate", "BT-X-274"),
                _ => throw new ArgumentOutOfRangeException(nameof(input)),
            };
            _contributions.Add(group, entries = ([], rate));
        }

        entries.Inputs.Add(input);
    }

    public void Vat(int group, VatBreakdown entry, decimal? rate, bool rounded)
    {
        var path = At("VatBreakdown", group);
        var original = _storedGroups.GetValueOrDefault(Key(entry));
        var stored = original is { } index ? _invoice.VatBreakdown[index] : null;
        var basis = Record(new(path + ".TaxableAmount", "BT-116"), CalculationOperation.Sum,
            _contributions[group].Inputs.ToValueList(), entry.TaxableAmount!.Value, rounded,
            Stored("TaxableAmount", "BT-116", stored?.TaxableAmount));
        var tax = entry.TaxAmount!.Value;
        var exempt = VatCategories.IsExemptFromTax(entry.CategoryCode);
        ValueList<CalculationInput> operands = rate is { } percent
            ? [basis, new(_contributions[group].Rate, percent)] : [basis];
        _taxes.Add(Record(new(path + ".TaxAmount", "BT-117"),
            exempt ? CalculationOperation.Exempt : CalculationOperation.Percentage, operands,
            tax, !exempt && Changed(basis.Value, rate!.Value, 100m, tax), Stored("TaxAmount", "BT-117", stored?.TaxAmount)));

        CalculationInput? Stored(string property, string term, decimal? amount) =>
            amount is { } value && original is { } i ? new(new(At("VatBreakdown", i) + "." + property, term), value) : null;
    }

    private VatKey Key(VatBreakdown entry) => InvoiceProfiles.Extended.Matches(_invoice.SpecificationIdentifier)
        ? VatKey.Of(entry).Group
        : new(entry.CategoryCode, VatCategories.IsSplitByRate(entry.CategoryCode) ? entry.Rate : null, null, null);

    public void Total(int term, decimal result, bool rounded)
    {
        var previous = _invoice.Totals;
        var (property, stored) = term switch
        {
            106 => ("LineNetTotal", previous.LineNetTotal),
            107 => ("AllowanceTotal", previous.AllowanceTotal),
            108 => ("ChargeTotal", previous.ChargeTotal),
            109 => ("TaxExclusiveTotal", previous.TaxExclusiveTotal),
            110 => ("VatTotal", previous.VatTotal),
            112 => ("TaxInclusiveTotal", previous.TaxInclusiveTotal),
            115 => ("AmountDue", previous.AmountDue),
            _ => throw new ArgumentOutOfRangeException(nameof(term)),
        };
        ValueList<CalculationInput> inputs = term switch
        {
            106 => [.. _detail],
            107 => [.. Allowances],
            108 => [.. Charges, .. Fees],
            109 => Net(),
            110 => [.. _taxes],
            112 => [_totals[109], _totals[110]],
            115 => Due(),
            _ => throw new ArgumentOutOfRangeException(nameof(term)),
        };
        var field = new InvoiceField("Totals." + property, Term(term));
        _totals[term] = Record(field, CalculationOperation.Sum, inputs, result, rounded,
            stored is { } value ? new(field, value) : null);

        ValueList<CalculationInput> Net()
        {
            var entries = new List<CalculationInput> { _totals[106] };
            if (_totals.TryGetValue(107, out var discount))
            {
                entries.Add(discount with { Subtract = true });
            }

            if (_totals.TryGetValue(108, out var charge))
            {
                entries.Add(charge);
            }

            return entries.ToValueList();
        }

        ValueList<CalculationInput> Due()
        {
            var entries = new List<CalculationInput> { _totals[112] };
            if (previous.PrepaidAmount is { } paid)
            {
                entries.Add(new(new("Totals.PrepaidAmount", "BT-113"), paid, Subtract: true));
            }

            if (previous.RoundingAmount is { } adjustment)
            {
                entries.Add(new(new("Totals.RoundingAmount", "BT-114"), adjustment));
            }

            if (_invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier)
            {
                for (var i = 0; i < _invoice.ThirdPartyPayments.Count; i++)
                {
                    var path = At("ThirdPartyPayments", i) + ".Amount";
                    entries.Add(new(new(path, "BT-DEX-002"), _invoice.ThirdPartyPayments[i].Amount!.Value));
                }
            }

            return entries.ToValueList();
        }
    }

    private CalculationInput Record(InvoiceField field, CalculationOperation operation, ValueList<CalculationInput> inputs,
        decimal result, bool rounded, CalculationInput? stored)
    {
        Steps.Add(new(field, operation, inputs, result, rounded, stored));
        return new(field, result, CalculationOrigin.Calculated);
    }

    // Compare the exact product with the actual result even when the unrounded quotient is recurring.
    private static bool Changed(decimal price, decimal quantity, decimal basis, decimal result) =>
        PriceMath.Scaled(price) * PriceMath.Scaled(quantity) != PriceMath.Scaled(result) * PriceMath.Scaled(basis);

    private static string At(string name, int index) => FormattableString.Invariant($"{name}[{index}]");

    private static string Term(int number) => FormattableString.Invariant($"BT-{number}");
}
