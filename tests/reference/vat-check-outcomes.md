# What each check says about the same VAT amounts

Test data for [`ArithmeticCounterexampleTests`](../Raitung.Ubl.Tests/ArithmeticCounterexampleTests.cs), which builds every invoice and
compares each cell. [What the differences mean](../../docs/totals-evidence.md#where-the-checks-disagree)

Each invoice has one line in category S.

- **Exact tax** is BT-116 × BT-119 ÷ 100, rounded to cents. `InvoiceCalculator` gives the same amount.
- **CEN** is release 1.3.16 for the EN 16931 identifier. XRechnung 3.0.2 gives the same findings in both syntaxes.
- **Factur-X** is CII with release 1.09.2, in the profiles EN 16931 and EXTENDED. Release 1.10 gives the same findings.
- Every published finding in the table has the severity error and makes the invoice invalid.

| Invoice | Net and rate | Stored tax | Stored total with VAT | Exact tax | `TotalsVerifier` | `VatConsistency` | CEN CII | CEN UBL | Factur-X EN 16931 | Factur-X EXTENDED |
| --- | --- | ---: | ---: | ---: | --- | --- | --- | --- | --- | --- |
| Correct invoice | 100.00 at 19 % | 19.00 | 119.00 | 19.00 | nothing | nothing | valid | valid | valid | valid |
| Correct credit | -100.00 at 19 % | -19.00 | -119.00 | -19.00 | nothing | nothing | valid | valid | valid | valid |
| Total without the VAT | 100.00 at 19 % | 19.00 | 100.00 | 19.00 | nothing | `VatOmittedFromGross` | valid | `BR-CO-15` | valid | `BR-FXEXT-CO-15` |
| Reversed tax sign | 100.00 at 19 % | -19.00 | 81.00 | 19.00 | nothing | `OppositeTaxSign` | valid | valid | valid | `BR-FXEXT-S-09b` |
| Reversed tax sign on a credit | -100.00 at 19 % | 19.00 | -81.00 | -19.00 | nothing | `OppositeTaxSign` | valid | valid | valid | `BR-FXEXT-S-09b` |
| Tax 0.99 too high | 100.00 at 19 % | 19.99 | 119.99 | 19.00 | nothing | nothing | valid | valid | valid | `BR-FXEXT-S-09b` |
| Tax 1.00 too high | 100.00 at 19 % | 20.00 | 120.00 | 19.00 | nothing | nothing | `BR-S-09` | `BR-CO-17`, `BR-S-09` | `BR-S-09` | `BR-FXEXT-S-09b` |
| Tax 1.01 too high | 100.00 at 19 % | 20.01 | 120.01 | 19.00 | `BR-CO-17` | nothing | `BR-CO-17`, `BR-S-09` | `BR-CO-17`, `BR-S-09` | `BR-CO-17`, `BR-S-09` | `BR-FXEXT-S-09b` |
| Correct tax at 0.5 % | 1000.00 at 0.5 % | 5.00 | 1005.00 | 5.00 | nothing | nothing | valid | valid | valid | valid |
| Correct tax at 0.4 % | 1000.00 at 0.4 % | 4.00 | 1004.00 | 4.00 | `BR-CO-17` | nothing | `BR-CO-17` | `BR-CO-17` | `BR-CO-17` | valid |
| No tax at 0.4 % | 1000.00 at 0.4 % | 0.00 | 1000.00 | 4.00 | nothing | nothing | `BR-S-09` | `BR-S-09` | `BR-S-09` | `BR-FXEXT-S-09b` |
| Correct tax of 0.49 at 0.4 % | 122.50 at 0.4 % | 0.49 | 122.99 | 0.49 | nothing | nothing | valid | valid | valid | valid |
| Correct tax of 0.50 at 0.4 % | 125.00 at 0.4 % | 0.50 | 125.50 | 0.50 | `BR-CO-17` | nothing | `BR-CO-17` | `BR-CO-17` | `BR-CO-17` | valid |
| Correct credit of 0.50 at 0.4 % | -125.00 at 0.4 % | -0.50 | -125.50 | -0.50 | nothing | nothing | valid | valid | valid | valid |
