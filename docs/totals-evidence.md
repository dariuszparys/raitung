# What is proved, tested and assumed about the invoice totals

Read this page to see how far you can rely on the totals from `InvoiceCalculator` and on the checks in
`TotalsVerifier`. It separates four kinds of evidence:

| Word used here | What it means |
| --- | --- |
| **Proved** | A computer-checked proof about the [Dafny model](../tests/reference/InvoiceTotals.dfy) of the rules. It holds for every invoice of the model. It says nothing about the C# code. |
| **Compared** | The C# result equals the result of the model to the cent, for the invoices that ran. |
| **Tested** | A unit test or the published rules checked chosen examples. |
| **Assumed** | Taken as given. If it is wrong, the claims that depend on it don't apply. |

Nothing here proves the compiled code. [Why](decisions.md#checking-the-totals-against-a-model)

## The rules

The edition is EN 16931-1:2017+A1:2019 with corrigendum AC:2020. EN 16931-1:2026 isn't covered. Raitung takes the
wording and the conditions of the rules from the published Schematron files: CEN 1.3.16 for CII and UBL, and Factur-X
1.09.2 and 1.10. They don't name the corrigendum, and this page doesn't compare them with the text of the standard,
which can't be redistributed.

`InvoiceCalculator` performs one step for each rule. A [trace](checkout.md#trace-the-calculation-to-the-amount-due)
shows it under the path in the second column.

| Rule | Calculation and trace path | What `TotalsVerifier` accepts | Evidence |
| --- | --- | --- | --- |
| BR-CO-10 | BT-106 = sum of BT-131, `Totals.LineNetTotal` | The exact sum. Skipped for MINIMUM and BASIC WL. | Model proved, calculator compared |
| BR-CO-11 | BT-107 = sum of BT-92, `Totals.AllowanceTotal` | The exact sum. BT-107 can be absent only without an allowance. | Model proved, calculator compared |
| BR-CO-12 | BT-108 = sum of BT-99, `Totals.ChargeTotal` | The exact sum. BT-108 can be absent only without a charge. | Model proved, calculator compared |
| BR-CO-13 | BT-109 = BT-106 − BT-107 + BT-108, `Totals.TaxExclusiveTotal` | The exact result. An absent BT-107 or BT-108 counts as zero. Skipped for MINIMUM and if BT-106 is absent. | Model proved, calculator compared |
| BR-CO-14 | BT-110 = sum of BT-117, `Totals.VatTotal` | The exact sum. Skipped for MINIMUM and if BT-110 is absent. | Model proved, calculator compared |
| BR-CO-15 | BT-112 = BT-109 + BT-110, `Totals.TaxInclusiveTotal` | The exact sum, **or BT-112 = BT-109**. The CII rule has this alternative, the UBL rule doesn't. | Model proved, calculator compared |
| BR-CO-16 | BT-115 = BT-112 − BT-113 + BT-114, `Totals.AmountDue` | The exact result. An absent BT-113 or BT-114 counts as zero. | Model proved, calculator compared |
| BR-CO-17 | BT-117 = BT-116 × BT-119 ÷ 100, rounded to cents, `VatBreakdown[n].TaxAmount` | **Up to 1.00 more or less**, without regard to the sign. If the rate rounds to 0 %, the tax must round to 0. CII includes a deviation of exactly 1.00, UBL doesn't. | Model proved, calculator compared, both without the tolerance and the 0 % case |
| BR-S-08 and its counterparts for the other categories | BT-116 = lines − allowances + charges with the same category and rate, `VatBreakdown[n].TaxableAmount` | Not checked | Model proved, calculator compared |

The verifier mirrors the published conditions, so an empty result doesn't show that every amount is right to the cent.
Compare the invoice with a fresh calculation for that.

**Other rules.** EN 16931 has many more rules, for example for mandatory fields, code lists, and the tax amount and
exemption reason of each VAT category (BR-S-09, BR-E-10 and so on). `InvoiceValidator` runs the published files, and
[the reference validators' verdicts](standards-compatibility.md) on the test corpora are the evidence for that. None of these rules is proved.
Neither are the EXTENDED rules (`BR-FXEXT-*`), the XRechnung rules (`BR-DE-*`, `BR-DEX-*`) or the Peppol rules.

## The claims

| Claim | Evidence | Covers | Doesn't cover |
| --- | --- | --- | --- |
| The rules in the table allow exactly one result, and the model computes it | Proved: `CalculateFollowsRules`, `RulesLeaveNoChoice` | Any number of lines, allowances, charges and groups. Amounts of any size and sign in whole cents. Rates in steps of 0.0001 %. | The tolerance and the alternatives of the published rules |
| Every amount counts in exactly one VAT group, and the groups add up to BT-109 | Proved: `GroupsAreDistinct`, `GroupsAddUp` | The same | The order of the groups, which no rule prescribes |
| The order of lines, allowances and charges doesn't change a taxable amount | Proved: `OrderDoesNotMatter` | The same | |
| `InvoiceCalculator` gives the result of the model | Compared: [`TotalsReferenceTests`](../tests/Raitung.Tests/TotalsReferenceTests.cs) | 504 stored invoices with up to 12 amounts each, as written, reversed and as EXTENDED invoices | Every invoice that didn't run. `just totals-reference` compares 20,000 new ones. |
| A trace explains the result: each step names the amounts that belong to it, their signs and whether it was rounded | Compared for the results, tested for the amounts behind them: `The_trace_derives_every_reference_amount_from_the_right_operands` in the same class | The stored invoices with at least one line, in the same three forms | Allocated discounts, percentages and third-party payments, which [`CalculationTraceTests`](../tests/Raitung.Tests/CalculationTraceTests.cs) tests on examples |
| `Reconcile` reports a wrong stored cent, even if the amount due is right | Tested: [`InvoiceReconciliationTests`](../tests/Raitung.Tests/InvoiceReconciliationTests.cs) | Each total, one VAT group and one line of an invoice and its credit note | Amounts that the calculator takes from the invoice, such as a price. It can't know the intended one. |
| An amount that a `decimal` can't hold to the cent raises `OverflowException` | Compared | The stored invoices with such amounts | |
| BT-131 = quantity × price ÷ price base + charges − allowances, rounded to cents before and after the adjustments | Tested: [`CalculationTests`](../tests/Raitung.Tests/CalculationTests.cs), [`ExactSumTests`](../tests/Raitung.Tests/ExactSumTests.cs) | Chosen examples | The model starts from the rounded BT-131 |
| `TotalsVerifier` agrees with the published rules | Tested: [`TotalsVerifierTests`](../tests/Raitung.Tests/TotalsVerifierTests.cs) | Chosen examples per rule | Sub-cent and very large amounts, which some published rules add in floating point |

The comparison passes for the published packages 1.8.0
([7ee55b9](https://github.com/dariuszparys/raitung/tree/v1.8.0)) and 1.9.0
([bfadbd7](https://github.com/dariuszparys/raitung/tree/v1.9.0)), and `just test` repeats it for the current source.

## The assumptions

| Topic | Assumption |
| --- | --- |
| Currency | All amounts are in the invoice currency (BT-5) and have two decimal places, also for currencies without cents. The VAT total in the accounting currency (BT-111) is copied and never calculated. |
| Precision | Supplied amounts such as BT-92 and BT-113 are whole cents. The calculator adds finer amounts exactly and rounds the total, which the model doesn't cover. `AmountPrecision` [finds them](invoice-fidelity.md#check-decimal-places-before-sending). |
| Rounding | BT-116 is a sum of rounded amounts. The tax is rounded once per group, and BT-110 adds the rounded amounts. Halves are rounded away from zero, so a credit note mirrors its invoice. XPath, and with it `TotalsVerifier`, rounds halves up. |
| Missing values | An absent BT-113 or BT-114 has the same effect as zero on BT-115. BT-107 and BT-108 are absent if there is no allowance or charge, and zero if they add up to zero. A category without tax needs no rate. A taxed category without a rate gets zero tax, and a trace reports the missing rate. |
| Lines that count | Every line counts. In EXTENDED, only lines with the status `DETAIL` or without one do. XRechnung sub-lines don't count. |
| VAT groups | There is one group per category, and per rate for the taxed categories S, L and M. The category and rate on each amount are right. No calculation can find a line with the wrong rate. |
| Size | The model has no limit. In C#, each calculated amount must fit in a `decimal`. |

Profiles and extensions change some of this:

- **MINIMUM and BASIC WL** have no lines. `InvoiceCalculator` returns such an invoice unchanged, so no claim about it applies.
- **EXTENDED** adds logistics fees to BT-108, splits groups by exemption reason too, and replaces most of the rules above with
  `BR-FXEXT-*` rules and other tolerances. The comparison covers logistics fees and lines that don't count, not
  the split by exemption reason. `TotalsVerifier` still applies the EN 16931 rules.
- **The XRechnung extension** adds third-party payments (BT-DEX-002) to BT-115 and replaces BR-CO-16 with BR-DEX-09. The model has no
  third-party payments. [`CalculationTraceTests`](../tests/Raitung.Tests/CalculationTraceTests.cs) tests examples.

## What happens if an assumption changes

Each row is one change to the model. Dafny then no longer accepts the named proof, so the claim depends on that
assumption.

| Change to the model | Proof that fails | Meaning |
| --- | --- | --- |
| Accept a tax amount that is up to 1.00 off, like BR-CO-17 | `RulesLeaveNoChoice` | An invoice that passes the published rule can have a wrong tax amount. |
| Accept BT-112 = BT-109, like BR-CO-15 in CII | `RulesLeaveNoChoice` | An invoice that passes can leave the VAT out of the total. |
| Demand zero tax for a rate below 0.5 %, like BR-CO-17 | `CalculateFollowsRules`, `RulesLeaveNoChoice` | The calculator doesn't follow the published rule for such a rate. |
| Round halves up instead of away from zero | `RoundIsRounded` | The calculated tax of a credit note differs by a cent if it lies on a half. |
| Leave open how halves are rounded | `RoundedIsUnique` | Two results are possible. |
| Take the taxable amounts as given | `RulesLeaveNoChoice` | Correct totals don't show that each line is in the right group. |
| Group by category only | `CountedOnce`, which `GroupsAddUp` needs | A line counts in two groups. |
| Treat an absent prepayment as something other than zero | `CalculateFollowsRules` | BT-115 depends on how a missing value is read. |

To repeat one, edit a copy of `InvoiceTotals.dfy` and run `dafny verify` on it. `just totals-reference` downloads
Dafny 4.11.0 into `.tools/dafny-4.11.0`.

## Where the checks disagree

A balanced invoice can hold a wrong VAT amount, and a correct one can fail a published rule. [This table](../tests/reference/vat-check-outcomes.md)
shows what the exact equation, `InvoiceCalculator`, `TotalsVerifier`, `VatConsistency` and the published CEN, XRechnung and
Factur-X rules say about 14 small invoices.

None of its rows shows a defect in Raitung:

- **Alternative in a published rule:** BR-CO-15 for CII accepts a total equal to the net amount. UBL and EXTENDED don't.
- **No sign check in the published rules:** at 19 %, BR-CO-17 and BR-S-09 compare amounts without their signs, so −19.00
  passes for a tax of 19.00. EXTENDED compares them with their signs. `VatConsistency` finds the reversed sign in every profile.
- **Tolerance:** the rules accept 19.99 for a tax of 19.00. For 20.00, `TotalsVerifier` follows BR-CO-17 for CII and
  accepts it. BR-S-09, which the verifier doesn't check, still rejects the invoice. EXTENDED has a tolerance in cents.
- **Published rules that contradict each other:** a rate below 0.5 % rounds to 0 %, so BR-CO-17 demands a tax
  that rounds to 0. BR-S-09 demands the tax at the real rate. For 1,000.00 at 0.4 %, neither
  4.00 nor 0.00 passes, and if the exact tax is 1.50 or more, no amount does.
- **Rounding of halves:** for such a rate BR-CO-17 rounds the tax with its sign. XPath rounds 0.50 to 1 and −0.50 to 0,
  so an invoice over 125.00 at 0.4 % fails where its credit passes.

The outcomes come from Raitung's rule engine. In December 2026, Mustang-CLI 2.27.0 gave the same verdicts and rules for both
Factur-X columns with release 1.10. The KoSIT validator didn't check these invoices, but the engine
[matches its verdicts](validation.md#schematron-engine) on the test corpora.

"Nothing" from `VatConsistency` isn't a confirmation. It looks for two contradictions only.

[`ArithmeticCounterexampleTests`](../tests/Raitung.Ubl.Tests/ArithmeticCounterexampleTests.cs) builds every invoice and compares the outcomes
with the table. Run it after `just fetch-test-inputs`:

```sh
dotnet run --project tests/Raitung.Ubl.Tests -- -class Raitung.Ubl.Tests.ArithmeticCounterexampleTests
```
