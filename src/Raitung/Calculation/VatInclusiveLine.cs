using Raitung.CodeLists;

namespace Raitung.Calculation;

/// <summary>A quoted line allowance or charge including VAT, at the same rate as the line.</summary>
/// <param name="AmountIncludingVat">The whole adjustment, including VAT (BT-X-625 or BT-X-626).</param>
/// <param name="Reason">Allowance or charge reason (BT-139 or BT-144).</param>
/// <param name="ReasonCode">Allowance or charge reason code (BT-140 or BT-145).</param>
public sealed record VatInclusiveAdjustment(decimal AmountIncludingVat, string? Reason = null, string? ReasonCode = null);

/// <summary>Business inputs for one line (BG-25) quoted at an agreed selling price including VAT.</summary>
public sealed record VatInclusiveLine
{
    /// <summary>Line identifier (BT-126).</summary>
    public required string Id { get; init; }

    /// <summary>Item information (BG-31).</summary>
    public required Item Item { get; init; }

    /// <summary>Invoiced quantity (BT-129). A negative quantity reverses the price contribution.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Unit for both the quantity and any price basis (BT-130, BT-150).</summary>
    public required string UnitCode { get; init; }

    /// <summary>Quantity the selling price covers (BT-149), or one when absent.</summary>
    public decimal? BaseQuantity { get; init; }

    /// <summary>Applied selling price including VAT (BT-X-619), after item discounts and before line adjustments.</summary>
    public required decimal PriceIncludingVat { get; init; }

    /// <summary>VAT category (BT-151).</summary>
    public required string VatCategoryCode { get; init; }

    /// <summary>VAT percentage (BT-152). Supply zero for zero-rated goods and null for category O.</summary>
    public required decimal? VatRate { get; init; }

    /// <summary>Line allowances including VAT (BG-27).</summary>
    public ValueList<VatInclusiveAdjustment> Allowances { get; init; } = [];

    /// <summary>Line charges including VAT (BG-28).</summary>
    public ValueList<VatInclusiveAdjustment> Charges { get; init; } = [];

    /// <summary>Derives a net price and calculates the line without inserting a balancing adjustment.</summary>
    /// <param name="netPriceDecimals">Decimal places for BT-146, from 2 through 28. Defaults to eight.</param>
    /// <returns>The quoted and calculated amounts. Use <see cref="InvoiceCalculator.Calculate"/> for VAT by group.</returns>
    /// <exception cref="ArgumentException">A required input is missing, the basis is not positive or the VAT treatment is unsupported.</exception>
    /// <exception cref="OverflowException">The price calculation exceeds decimal precision or range.</exception>
    public VatInclusiveLineResult Calculate(int netPriceDecimals = 8)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(netPriceDecimals, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(netPriceDecimals, 28);
        ArgumentException.ThrowIfNullOrWhiteSpace(Id);
        ArgumentNullException.ThrowIfNull(Item);
        ArgumentException.ThrowIfNullOrWhiteSpace(UnitCode);
        if (BaseQuantity is <= 0m)
        {
            throw new ArgumentException($"Line '{Id}' needs a positive price basis (BT-149).");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(VatCategoryCode);
        var validRate = VatCategoryCode switch
        {
            VatCategoryCodes.OutsideScope => VatRate is null,
            VatCategoryCodes.StandardRate => VatRate > 0m,
            _ when VatCategories.IsExemptFromTax(VatCategoryCode) => VatRate == 0m,
            _ => VatCategories.IsSplitByRate(VatCategoryCode) && VatRate >= 0m,
        };
        if (!validRate)
        {
            throw new ArgumentException($"Line '{Id}' needs a supported VAT category and matching rate (BT-151 / BT-152).");
        }

        var rate = VatRate ?? 0m;
        var divisor = 100m + rate;
        if (divisor - 100m != rate)
        {
            throw new OverflowException($"Line '{Id}' cannot represent 100 plus the VAT rate exactly.");
        }

        var netPrice = PriceMath.Product(PriceIncludingVat, 100m, divisor, digits: netPriceDecimals);
        if (netPrice == 0m && PriceIncludingVat != 0m)
        {
            throw new OverflowException($"Line '{Id}' has a net price smaller than the selected precision permits.");
        }

        var price = new PriceDetails
        {
            NetPrice = netPrice,
            BaseQuantity = BaseQuantity,
            BaseQuantityUnitCode = BaseQuantity is null ? null : UnitCode,
        };
        var line = new InvoiceLine
        {
            Id = Id, Item = Item, Quantity = Quantity, UnitCode = UnitCode,
            VatCategoryCode = VatCategoryCode, VatRate = VatRate, Price = price,
            Allowances = Allowances.Select(Convert).ToValueList(),
            Charges = Charges.Select(Convert).ToValueList(),
        };
        line = line with { NetAmount = InvoiceCalculator.CalculateLineNetAmount(line) };

        var extended = line with
        {
            Price = price with { NetPriceVat = new PriceVat { PriceIncludingVat = PriceIncludingVat } },
            Allowances = Include(line.Allowances, Allowances),
            Charges = Include(line.Charges, Charges),
        };
        var quoted = FacturXPricing.CalculateLineAmountIncludingVat(extended);
        return new VatInclusiveLineResult(line, extended with { AmountIncludingVat = quoted }, quoted, PriceMath.Product(line.NetAmount, rate, 100m));

        LineAllowanceCharge Convert(VatInclusiveAdjustment item) => new()
        {
            Amount = PriceMath.Product(item.AmountIncludingVat, 100m, divisor),
            Reason = item.Reason,
            ReasonCode = item.ReasonCode,
        };

        static ValueList<LineAllowanceCharge> Include(ValueList<LineAllowanceCharge> items, ValueList<VatInclusiveAdjustment> quotes) =>
            items.Select((item, index) => item with { AmountIncludingVat = quotes[index].AmountIncludingVat }).ToValueList();
    }
}

/// <summary>Calculated line (BG-25) and a comparison with the quoted amount before document adjustments.</summary>
public sealed class VatInclusiveLineResult
{
    internal VatInclusiveLineResult(InvoiceLine line, InvoiceLine extendedLine, decimal quotedAmount, decimal indicativeVat)
    {
        Line = line;
        ExtendedLine = extendedLine;
        QuotedAmount = quotedAmount;
        IndicativeVat = indicativeVat;
    }

    /// <summary>Line with the derived net price (BT-146) and net amount (BT-131) for ordinary CII or UBL calculation.</summary>
    public InvoiceLine Line { get; }

    /// <summary>Same line with the quoted amounts (BT-X-619, BT-X-625/626 and BT-X-330) for Factur-X 1.10 EXTENDED.</summary>
    public InvoiceLine ExtendedLine { get; }

    /// <summary>Quoted line amount including VAT (BT-X-330), rounded once after line adjustments.</summary>
    public decimal QuotedAmount { get; }

    /// <summary>VAT on BT-131 in isolation. Actual VAT (BT-117) is calculated on the whole group.</summary>
    public decimal IndicativeVat { get; }

    /// <summary>Quoted amount minus BT-131 and indicative VAT. Do not sum these differences to infer a checkout discrepancy.</summary>
    public decimal Difference => QuotedAmount - Line.NetAmount - IndicativeVat;
}
