# Schematron feasibility spike (M0): results

As of 3 December 2026. Throwaway code under `spike/schematron/`; none of it is meant to be carried over.

## Recommendation

**Our own engine is viable, with one restriction that needed a decision (taken on 2026-12-03: reproduce Saxon).** A hand-written
XPath 2.0 evaluator in .NET 10 without third-party packages runs the complete rule files of CEN (CII), FeRD
(profile EN16931) and XRechnung (CII) and returns the same hits as the oracles for 231 invoices:
same rule ID, same severity, same location, in all 1386 comparisons without a deviation.

The restriction: this only holds because in one place the spike reproduces Saxon instead of following the
specification. When it computes strictly by the specification, 10 of 150 random invoices deviate, namely in the
totals rule BR-CO-14 and the tax rule BR-Z-09. With that, the first abort criterion has been met. I did not stop at that point,
but measured the cause at the oracle and rebuilt it behind a switch. That goes one step beyond "do not
build further"; without that step I could only have reported a deviation, not its cause.

On the two abort criteria:

| Criterion | Finding |
|---|---|
| Totals and rounding rules deviate despite correct type conversion | **Met once, cause found, decided on 2026-12-03: reproduce Saxon.** Saxon does not compare an untyped value with a number per IEEE: there `-0.00` is not equal to `0`. Computed strictly by the specification, 10 of 150 random invoices therefore deviate (BR-Z-09, BR-CO-14). With a reproduced Saxon ordering (about 40 lines, can be switched off) the deviation is zero. See [Negative zero](#negative-zero). |
| Rules need XSLT beyond `xsl:function` | **Not met.** Everything stays within `xsl:function`. But the plan's assumption is too small: XRechnung brings 14 functions, not 2, plus `include` and global variables. See [XSLT parts](#xslt-parts-of-the-xrechnung-rules). |

Four conditions without which I would not give the recommendation:

1. **Our own decimal type instead of `System.Decimal`.** `System.Decimal` carries 28 digits, Saxon computes without a limit.
   In the spike this changed no result, but it rounded 348 times. See [`System.Decimal`](#systemdecimal-is-not-enough).
2. **The oracle comparison stays as a permanent test.** Two of the findings (precision of decimal division, negative zero)
   are in no specification and were only found by measuring at the oracle, the negative zero even only
   through random invoices.
3. **A third outcome besides "passed" and "violated".** Runtime errors in a rule do occur for
   schema-valid invoices. See [Runtime errors](#runtime-errors-are-an-outcome-of-their-own).
4. **A decision whether the engine reproduces Saxon or follows the specification** (negative zero). The one
   gives the same verdict as the KoSIT validator, the other is "correct". Decided on 2026-12-03: reproduce Saxon.

## What was built

4745 lines of C#, of which 3322 for XPath and 873 for Schematron; the rest is comparison and command line.
No NuGet packages, no `System.Xml.XPath`.

- **XPath 2.0:** lexer, recursive descent parser with its own syntax tree, evaluator over `XDocument`.
  Types `xs:untypedAtomic`, `xs:string`, `xs:boolean`, `xs:integer` (arbitrarily large), `xs:decimal`
  (on `System.Decimal`), `xs:double`, `xs:date`, nodes and sequences. Conversion and promotion per the
  specification: untyped becomes `xs:double` in arithmetic, in `sum()` and in the general comparison against
  numbers; value comparisons, `cast as`, `castable as`, `for`, `some`/`every`, `if`, range expressions,
  `union`/`intersect`/`except`, ten axes, 42 functions including `matches`, `replace`, `tokenize`
  and `document()`, plus seven constructors such as `xs:decimal(…)`.
- **Regex:** translation of the XPath syntax into .NET expressions. See [Regex translation](#regex-translation).
- **Schematron:** `ns`, `let` (global and per rule), `pattern`, `rule`, `assert`, `report`, `phase`,
  `include`; "first matching rule per pattern and node"; the rule context as a pattern, not as a path.
- **`xsl:function`:** `xsl:param`, `xsl:variable`, `xsl:sequence`, `xsl:choose`, recursion,
  conversion of the arguments and of the result per the *function conversion rules*.
- **Gaps are reported loudly:** every expression is compiled at load time. What is not supported
  is reported with file, line, character position and expression; the affected check appears in the result
  as "not supported", never as passed. Runtime errors appear as a hit of their own with the error code.

Loaded without a single gap:

| Rule file | Patterns | Rules | Checks | `let` | Functions |
|---|---|---|---|---|---|
| CEN EN 16931 CII 1.3.16 (preprocessed) | 3 | 113 | 806 | 0 | 0 |
| FeRD/Factur-X 1.09.2, profile EN16931 (from Mustang 2.26.0) | 66 | 373 | 627 | 59 | 0 |
| FeRD/Factur-X 1.09.2, profile EXTENDED | 82 | 982 | 1464 | 210 | 0 |
| XRechnung CII 2.6.0 with `common.sch` | 7 | 43 | 74 | 37 | 14 |

The FeRD profiles MINIMUM, BASIC WL and BASIC also load completely. Executed and compared were
CEN CII, FeRD EN16931 and XRechnung CII.

## The oracles

| Label | What runs |
|---|---|
| CEN, SVRL | Saxon-HE 12.8 (from the KoSIT JAR) with the CEN XSL from the KoSIT bundle 2026-08-31. Gives `flag` and location. |
| CEN, KoSIT report | KoSIT validator 1.6.3 with our own scenario: every CII file, schema D16B, CEN rules. |
| FeRD, SVRL | Saxon-HE 12.8 with the FeRD XSLT from the Mustang JAR. |
| FeRD, Mustang | Mustang-CLI 2.26.0, `--action validate`. Comparable only when Mustang recognises the profile EN16931. |
| XRechnung, SVRL | Saxon-HE 12.8 with the XRechnung XSL (CII) from the KoSIT bundle. |
| CEN + XRechnung, KoSIT official | KoSIT validator 1.6.3 with the official configuration. The validator picks the scenario itself; its recommendation (accept or reject) is compared as well. |

Per file the set of rule ID, severity and location is compared, not just the set of IDs.
Otherwise mistakes in "first matching rule" would only show in the count.

On top of that there is an oracle at expression level: a small XSLT 3.0 stylesheet evaluates every line of a text file
with `xsl:evaluate` in Saxon and writes type and value or the error code. The same file runs through the
spike, and the two outputs are compared with `diff`.

## Result at expression level

| Case file | Expressions | identical | deviating |
|---|---|---|---|
| `numerics/cases.txt`: arithmetic, `sum`, `round`, casts, comparisons, strings, regex, paths, division | 398 | 392 | 6, all caused by the 28 digits of `System.Decimal` |
| `numerics/negative-zero-cases.txt`: untyped against a number | 159 | 159 | 0 (strictly by the specification: 54) |
| `numerics/functions-cases.txt`: all 14 functions of XRechnung | 81 | 80 | 1, both report a static error, only the label differs |

The six deviations are values, not truth values, for example:
`xs:decimal(1.005e0)` gives `1.00499999999999989341858963598497211933135986328125` in Saxon and
`1.004999999999999893418589636` in the spike.

## Result at rule level

### The 14 test invoices

Cell: number of hits, spike/oracle. ✓ means: both sets are identical. In the last column
the recommendation of the validator counts as one more hit.

| File | CEN, SVRL | CEN, KoSIT report | FeRD, SVRL | FeRD, Mustang | XRechnung, SVRL | CEN + XRechnung, KoSIT official |
|---|---|---|---|---|---|---|
| 01-valid | ✓ 0/0 | ✓ 0/0 | ✓ 1/1 | ✓ 1/1 | ✓ 8/8 | ✓ 1/1 |
| 02-valid-allowance-charge | ✓ 0/0 | ✓ 0/0 | ✓ 1/1 | ✓ 1/1 | ✓ 8/8 | ✓ 1/1 |
| 03-valid-negative-amounts | ✓ 0/0 | ✓ 0/0 | ✓ 1/1 | ✓ 1/1 | ✓ 8/8 | ✓ 1/1 |
| 04-wrong-totals | ✓ 4/4 | ✓ 4/4 | ✓ 5/5 | ✓ 5/5 | ✓ 8/8 | ✓ 5/5 |
| 05-wrong-tax | ✓ 4/4 | ✓ 4/4 | ✓ 5/5 | ✓ 5/5 | ✓ 8/8 | ✓ 5/5 |
| 06-rounding-1005 | ✓ 2/2 | ✓ 2/2 | ✓ 3/3 | ✓ 3/3 | ✓ 8/8 | ✓ 3/3 |
| 07-rounding-1005-decimal | ✓ 2/2 | ✓ 2/2 | ✓ 3/3 | ✓ 3/3 | ✓ 8/8 | ✓ 3/3 |
| 08-rounding-0005 | ✓ 1/1 | ✓ 1/1 | ✓ 2/2 | ✓ 2/2 | ✓ 8/8 | ✓ 2/2 |
| 09-rounding-negative-half | ✓ 1/1 | ✓ 1/1 | ✓ 2/2 | ✓ 2/2 | ✓ 8/8 | ✓ 2/2 |
| 10-rounding-negative-half-commercial | ✓ 3/3 | ✓ 3/3 | ✓ 4/4 | ✓ 4/4 | ✓ 8/8 | ✓ 4/4 |
| 11-allowance-1005-double | ✓ 2/2 | ✓ 2/2 | ✓ 3/3 | ✓ 3/3 | ✓ 8/8 | ✓ 3/3 |
| 12-too-many-decimals | ✓ 6/6 | ✓ 6/6 | ✓ 7/7 | ✓ 7/7 | ✓ 8/8 | ✓ 7/7 |
| 13-code-lists | ✓ 3/3 | ✓ 3/3 | ✓ 4/4 | ✓ 4/4 | ✓ 9/9 | ✓ 4/4 |
| 14-duplicate-header-total | ✓ abort XPTY0004 | ✓ abort | ✓ abort XPTY0004 | not comparable (schema error) | ✓ 8/8 | ✓ abort |

The test invoices carry the identifier `urn:cen.eu:en16931:2017`. For that the official configuration picks the
scenario without XRechnung rules; the eight XRechnung hits per file (mandatory XRechnung information that is missing)
come from the direct run with Saxon.

### Selected CEN rules

Cell: severity when spike and oracle (CEN, SVRL) agree. "–" means: fired on neither side.
In file 14 both abort.

| Rule | What it checks | 01 | 02 | 03 | 04 | 05 | 06 | 07 | 08 | 09 | 10 | 11 | 12 | 13 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BR-CO-10 | Sum of the lines | – | – | – | fatal | – | – | fatal | – | – | fatal | – | – | – |
| BR-CO-11 | Sum of the allowances, purely binary | – | – | – | – | – | – | – | – | – | – | – | – | – |
| BR-CO-13 | Tax basis | – | – | – | fatal | – | – | – | – | – | – | – | – | – |
| BR-CO-14 | Tax total | – | – | – | – | fatal | – | – | – | – | – | – | – | – |
| BR-CO-15 | Grand total, `every … satisfies` | – | – | – | fatal | – | – | – | – | – | – | – | – | – |
| BR-CO-16 | Amount due | – | – | – | fatal | – | – | – | – | – | – | – | – | – |
| BR-CO-17 | Tax per rate, tolerance | – | – | – | – | fatal | – | – | – | – | – | – | – | – |
| BR-DEC-12 | Decimal places of the line total | – | – | – | – | – | – | – | – | – | – | – | fatal | – |
| BR-DEC-19 | Decimal places of the tax basis | – | – | – | – | – | – | – | – | – | – | – | fatal | – |
| BR-DEC-23 | Decimal places of the line net amount | – | – | – | – | – | fatal | fatal | fatal | fatal | fatal | – | fatal | – |
| BR-S-08 | Basis per tax rate, `every`, `xs:decimal` | – | – | – | – | fatal | fatal | – | – | – | fatal | fatal | – | – |
| BR-S-09 | Tax amount per rate | – | – | – | – | fatal | – | – | – | – | – | – | – | – |
| BR-CL-01 | Document type from the code list | – | – | – | – | – | – | – | – | – | – | – | – | fatal |
| BR-CL-14 | Country from the code list | – | – | – | – | – | – | – | – | – | – | – | – | fatal |
| BR-CL-23 | Unit of measure from the code list | – | – | – | – | – | – | – | – | – | – | – | – | fatal |

BR-CO-11 never fires in the 14 files, and 38 times in the random invoices, every time on both sides.

### Selected FeRD rules

Oracle: FeRD, SVRL. All but four of the FeRD rules carry no severity; "✗" means: fired on both sides.

| Rule | What it checks | 01 | 02 | 03 | 04 | 05 | 06 | 07 | 08 | 09 | 10 | 11 | 12 | 13 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| FX-SCH-A-000555 | `let` + `document()`: document type | – | – | – | – | – | – | – | – | – | – | – | – | ✗ |
| FX-SCH-A-000580 | `let` + `document()`: country | – | – | – | – | – | – | – | – | – | – | – | – | ✗ |
| FX-SCH-A-000613 | `let` + `document()`: unit of measure | – | – | – | – | – | – | – | – | – | – | – | – | ✗ |
| PEPPOL-EN16931-R008 | empty element | warning | warning | warning | warning | warning | warning | warning | warning | warning | warning | warning | warning | warning |
| BR-CO-10 | Sum of the lines | – | – | – | ✗ | – | – | ✗ | – | – | ✗ | – | – | – |
| BR-CO-13 | Tax basis | – | – | – | ✗ | – | – | – | – | – | – | – | – | – |
| BR-CO-15 | Grand total | – | – | – | ✗ | – | – | – | – | – | – | – | – | – |
| BR-CO-17 | Tax per rate | – | – | – | – | ✗ | – | – | – | – | – | – | – | – |
| BR-S-08 | Basis per tax rate | – | – | – | – | ✗ | ✗ | – | – | – | ✗ | ✗ | – | – |
| BR-DEC-23 | Decimal places of the line net amount | – | – | – | – | – | ✗ | ✗ | ✗ | ✗ | ✗ | – | ✗ | – |

### Rules with `xsl:function` (mutants)

Eleven deliberately changed versions of one instance of the XRechnung test suite (`testdata/mutants.py`), so that the
rules with a function call not only pass but also fire. Oracle: XRechnung, SVRL.

| Rule | Function | m0 unchanged | m1 IBAN check digit | m2 IBAN with spaces | m3 IBAN lowercase | m4 allowance ≠ basis × % | m5 within tolerance | m6 just outside | m7 net price wrong | m8 line net wrong | m9 within tolerance | m10 price allowance missing |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| PEPPOL-EN16931-R040 | `u:slack` | – | – | – | – | fatal | – | fatal | – | – | – | – |
| PEPPOL-EN16931-R120 | `u:slack` | – | – | – | – | warning | – | – | warning | warning | – | – |
| PEPPOL-EN16931-R046 | `u:decimalOrZero` | – | – | – | – | – | – | – | fatal | – | – | fatal |
| BR-DE-19 | `xr:checkIBAN` | – | warning | – | warning | – | – | – | – | – | – | – |

BR-DE-20 (`xr:checkIBAN` for direct debit) fired in none of the 231 files, on neither side. No CII rule calls
the other eleven functions; they are only checked at expression level (81 calls, see above).

### All file sets

| Set | Files | Comparisons | identical | both abort | not comparable | deviating |
|---|---|---|---|---|---|---|
| `testdata`: the 14 test invoices | 14 | 84 | 79 | 4 | 1 | 0 |
| `cen-examples`: CII examples from the CEN package | 15 | 90 | 82 | 0 | 8 | 0 |
| `xr-testsuite`: CII instances of the XRechnung test suite 2026-08-31 | 41 | 246 | 205 | 0 | 41 | 0 |
| `random`: random invoices, fixed seed | 150 | 900 | 900 | 0 | 0 | 0 |
| `xr-mutants` | 11 | 66 | 55 | 0 | 11 | 0 |
| **Total** | **231** | **1386** | **1321** | **4** | **61** | **0** |

"Not comparable" are 58 Mustang runs (57 times Mustang picks a different rule set because of the identifier in the
document, once its schema fails) and 3 files for which the official KoSIT configuration has no
scenario.

What the sets cover:

- 36 CEN rules, 43 FeRD rules and 28 XRechnung rules fired at least once, together about
  4300 hits. In the random invoices: BR-CO-10 in 75 of 150 files, BR-CO-13 in 101, BR-CO-14 in 85,
  BR-CO-15 in 111, BR-CO-16 in 94, BR-S-08 in 59, BR-DEC-23 in 95.
- "First matching rule" displaced 1431 rule applications (62 430 were executed), so it is
  actually exercised.
- The recommendation of the official validator agrees in all 227 comparable cases: 61 times accept,
  166 times reject. All 150 random invoices are rejected; the accept case is only covered by the other sets.
- Run time of the spike: 35 to 190 ms per invoice for all three rule sets together, cold start, without any
  optimisation (every rule context searches the whole tree). The oracles need about 3 s per invoice, almost
  all of it JVM start-up.

## Pitfalls of the number semantics

### Untyped means `xs:double`

In most places the rules compute with untyped node values. Those become `xs:double`, not
`xs:decimal`. An engine that computes "sensibly" in decimal returns different verdicts:

- **Files 06 and 07:** a line with `1.005` is 1.00499999… as `xs:double`. BR-CO-10 sums in binary
  and expects `1.00` as the header total. A decimal engine would demand `1.01`. BR-S-08 casts the same
  values explicitly to `xs:decimal` and demands `1.01` for the same invoice. Two rules, two
  kinds of arithmetic, and both must be right.
- **File 08:** in binary `0.005` is slightly above half a cent and is rounded to `0.01`.
- **Files 09 and 10:** `round()` rounds halves towards plus infinity. `-0.125` becomes `-0.12`;
  commercial rounding would give `-0.13`. `Math.Round` with `MidpointRounding.AwayFromZero` is wrong here.
- **File 11:** BR-CO-11 has no cast. `1.005 * 10 * 10` gives 100.49999999999999, so `1.00`.
- `round()` must not be built as `floor(x + 0.5)`: for 0.49999999999999994 and for values from 2^52 on
  that is wrong.

`xs:double` and `xs:decimal` only drift apart for amounts with more than two decimal places, which
violate a BR-DEC rule anyway. The verdict "invalid" stays, but the list of hits changes.

### Negative zero

The only case in which the spike, with correct type conversion, deviated from the oracles.

Per the specification, in the general comparison an untyped value compared with a number becomes `xs:double`, and
−0 equals +0. Saxon-HE 12.8 compares differently in exactly this place, measured at the oracle with 159
expressions:

- The comparison uses Java's total order: −0 sorts before +0, NaN sorts above everything.
- If the number is an `xs:integer` and the text is an integer of at most 15 digits, the comparison is
  integral. There `-0` equals `0`, but `-0.00` does not.
- Typed values are not affected: `xs:double('-0.00') = 0` is true.

Consequences for real invoices:

- **BR-Z-09** checks "tax amount = 0", as do BR-AE-09, BR-E-09, BR-G-09, BR-IC-09 and BR-O-09. If
  `-0.00` is written there, the KoSIT validator reports an error. That can happen when a system computes
  `-100 × 0 %` for a credit note and writes the sign along; in the files only BR-Z-09 and BR-CO-14 fired.
- **BR-CO-14** compares the tax total with a rounded `xs:double` sum. If the sum is a small
  negative number or `-0.00`, the computed result is −0, and a tax total of `0.00` counts as wrong.

In the random invoices this affects 10 of 150 files (BR-Z-09 in 8, BR-CO-14 in 3). The CEN examples and
the XRechnung test suite contain no negative zero; without random data the case would not have been noticed.

The spike reproduces Saxon's behaviour (`Conv.SaxonUntypedNumericOrder`, about 40 lines). With
`SPIKE_STRICT_SPEC=1` it computes by the specification; then exactly these 10 files deviate and nothing else.

**To decide:** reproducing Saxon means giving the same verdict as the official validator, even where it
does not keep to the specification. Computing by the specification means letting an invoice pass that the
recipient rejects with the KoSIT validator. I recommend reproducing Saxon and emitting the case as a notice to the
user ("`-0.00` is treated as not equal to zero by common validators"). **Decided on 2026-12-03: reproduce Saxon,
with that notice.**

### `System.Decimal` is not enough

- `xs:decimal(xs:double)` is exact and has up to about 55 digits. `System.Decimal` carries 28. The spike
  converts exactly via the bit pattern and then rounds once; `(decimal)double` in .NET already rounds to
  15 digits and is unusable.
- In the 231 files rounding happened 348 times, every time when converting an `xs:double` to `xs:decimal`. No verdict
  changed: 28 digits are much finer than the distance between two `xs:double` values, so a rounding after that cannot
  cross a half-cent boundary. That is an argument, not a proof for all rules.
- Integers above 7.9 × 10^28 do not fit into `System.Decimal` at all.

For M3: our own decimal type made of `BigInteger` and scale, about 200 lines. The arithmetic of the spike
already works like that internally and only squeezes the result into `System.Decimal`.

### Decimal division is implementation-dependent

The specification does not fix the precision of `xs:decimal div xs:decimal`. Saxon, as measured:

- Scale = max(18, scale(a) − scale(b) + 18), on operands without trailing zeros.
- Rounding is half-down.
- `xs:integer div xs:integer` within 64 bits returns an `xs:integer` when the division is exact
  (`10 div 5` is the integer 2), beyond that an `xs:decimal`.

The rules almost always divide by 100, which is exact. `u:slack` in the XRechnung rules divides prices
by quantities; there the scale takes part in the verdict.

### Runtime errors are an outcome of their own

File 14 has two `LineTotalAmount` in the header total. The schema D16B allows that. Several CEN rules cast
the value, and a cast over two values is a type error (XPTY0004).

- Saxon aborts the whole transformation. There is no SVRL.
- The KoSIT validator reports "Processing errors" on the command line, but the validation report contains not a
  single message, the Schematron step counts as valid, and the recommendation is to reject.
- Mustang fails earlier, at the stricter FeRD schema.

The spike reports a hit "runtime error" with code and location for every affected check and goes on checking the
rest. For M3 it has to be decided whether the result is then called "cannot be validated" as in the validator or
shows the other hits. It must never pass silently.

### Further findings

- **General comparison of untyped against untyped** is a string comparison: `'10.0' = '10.00'`
  is false.
- **An empty sequence in arithmetic** gives the empty sequence, and then false in a comparison. Many rules build
  on that.
- **`test="false"`** in a FeRD rule is not a truth value but a step to the child element
  `false`. The rule fires on every empty element; that is intended. Keywords must therefore not be reserved
  in the parser (`div`, `mod`, `true` as element names).
- **`upper-case`** maps `ß` to `SS`, `ToUpperInvariant` does not.
- **The rule context is a pattern**, not a path from the root. `a/b` matches every `b` under an `a`. The
  spike rewrites every branch to `//branch`; for CII that is enough.
- **Variables under `pattern` are global** and are only computed when used. The XRechnung rules
  refer from one pattern to variables of another and to ones declared later.
- **The severities in the KoSIT report are those of the rule.** The re-gradings of the configuration (`customLevel`)
  only change the recommendation, not the message. BR-CL-13 is in the report as an error, and the invoice is
  accepted all the same.

## Regex translation

All 46 regex expressions of the case file agree with Saxon. The rule files themselves need little:
CEN CII one `matches`, FeRD EXTENDED two, XRechnung CII seven `matches`, one `replace`, three `tokenize`.

| XPath | .NET | Why |
|---|---|---|
| `.` | `[^\n\r]` | In .NET `.` also matches `\r`. |
| `$` | `\z`, with flag `m`: `(?=\n\|\z)` | In .NET `$` also matches before a line end at the very end. |
| `\s` | `[ \t\n\r]` | In .NET Unicode white space counts as well. |
| `\d` | `\p{Nd}` | The same, but `RegexOptions.ECMAScript` must not be set. |
| `\w` | `[\p{L}\p{M}\p{N}\p{S}]` | In XPath `_` is not part of it, `+` and `€` are. |
| `\i`, `\c` | spelled-out XML name ranges | Do not exist in .NET. |
| `[a-z-[aeiou]]` | unchanged | .NET supports character class subtraction. |
| `(?=`, `(?<`, `\b`, `\A` | error FORX0002 | Invalid in XPath 2.0; must not slip through. |
| Replacement `$1`, `\$`, `\\` | `${1}`, `$$`, `\` | Own syntax; a match on the empty string is FORX0003. |

Every expression runs with a time limit and `CultureInvariant`. The flags `i`, `m`, `s`, `x` and back-references are
implemented; an unknown flag is an error (FORX0001).

## XSLT parts of the XRechnung rules

The plan assumes two functions with three elements. In fact `XRechnung-CII-validation.sch`
2.6.0 contains:

- **14 functions**, not 2. Twelve come from the Peppol rules and are declared as
  `<function xmlns="http://www.w3.org/1999/XSL/Transform">`. A search for `xsl:function` does not find
  them.
- **Elements:** `param` with and without `as`, `variable` in three forms (`select`, text content, `as` with
  instructions as content), `sequence`, and in one function `choose`/`when`/`otherwise`.
- **Recursion** and calls from function to function.
- **`<include href="../common.sch"/>`**, whose root is a pattern with 20 global variables.
- **No** templates, keys, `for-each` or `call-template`. Everything stays in `xsl:function`.

Of the 14 functions the CII rules call three (`u:slack`, `u:decimalOrZero`, `xr:checkIBAN`). The
other eleven are meant for identifiers from other countries and are unused in the CII rules of XRechnung.

The spike implements exactly this subset, 160 lines. Deviation in the model: a variable with text content is
a temporary tree in XSLT and an untyped value in the spike. For the 14 functions that is equivalent.

## What the spike does not cover

- **UBL.** `XRechnung-UBL-validation.sch` loads except for four rule contexts. They start with a parenthesised
  union or a filter with a variable, such as `(/ubl:Invoice | /cn:CreditNote)[$isCVD]/…`. The
  rewrite to `//branch` does not cover that; it needs real pattern evaluation. The CEN rules for UBL
  have not been inventoried.
- **Message texts.** The expressions in `value-of` are compiled, but not evaluated or compared.
- **Abstract patterns and rules**, nested `include`, `diagnostics`. CEN ships a preprocessed
  version without abstract patterns; that one was used.
- **XPath:** `instance of`, `treat as`, node comparisons (`is`, `<<`, `>>`), the axes `following`,
  `preceding` and `namespace`, node tests with an argument, date and time types other than `xs:date`, collations.
  None of the four rule files needs any of it; all of it leads to a load error.
- **The comparison itself has limits:**
  - A file with a runtime error counts as "abort" and hides its other hits.
  - The KoSIT columns recognise an abort only as such, without an error code.
  - The column "KoSIT official" takes scenario and re-gradings from the report of the oracle.
  - Locations are compared without namespaces.
  - Mustang is comparable for only 173 of the 231 files.
  - The random invoices follow a single template: they vary numbers, not structures.

## Effort for the complete engine (M3)

The spike was written in one go and covers the difficult parts. For an engine that can be
shipped I estimate **15 to 20 working days**. Read the spike code as a model, do not
carry it over.

| Part | Days | Content |
|---|---|---|
| Values and arithmetic | 3 | Own decimal type, types cleanly separated, the 638 oracle expressions as tests |
| Parser and evaluator | 3–4 | Complete XPath 2.0 grammar, error codes, locations in messages |
| Functions and regex | 2 | Inventory what all rule files use, reject the rest loudly |
| Patterns and Schematron | 3–4 | Real pattern evaluation in one tree traversal instead of a search per rule, parenthesised patterns for UBL, phases, message texts |
| `xsl:function`, `include` | 1 | The subset from the spike, with tests per function |
| Result and configuration | 1–2 | Three outcomes, scenarios and re-gradings as in the KoSIT configuration |
| Oracle tests as a permanent fixture | 2–3 | Check in the expected values (they run without Docker), a Docker run to refresh them, random invoices with more structural variety |

Not included: the UBL rules of CEN and whatever constructs new rule versions bring along. The
inventory command of the spike shows within seconds what is missing for a new rule file.

The biggest risk is not in building but in staying the same: every new version of Saxon or of the
rule files can change a behaviour like the negative zero. Hence condition 2.

## Open decisions

1. ~~Reproduce Saxon or follow the specification (negative zero)?~~ **Decided on 2026-12-03: reproduce Saxon.**
   The engine judges like the official validator and emits a notice on `-0.00`.
2. On a runtime error: the whole validation "cannot be validated" like the validator, or hits per rule?
3. Our own decimal type now, or `System.Decimal` knowing about the 28 digits?
4. UBL in M3 or later? The parenthesised patterns depend on that.

## Reproducing the results

All commands are run from `spike/schematron/`. The oracles need Docker; Java does not have to be installed.

```bash
oracle/fetch.sh
```

Downloads validators and rule files to `.tools/` (about 100 MB). `.tools/` and `out/` are in `.gitignore`;
the CEN rules are licensed under EUPL-1.2 and do not belong in the repository.

```bash
dotnet build SchematronSpike
```

```bash
oracle/oracle.sh testdata testdata
```

Sends the 14 test invoices through all oracles, output under `out/testdata/`, about 40 seconds.

```bash
dotnet SchematronSpike/bin/Debug/net10.0/schematron-spike.dll compare testdata testdata
```

Puts the spike next to it and writes `out/testdata/comparison.md`. Exit code 1 on a deviation.
The command looks for `.tools/` and `out/` in the current directory.

```bash
oracle/corpora.sh
```

The four further file sets, about ten minutes. The script has run through completely once and gave
the same tables as the step-by-step run before it; the random invoices come from a fixed
seed. `oracle/fetch.sh`
has not run completely again since the test suite was added to it; the download address has been checked.

```bash
oracle/xpath-oracle.sh
```

```bash
oracle/functions-oracle.sh
```

These refresh the expected values under `numerics/` from Saxon. Counter-check:

```bash
dotnet SchematronSpike/bin/Debug/net10.0/schematron-spike.dll xpath numerics/cases.txt numerics/context.xml | diff numerics/expected-saxon.txt -
```

Further commands: `inventory <rules.sch>` lists unsupported constructs of a rule file,
`validate <rules.sch> <invoice.xml>` prints the hits as a table.

### Files

| Path | Content |
|---|---|
| `SchematronSpike/XPath/` | Lexer, parser, syntax tree, evaluator, values and conversions, functions, regex translation |
| `SchematronSpike/Schematron/` | Loader, execution, `xsl:function` |
| `SchematronSpike/Comparison.cs` | Comparison with the oracle output |
| `numerics/` | Case files, contexts and expected values generated by Saxon (never changed by hand) |
| `oracle/` | Scripts for download and oracle runs, the `xsl:evaluate` stylesheet, our own KoSIT scenario |
| `testdata/` | The 14 test invoices and their generators (`generate.py`, `random_invoices.py`, `mutants.py`) |
| `selection-*.txt` | The rules of the tables above |
