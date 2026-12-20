# Calculate from VAT-inclusive prices

Use the `Raitung` package and the [invoice from the CII example](writing-invoices.md#calculate-totals-and-write-cii).
Keep the seller, buyer and payment terms. Replace the lines on a copy.

```csharp
var quote = new VatInclusiveLine
{
    Id = "1",
    Item = new Item { Name = "Notebook" },
    Quantity = 1m,
    UnitCode = "H87",
    PriceIncludingVat = 9.99m,
    VatCategoryCode = VatCategoryCodes.StandardRate,
    VatRate = 19m,
};

var priced = quote.Calculate();
var basket = invoice with { Lines = [priced.Line] };
var calculated = InvoiceCalculator.Calculate(basket);
decimal difference = priced.QuotedAmount - calculated.Totals.AmountDue; // €0.01
```

The shop quoted €9.99. The derived net price (BT-146) is €8.39495798 per item.
The line (BT-131) rounds to €8.39. VAT on that base is €1.59, so both the invoice total
with VAT (BT-112) and the amount due (BT-115) are €9.98. The calculation preserves the quote
and leaves the one-cent difference visible. It adds no line or rounding amount.

## Order and precision

1. Supply the agreed price after item discounts, including VAT. BT-148 is the price **before**
   item discounts, excluding VAT. Leave it separate. The price covers `BaseQuantity` units
   (one by default), in the same unit as `Quantity`.
2. Derive BT-146 as price × 100 / (100 + VAT percentage) rounded half away from zero
   to eight decimals by default, as in the [EXTENDED example](extended-pricing.md#calculate-or-verify).
   Use `quote.Calculate(netPriceDecimals: 6)` to choose another precision (2–28). The ordinary
   calculator uses that same BT-146 after a write and read. Consider quantity and price basis
   when choosing precision. At high precision some XML processors reject long numbers.
3. Multiply by quantity, divide by the positive basis and round to cents. Convert each
   whole-line discount or charge from its quoted amount to net and round each to cents.
   Subtract the discounts and add the charges to obtain BT-131. For example, set
   `Allowances = [new VatInclusiveAdjustment(1.19m, "Discount", "95")]` for €1 off net at 19%.
4. Independently extend the original price by quantity and basis, apply the quoted line
   adjustments and round once at the end to get `QuotedAmount`. All cent rounding is half
   away from zero. Use negative quantities for returns and supply signed adjustments.
5. `IndicativeVat` applies the rate to BT-131 alone. `Difference` is the quote less that net
   amount and indicative VAT. **Calculate invoice VAT by group.** Two separate €9.99 lines
   give €16.78 net and €3.19 VAT together. Summing line differences would give €0.02,
   while the actual difference is €0.01.

Supply the explicit category and rate. Use zero for category Z and `null` for category O.
Missing units, invalid bases and unsupported VAT combinations raise `ArgumentException`.
Amounts and the conversion factor must fit in `decimal`. A nonzero price that would round to zero
at the selected precision raises `OverflowException`. Validate the result against the
chosen profile, including its restrictions on negative prices and exemption information.

Use `priced.Line` for ordinary CII and UBL. For [Factur-X 1.10 EXTENDED](extended-pricing.md),
`priced.ExtendedLine` also carries the quoted applied price, adjustments and line total.
It does not select a different document VAT calculation. The complete VAT-inclusive method
has additional requirements for the breakdown and document totals.

## Split a basket discount or charge

Continue the notebook example with a book at 7%. The shop gives a €1.01 **net** discount
and adds a €0.01 **net** delivery charge. Both apply to the two selected VAT groups.

```csharp
var book = quote with
{
    Id = "2", Item = new Item { Name = "Book" },
    PriceIncludingVat = 10.70m, VatRate = 7m,
};
var order = basket with { Lines = [priced.Line, book.Calculate().Line] };
ValueList<VatAllocationGroup> eligible = [new("S", 19m), new("S", 7m)];
var discount = AdjustmentAllocation.ForAllowance(order,
    new DocumentAllowanceCharge { Amount = 1.01m, ReasonCode = "95" }, eligible);
var shipping = AdjustmentAllocation.ForCharge(discount.Invoice,
    new DocumentAllowanceCharge { Amount = 0.01m, ReasonCode = "FC" }, eligible);
var adjusted = InvoiceCalculator.Calculate(shipping.Invoice);
```

| VAT | Line basis | Discount | Delivery | Taxable | VAT amount |
| --- | ---: | ---: | ---: | ---: | ---: |
| 7% | €10.00 | €0.55 | €0.01 | €9.46 | €0.66 |
| 19% | €8.39 | €0.46 | €0.00 | €7.93 | €1.51 |

The amount due is €17.39 + €2.17 = **€19.56**. The original lines and any prior
adjustments remain intact. Each allocation appends only nonzero shares to a copy.
Its stored totals stay untouched until you call `Calculate`.

For each selected category and rate, sum contributing line net amounts after line adjustments.
Ignore earlier document adjustments, logistics fees, subtotal and information lines.
The share in cents is proportional to the magnitude of this basis. Take whole cents first,
then distribute the remainder one cent at a time in decreasing order of fractional share.
Break ties by ordinal category code and then by ascending rate. The same groups receive
the same cents even if the caller changes selection or line order.

Inspect `discount.Shares` to see each basis, zero-based source line indexes, assigned
amount, reason and whether a residual cent was added. This includes groups assigned zero.
For a credit, pass the signed adjustment. All selected groups must have nonzero net bases
of the same sign. Missing, duplicate or unsuitable groups and fractional-cent adjustments
raise `ArgumentException`. Amounts and shares must be representable as exact decimal cents.
Assign percentages, inclusive adjustments, separate EXTENDED exemptions and adjustments
already tied to a single VAT group directly on the invoice.
