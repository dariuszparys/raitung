# Write and check Factur-X 1.10 EXTENDED prices

Install `Raitung` 1.9.0 for these CII examples. Add `Raitung.Validation` for the published rules.
The reader keeps supplied values. Writing never calls the calculator, replaces a price, or chooses a release
from the specification identifier (BT-24). Keep the original XML if you need all of a sender's data.
The model covers [a subset of EXTENDED](standards-compatibility.md#limits-when-you-read-the-model).

## Send a price decrease

Start with the invoice in [Calculate totals and write CII](writing-invoices.md#calculate-totals-and-write-cii).
For 12 hours originally priced at €95 and repriced at €90, bill the difference of −€5 per hour.
The old and new prices describe the change. Only the applied price contributes to the −€60 line net amount.

```csharp
var change = invoice with
{
    Number = "CHANGE-1",
    SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
    Lines =
    [
        invoice.Lines[0] with
        {
            Price = new PriceDetails
            {
                NetPrice = -5m,
                NetPriceVariations =
                [
                    new NetPriceVariation { TypeCode = PriceTypeCodes.OldPrice, Amount = 95m },
                    new NetPriceVariation { TypeCode = PriceTypeCodes.NewPrice, Amount = 90m },
                ],
            },
        },
    ],
};

var calculated = InvoiceCalculator.Calculate(change);
var issues = FacturXPricing.VerifyPrices(calculated.Lines[0]);
byte[] bytes = CiiWriter.ToBytes(calculated, FacturXRelease.V110);
var schema = CiiSchemaValidator.Validate(bytes, FacturXRelease.V110);
Invoice received = CiiReader.Read(bytes);
```

For a stream use `CiiWriter.Write(calculated, output, FacturXRelease.V110)`. Select the same
[validation release](validation.md#select-the-factur-x-release). The two original writer overloads and
the default validator still use 1.09.2. The 1.10 writer omits an empty header delivery group for the
five Factur-X profiles. XRechnung keeps its D16B binding. When storing a writer method in a delegate,
specify its type, for example `Func<Invoice, byte[]> write = CiiWriter.ToBytes;`. With more than one
overload, C# can no longer infer a delegate from the method name alone.

## Choose a price group

The following cardinalities refer to one line in the D25A-1 EXTENDED binding. Each supplied price group
has one amount. Prices and their adjustments retain the sign and precision of a .NET `decimal`. An
unrepresentable input raises `InvoiceReadException`, including a fraction that would silently round to zero.

| Terms | Model | Cardinality and meaning |
| --- | --- | --- |
| BT-148, BT-X-617 | `Price.GrossPrice` and `GrossPriceVariations` | 0–3 gross groups in total, before item adjustments and VAT. At most one applied. |
| BT-146, BT-X-618 | `Price.NetPrice` and `NetPriceVariations` | 0–3 net groups in the schema. Each modeled line requires one applied net price after item adjustments, before VAT. |
| BT-149, BT-150 and gross equivalents | `BaseQuantity` and `BaseQuantityUnitCode` | 0–1 basis per price. Applied gross and net share the basis. Variations keep their own. An omitted basis means one in calculations. |
| BT-147, BT-X-302 | `PriceDiscount` or `Adjustments` | 0–n adjustments per gross price. Set `IsCharge` to add a charge or non-VAT tax. Otherwise the amount is a discount. |
| BT-X-623, BT-X-624, BT-X-624-1 | `Price.EffectiveNetPrice` | 0–1 informational net price after line adjustments, with its own optional basis and unit. |
| BT-X-8, BT-X-304 | `SubtypeCode` and `ParentLineId` | Each optional. Only `DETAIL` lines and lines without a subtype contribute directly to totals. |

An applied group has no `TypeCode`. The 5387 subset allows `AAK` (new) and `AAL` (old).
The reader finds the applied price in any position. The writer emits all gross groups, then all net groups,
then the effective price. Within each set it places the applied price first and preserves variation order.
A lone variation or two occurrences of the same type do not imply a price difference. A typed gross group
can occur without an applied gross price. A typed net group never supplies the applied net price in EXTENDED.
D16B permits a type on its single price and retains the original EN 16931 interpretation.

Use `PriceDiscount` for a single plain applied discount. The reader maps one discount with no extra fields
back to that property. For a percentage, base amount, reason, amount including VAT, multiple adjustments
or any charge, use `Adjustments` and leave `PriceDiscount` empty. Each occurrence stores its supplied amount,
even when it also carries a percentage and base. `NonVatTaxCode` on a charge writes a 5153 reason code
(BT-X-616 at price level, BT-193 on a line, BT-177 at document level). Use `ReasonCode` for an ordinary reason.

### Amounts including VAT

Every amount below is optional, at most once on its owner. A missing amount and a supplied zero are distinct.

| Term | Owner and member |
| --- | --- |
| BT-X-619 | Applied `NetPriceVat.PriceIncludingVat` or a net variation's `Vat.PriceIncludingVat`. BG-X-4 also holds the VAT amount alone (BT-X-37), category, exemption and rate. |
| BT-X-620, BT-X-622 | `PriceAdjustment.AmountIncludingVat` on a discount or charge |
| BT-X-621 | `Price.GrossPriceIncludingVat` or a gross variation's `PriceIncludingVat` |
| BT-X-625, BT-X-626 | `LineAllowanceCharge.AmountIncludingVat` |
| BT-X-330 | `InvoiceLine.AmountIncludingVat` in the line monetary summation |
| BT-X-627, BT-X-628 | `DocumentAllowanceCharge.AmountIncludingVat` |
| BT-X-629 | `VatBreakdown.TaxableAmountIncludingVat` on each BG-23 entry. BT-112 is the total of the whole invoice. |
| BT-X-630 | `LogisticsChargeVat.AmountIncludingVat` on a logistics service charge (BG-X-42). There can be several charges, each with one or more tax entries. |

### Which targets can carry these terms?

Use 1.10 EXTENDED for variations, effective prices and BT-X-619 through BT-X-630. The 1.09.2 EXTENDED
binding already carries negative prices, gross adjustments, line total BT-X-330, logistics service charges
and BG-X-4 with VAT amount, category and rate. [An example works with both releases](../tests/oracle/corpora/cii-facturx-1.10-pricing/price-both-releases.xml).
The new EXTENDED fields cannot be converted to UBL, XRechnung or a narrower Factur-X profile by switching
the identifier. An incompatible target raises `InvalidOperationException` without writing to the destination.
Check code lists and rules with the selected validator, including the restrictions on negative prices in
BASIC and EN 16931. A successful write alone gives no conformance verdict.

## Calculate or verify

- `InvoiceCalculator.Calculate` uses the applied net price, rounds the quantity times that price divided
  by its positive basis to cents, then applies line allowances and charges. Item adjustments already form
  part of the net price. The calculator includes logistics charges once in BT-108 and the VAT breakdown.
  It keeps supplied inclusive amounts on matching groups. Rebuilding the breakdown under a narrower
  profile with BT-X-629 still present raises `ArgumentException`.
- `FacturXPricing.CalculateEffectiveNetPrice(line)` computes the stored line net amount times the basis
  divided by the invoiced quantity, retaining decimal precision. The basis is BT-X-624 if supplied,
  otherwise BT-149 or one. A zero quantity has no unique result.
- `FacturXPricing.VerifyPrices(line)` checks the basis and unit against BT-130, new minus old when an
  unambiguous pair is present, applied gross less discounts plus charges, and any supplied effective
  price against the stored BT-131. It checks corresponding prices excluding VAT at their supplied
  precision, at least two decimals. When all item amounts have inclusive counterparts, it checks
  their sum before conversion to avoid accumulating conversion differences. Historical gross amounts
  use the VAT rate of an unambiguous matching net variation when available. Check the returned findings
  even if XML validation succeeds.
- `FacturXPricing.CalculateLineAmountIncludingVat(line)` uses BT-X-619 times quantity divided by
  the basis, less line allowances and plus line charges including VAT. It rounds **once at the end**,
  half away from zero. It needs all the applicable line adjustment amounts.
- `FacturXPricing.VerifyLineAndChargeTotals(invoice)` checks the stored line total (BT-106) and
  charge total (BT-108) under BR-FXEXT-CO-10 and BR-FXEXT-CO-12 in both releases. It needs no
  VAT-inclusive prices. A €1,405 group subtotal above €1,405 of detail still contributes only
  €1,405. All lines count towards the one-cent-per-line tolerance, including GROUP and INFORMATION.
  Add the separately rounded sums of ordinary charges and logistics fees. Each charge or fee adds
  one cent to the tolerance. The model check also flags a missing BT-108 when only fees are present,
  even where the XML rule's absence test permits it.
- `FacturXPricing.VerifyVatInclusive(invoice)` checks a complete VAT-inclusive calculation.
  Choose it explicitly when the issuer used that method. An isolated BT-X-330 or BT-X-619 is insufficient.
  The verifier checks contributing lines, document adjustments and fees at their respective rates,
  groups the amounts by VAT category and rate, and uses exemption text and code to resolve a split.
  It checks the VAT breakdown and invoice totals with the EXTENDED tolerances. It never rewrites an amount.

For example, load [the adjustments sample](../tests/oracle/corpora/cii-facturx-1.10-pricing/price-adjustments.xml)
and use the following checks.

```csharp
using Raitung.Calculation;
using Raitung.Cii;

var supplied = CiiReader.Read(File.ReadAllBytes("price-adjustments.xml"));
var line = supplied.Lines[0];
decimal effective = FacturXPricing.CalculateEffectiveNetPrice(line); // 98.40 per two hours
decimal includingVat = FacturXPricing.CalculateLineAmountIncludingVat(line); // 585.48
var findings = FacturXPricing.VerifyVatInclusive(supplied); // empty
```

At 19%, [€9.99 including VAT](../tests/oracle/corpora/cii-facturx-1.10-pricing/price-rounding.xml) gives
€8.39 net. VAT as the difference is €1.60. VAT calculated on the rounded net is €1.59.
Section 7.6.3.3 describes four splits. The verifier recognizes either residual, VAT on the rounded net,
and separately rounded net and VAT. It checks the actual pair instead of accepting any one-cent discrepancy.
A jurisdiction may allow fewer methods. [FeRD's release announcement](https://www.ferd-net.de/aktuelles-veranstaltungen/aktuelles/news/zugferd-26-neues-release-bringt-die-e-rechnung-weiter-voran)
describes the limitation for Germany.

## Boundaries and references

- A detail line needs a quantity, one applied net price, one line net amount and one VAT assignment.
  GROUP and INFORMATION lines can [leave them out](invoice-fidelity.md#keep-group-lines-that-leave-out-values). Multiple line VAT assignments and unequal applied
  gross and net bases cannot be represented. Keep `InvoiceDocument.Xml` for such inputs.
- Calculation requires a positive price basis, one VAT assignment per logistics fee and an unambiguous
  breakdown. The inclusive verifier reports missing or ambiguous inputs. The ordinary calculator rejects
  ambiguous assignments. Neither operation constructs a retail invoice from a VAT-inclusive price alone.
- The checks leave BT-X-37 and the supplied line adjustment amounts excluding VAT as entered. Section
  7.6.3.2 defines price pairs and the line totals. It gives no separate rounding rule for BT-X-37 or
  conversion formula for each individual line adjustment. Amounts and calculation results must fit
  in `decimal`. Percentage-based adjustments follow the ordinary calculator when you explicitly call it.
- `TotalsVerifier` implements ordinary EN 16931 checks. It counts every top-level line and omits logistics fees.
  For EXTENDED use `FacturXPricing.VerifyLineAndChargeTotals` for BT-106 and BT-108 alongside
  the selected XML validator. The FeRD XML rules do not test all relationships in BR-FXEXT-15 to
  BR-FXEXT-26. Neither a valid XML report nor empty calculation findings establish national tax compliance.
- See the [official English package](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-english),
  main specification sections 7.1.7–8, 7.6.1 and 7.6.3, the EXTENDED technical appendix and the 5387
  code list. The [six generated invoices](../tests/oracle/corpora/cii-facturx-1.10-pricing) have
  [recorded Saxon and Mustang results](../tests/oracle/expected/cii-facturx-1.10-pricing.tsv).
