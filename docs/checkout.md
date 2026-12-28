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
Amounts, the conversion factor and the requested `Difference` must fit exactly in `decimal`.
An unrepresentable result or a nonzero price that would round to zero at the selected precision
raises `OverflowException`. Validate the result against the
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

## Trace the calculation to the amount due

Call `InvoiceCalculator.Trace` to calculate once and record the operands. Keep the original
selling quote with your checkout data. The ordinary invoice line contains the net price and
cannot reconstruct the shop's original quote.

```csharp
var trace = InvoiceCalculator.Trace(basket);
if (trace.Calculated is { } result)
{
    decimal remaining = priced.QuotedAmount - result.Totals.AmountDue; // €0.01
    foreach (var step in trace.Steps)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"{step.Field.Path} = {step.Result:0.00} (rounded = {step.Rounded})"));
    }
}
else
{
    foreach (InvoiceField input in trace.MissingInputs)
        Console.WriteLine(input.Path);
}
```

For the notebook, `Lines[0].PriceProduct` combines BT-146 (€8.39495798), BT-129 (1)
and the default BT-149 (1). The rounded product is €8.39. With no line adjustments
`Lines[0].NetAmount` stays €8.39. The first VAT group uses this line as its basis.
`VatBreakdown[0].TaxAmount` rounds €8.39 × 19% to €1.59. `Totals.TaxInclusiveTotal`
and `Totals.AmountDue` are both €9.98. Adding a supplied BT-114 of €0.01 to a copy
only changes the amount due. That input is distinct from a step with `Rounded = true`.

For the mixed basket, pass both splits to retain the groups that received zero
and see which share received a residual cent.

```csharp
var mixedTrace = InvoiceCalculator.Trace(shipping.Invoice, [discount, shipping]);
var group = mixedTrace.Steps.Single(s => s.Field.Path == "VatBreakdown[1].TaxableAmount");
// €10.00 from Lines[1], minus €0.55 from Allowances[0], plus €0.01 from Charges[0].
bool receivedCent = group.Inputs[2].Share!.ReceivedResidualCent; // true
```

Indexes are zero-based, in model order, and paths use invariant formatting. A calculated
operand references a preceding step. Supplied inputs retain their sign. In a sum,
`Subtract` marks an allowance or prepayment. A percentage uses the base and rate divided
by 100. The price product uses the price, quantity and basis in that order. The calculator
rounds to cents half away from zero. The exempt operation yields zero. Noncontributing
lines stay on the invoice and have no steps.

`trace.Supplied` preserves the input. `step.Stored` gives the corresponding supplied model
value, including a non-nullable property's default zero. A line net amount, allowance or charge that was never set has
none, and `Reconcile` returns `InsufficientEvidence` if that is the first difference. VAT groups are matched by grouping
key, so a reordered group can have a different stored path. An ambiguous match has no
stored operand. A fixed adjustment carries allocation evidence only when the caller
provides it. Pass the same lines and assigned adjustments that produced the split.

When a required input is unavailable, including for MINIMUM and BASIC WL, the trace lists
the missing fields and leaves `Calculated` null. Invalid calculator inputs such as a zero
price basis still throw. Validation and the ordinary `Calculate` API keep their own behavior.
Treat a trace as invoice data.

## Compare an invoice with checkout

Run the trace on the invoice **as stored**. Calling `Calculate` on a received invoice first
would replace the amounts you want to compare. For the notebook above, `calculated` is the
original invoice that the shop would send.

```csharp
var check = InvoiceCalculator.Trace(calculated).Reconcile(9.99m, priced);
// check.Outcome == ReconciliationOutcome.QuoteRounding
// check.Payable.ExpectedMinusStored == 0.01m

// Only if the sender has decided to apply a rounding amount, create a separate invoice.
var revised = InvoiceCalculator.Calculate(calculated with
{
    Totals = calculated.Totals with { RoundingAmount = 0.01m },
});
var paid = InvoiceCalculator.Trace(revised).Reconcile(9.99m, priced);
// paid.Outcome == ReconciliationOutcome.Match

var split = InvoiceCalculator.Trace(adjusted, [discount, shipping]).Reconcile(19.56m);
// split.Outcome == ReconciliationOutcome.Match
```

| Notebook | Original | Revised |
| --- | ---: | ---: |
| Quoted amount | €9.99 | €9.99 |
| Gross, stored and calculated (BT-112) | €9.98 | €9.98 |
| Supplied rounding amount (BT-114) | absent | +€0.01 |
| Payable, stored and calculated (BT-115) | €9.98 | €9.99 |
| Expected payment less stored payable | +€0.01 | €0.00 |

`Reconcile` never writes a correction. Pass the signed expected payment in the invoice
currency, or omit it to compare only the invoice with its calculation. `Gross` and
`Payable` expose the stored and calculated amounts. Only `Payable` has a checkout
expectation. The difference names specify the order of subtraction, including for credits.
A missing operand or an unrepresentable exact difference gives `null`.

Inspect `Differences` in trace order, even when the final payment matches. For example,
a €0.99 discount stated as 1% of €100 first differs at BT-92 by −€0.01. Later totals can
reflect the same discrepancy. A fixed €0.99 discount alone provides no evidence of an
intended €1 discount. Missing or ambiguous detail can give `InsufficientEvidence`.
Check `Trace.MissingInputs` and the supplied and calculated VAT groups. For instance,
a category O invoice can omit BT-110 while the calculated VAT total is zero. The payment
can still agree. The comparison for that absent total remains unavailable.

A one-cent gap alone gives `UnexplainedCheckoutDifference`. To establish `QuoteRounding`,
pass the original quote result for the exact single line. Its quoted amount must match the
expected payment and its rounding difference must account for the entire gap. Document
adjustments, other payments and nonzero BT-114 prevent that inference. XML validation is
independent. The original notebook can pass with a checkout difference. The revised invoice
still matches checkout if a seller VAT identifier fails BR-CO-09.

Run `just qualify-documents` from the repository root on macOS or Linux with Docker.
The preparation step fetches pinned inputs and packs the local libraries. The
[checkout example](../eng/document-consumer/CheckoutCases.cs) runs against those packages
under JIT and again under Native AOT with networking and file writes disabled for the native run.
It checks both XML syntaxes and the mixed basket.
