# Standards compatibility by Raitung release

Find your `Raitung.Validation` version in the last column. A starting version applies through this
checkout unless the row gives a last version. For example, 1.0.0 and 1.1.0 have the same coverage.
Versions 1.2.0 and 1.3.0 also support Peppol 3.0.22, 1.4.0 adds Peppol 3.1.0, and 1.7.0 adds Factur-X 1.10.
The table describes the source, including versions in preparation. NuGet lists the versions available
to install. [Published packages][packages] · [Release history][releases]

| Validation scenario and tested rules | Document syntax | Raitung.Validation versions |
| --- | --- | --- |
| Factur-X 1.09.2 / ZUGFeRD 2.5 (MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED) | CII D22B | From [1.0.0][v100] |
| Factur-X 1.10 / ZUGFeRD 2.6 (MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED) | CII D25A-1 | From 1.7.0 |
| EN 16931 (CEN 1.3.16) | CII D16B (KoSIT), UBL 2.1 Invoice and CreditNote | From [1.0.0][v100] |
| XRechnung 3.0.2, including CVD (CEN 1.3.16 + XRechnung rules 2.6.0) | CII D16B, UBL 2.1 Invoice and CreditNote | From [1.0.0][v100] |
| XRechnung 3.0.2 Extension (CEN 1.3.16 + XRechnung rules 2.6.0) | CII D16B, UBL 2.1 Invoice | From [1.0.0][v100] |
| Peppol BIS Billing 3.0.22 (OpenPeppol's CEN 1.3.16 layer) | UBL 2.1 Invoice and CreditNote | From [1.2.0][v120] |
| Peppol BIS Billing 3.1.0 (OpenPeppol's CEN 1.3.17 layer) | UBL 2.1 Invoice and CreditNote | From 1.4.0 |

Peppol validation is opt-in. The loader overloads without a release argument select 3.0.22.
In the 1.4.0 source, pass `PeppolBillingRelease.V310` to select 3.1.0 or `PeppolBillingRelease.V3022`
to select 3.0.22 explicitly. [Usage example][peppol-usage]

Factur-X 1.10 validation is opt-in too, because both Factur-X releases use the same specification identifiers.
A validator without a release applies 1.09.2, as every version before 1.7.0 does. From 1.7.0, set
`InvoiceValidatorOptions.FacturXRelease` to `FacturXRelease.V110` to apply the 1.10 schemas, rules and code lists,
or to `FacturXRelease.V1092` to select 1.09.2 explicitly. The report's `RuleSets` names the applied release as
version `1.09.2` or `1.10.0`. [Usage example](validation.md#select-the-factur-x-release) ·
[Verdict comparison](#what-changes-with-factur-x-110)

For CII with specification identifier `urn:cen.eu:en16931:2017`, the default validator selects the Factur-X
EN 16931 profile. Select `ValidationScenarios.KoSit` to run the CEN rules for that identifier. The XRechnung
scenarios apply the severity overrides from KoSIT's 2026-08-31 configuration.
[Scenario definitions](https://github.com/dariuszparys/raitung/blob/v1.3.0/src/Raitung.Validation/ValidationScenario.cs)

For each scenario, see which files the NuGet packages embed, which to supply, and how to verify the downloads in
[Validation rule sources](validation-rule-sources.md).

## Which ZUGFeRD 2.6 and Factur-X 1.10 invoices can you receive?

ZUGFeRD 2.6 and Factur-X 1.10 are based on UN/CEFACT CII D25A-1 and apply from 4 January 2027.
[FeRD announcement][ferd-26]. A 1.10 invoice carries the same specification identifier (BT-24) as a 1.09.2
invoice, so the identifier doesn't tell you which release the sender used.

The table shows what the source in this checkout does with a 1.10 invoice. Opening, recovering the XML, reading
the model and validating are separate steps, and an invoice can pass one step and fail the next.

| Profile | Detect and open | Recover the XML | Read the model | Validate with 1.09.2 (no release selected) | Validate with 1.10 (`FacturXRelease.V110`) |
| --- | --- | --- | --- | --- | --- |
| MINIMUM | Yes | Byte for byte | Yes | Same verdict as before if the invoice has the header delivery group. Invalid if it omits the group. | Yes, with the 1.10 schema, rules and code lists of the profile |
| BASIC WL | Yes | Byte for byte | Yes | As for MINIMUM | As for MINIMUM |
| BASIC | Yes | Byte for byte | Yes | As for MINIMUM | As for MINIMUM |
| EN 16931 | Yes | Byte for byte | Yes | As for MINIMUM | As for MINIMUM |
| EXTENDED | Yes | Byte for byte | Yes, including [pricing](extended-pricing.md), subject to the line limits below | As for MINIMUM. Also invalid if the invoice uses a new pricing element. | As for MINIMUM |

Each cell holds for standalone XML and for the same XML embedded in a hybrid PDF.
For the five XMP levels, the German and French attachment relationships, release choice
and the narrower scope of page generation, see [hybrid PDFs](hybrid-pdf.md#choose-the-factur-x-release).

### What Factur-X 1.10 allows that 1.09.2 doesn't

These differences come from comparing the 1.09.2 and 1.10 schemas of each profile:

- **All profiles:** `ApplicableHeaderTradeDelivery` is optional.
- **BASIC, EN 16931 and EXTENDED:** The schema limits a quantity's unit code to three characters.
- **EXTENDED:**
  - A line can repeat `GrossPriceProductTradePrice` and `NetPriceProductTradePrice` up to three times. A group
    with a `TypeCode` (BT-X-617, BT-X-618; `AAK` or `AAL`) is a price variation. The group without one is the
    applied price (BT-148, BT-146).
  - A line can carry `EffectiveNetProductTradePrice`.
  - A price's `IncludedTradeTax` and the header VAT breakdown can carry `GrandTotalAmount`, an amount that
    includes VAT.
  - A line can omit `SpecifiedLineTradeSettlement`, for example a `GROUP` line (BT-X-8).
  - A line can reference more than one preceding invoice in `InvoiceReferencedDocument`.

### Limits when you read the model

- [EXTENDED pricing](extended-pricing.md) covers price variations, effective prices, price adjustments
  and amounts including VAT. Use the 1.10 writer to preserve 1.10-only fields. A duplicate applied price,
  different applied gross and net bases, or multiple line VAT assignments cause a read error in EXTENDED.
- `CiiReader` reads the price group without a `TypeCode` as the applied price. Raitung 1.6.0 and earlier take the
  last net price group instead, so a variation that follows the applied price replaces BT-146.
- A `GROUP` or `INFORMATION` line (BT-X-8) can leave out its quantity, net price, net amount and VAT category.
  [`InvoiceLine.OmittedValues`](invoice-fidelity.md#keep-group-lines-that-leave-out-values) marks them.
- If any other line lacks one of these, `ReadInvoice` throws `InvoiceReadException`. `InvoiceDocument.Xml` stays
  available for validation and storage. The schema allows this, but the rules of both releases don't.
- A negative unit price is read as supplied.

### Limits when you validate

- The invoice doesn't name its release, and Raitung doesn't guess it from the content or a date. A validator
  without a release applies 1.09.2. Select `FacturXRelease.V110` for an invoice that follows ZUGFeRD 2.6.
- With 1.09.2, the schema rejects a structure that only 1.10 allows. The report is `Invalid` with schema findings,
  and the rule set is `Skipped`. Codes and rules that 1.10 adds, changes or removes aren't applied.
- With 1.10, an invoice that 1.09.2 accepts can get another verdict or other findings.
  [What changes](#what-changes-with-factur-x-110)
- Mustang adds checks of its own to the FeRD rules, for example a warning for the line hierarchy of a `GROUP`
  line. Raitung applies the schema and the published rules only.
- Select the release separately on `CiiWriter`, `CiiSchemaValidator` and `InvoiceValidator`. The public
  lookup tables in `Raitung.CodeLists` still follow 1.09.2. The validator uses the selected release's lists.

### What is tested, and what isn't

**Synthetic fixtures.** The [fixtures][fx110-fixtures] cover all five profiles. For each profile, one fixture is
valid in both releases and one omits the header delivery group. Five more EXTENDED fixtures cover price variations,
a negative unit price, amounts that include VAT, the effective net price and a `GROUP` line without a settlement
group. [Tests][fx110-tests]

With `FacturXRelease.V110`, each fixture is valid and has no findings, as standalone XML and from a hybrid PDF.
Mustang-CLI 2.27.0 gives the same verdict for each fixture, and Mustang-CLI 2.26.0 gives the 1.09.2 verdict.
[Recorded reference results][fx110-receipt-oracle]. The embedded 1.10 files come from `schema/ZF_260` and
`schematron/ZF_260` in [Mustang-CLI 2.27.0][mustang227]
(JAR SHA-256 `731ec37f62048202ca28b0d05c4e66ec96363acd547ae0c39fec1d979a83bb70`). They match the schemas, rules
and code lists in the official package, apart from line endings and file names. To repeat the check from a
checkout:

```sh
just fetch-test-inputs
dotnet run --project tests/Raitung.Documents.Tests -- -class Raitung.Documents.Tests.FacturX110Tests
dotnet run --project tests/Raitung.Validation.Tests -- -class Raitung.Validation.Tests.FacturXReleaseTests
```

Versions of this page before 1.7.0 called every fixture valid against the 1.10 rules. The test behind that
statement checked only that no rule failed to evaluate. One fixture was invalid in both releases: the `GROUP`
line fixture used a line status code that the code list doesn't hold. The fixture is corrected, and the code is
kept as [a negative fixture][fx110-changes].

**Codes and rules that 1.10 changes.** Sixteen more [fixtures][fx110-changes] each change one code or break one
rule. They cover all five profiles, each with at least one invoice that 1.10 accepts and one that it rejects.
[Verdicts](#what-changes-with-factur-x-110)

**Writer output.** All six [generated EXTENDED pricing samples](../tests/oracle/corpora/cii-facturx-1.10-pricing)
pass Mustang 2.27.0. The sample with two VAT exemptions at the same rate has two `BR-FXEXT-E-08ini` warnings
under the earlier grouping rule. The split by exemption passes. Mustang 2.26.0 accepts `price-both-releases.xml`
and rejects the other five at the schema. [Recorded results](../tests/oracle/expected/cii-facturx-1.10-pricing.tsv)

**Packed hybrid invoices.** [The package check](../CONTRIBUTING.md#verify-packed-hybrids) embeds the paired
delivery fixtures for all five profiles. It also checks a negative price change, allowances and charges,
and rounding from a VAT-inclusive price on supplied EXTENDED pages. Two applied net prices fail
`BR-FXEXT-14` under 1.10 even though the PDF passes PDF/A-3b. The EN 16931 renderer's German invoice and
English credit note are checked with both Mustang versions. These are synthetic cases.
The cases without a delivery group isolate a schema difference. The German usage rule
`BR-FX-DE-04` warns about missing delivery dates, periods or country information even
when the automated checks report no finding.

Mustang 2.27.0 accepts the €9.99 rounding case as standalone XML and PDF with zero failed rules.
Its additional arithmetic check (warning 10) computes €9.98 by rounding VAT on €8.39 net.
The [supplied €1.60 residual VAT](extended-pricing.md) follows section 7.6.3.3. The check requires
that specific warning on both forms and rejects unexpected warnings.

**Official examples.** The ZUGFeRD 2.6 package holds 65 example invoices, each as an XML file and as a hybrid PDF:
61 in the five Factur-X profiles and 4 XRechnung invoices. [Recorded result for each file][fx110-examples]

- All 130 files open. The XML embedded in each PDF equals the XML file of the same example, apart from line endings.
- All 61 Factur-X examples are valid with the embedded 1.09.2 rules and with the embedded 1.10 rules. No example
  uses a structure that only 1.10 allows, so the synthetic fixtures are the only test of those structures.
- Mustang-CLI 2.27.0 also reports all 61 XML files as valid. This comparison was run once, in December 2026;
  the oracle tooling doesn't record it, because the examples aren't in the repository.
- The model keeps the value of every element of the MINIMUM, BASIC WL, BASIC, EN 16931 and XRechnung examples.
- Of the 28 EXTENDED examples, the model reads 26. One retains all recorded values, and 25 lose between
  4 and 68 values outside the supported subset. Two examples with `GROUP` lines can't be read.

**French examples.** The FNFE-MPE package "5. FACTUR-X 1.10 - FR Examples all Profiles" holds 102 example
invoices, each as a commented XML file and as a hybrid PDF: 19 in each of the MINIMUM, BASIC WL, BASIC and
EN 16931 profiles and 26 in EXTENDED. [Recorded result for each file][fx110-fr-examples]

- All 204 files open. The XML embedded in each PDF equals the XML file of the same example, apart from line endings.
- All 102 examples are valid with the embedded 1.09.2 rules and with the embedded 1.10 rules. No example uses a
  structure that only 1.10 allows.
- Mustang-CLI 2.27.0 also reports all 102 XML files as valid, in the same one-time comparison.
- The model keeps the value of every element of the MINIMUM, BASIC WL, BASIC and EN 16931 examples.
- Of the 26 EXTENDED examples, the model reads 21. Seventeen keep every recorded value, and four lose
  between 1 and 12. Five examples with sub-lines can't be read. Three have a line without a VAT category
  (BG-30), and two have a line whose `ApplicableTradeTax` holds no category code.

The tables and counts of both packages were recorded before `CiiReader` kept `GROUP` and `INFORMATION` lines that
leave out values. The new behavior is tested with synthetic invoices only.

The example tables compare element values after reading and rewriting with the default writer.
For these readable examples the 1.10 writer produces the same elements apart from omitted empty
delivery groups and line settlement groups. This comparison does not imply byte-exact reconstruction of a sender's XML.

The packages aren't in this repository, and FeRD asks for a registration before the download. To repeat the check:

1. Download a package: the German or the English ZUGFeRD 2.6 package from the [FeRD publication page][ferd-download],
   or the French examples from the [FNFE-MPE Factur-X page][fnfe-download].
2. Import the examples. The script checks each file against its SHA-256 in the manifest of the
   [ZUGFeRD 2.6 examples][fx110-manifest] or the [French examples][fx110-fr-manifest].

   ```sh
   just import-factur-x-examples PACKAGE_ZIP
   just import-factur-x-fr-examples FRENCH_PACKAGE
   ```

   Replace `PACKAGE_ZIP` with the path of the downloaded `ZUGFeRD_2.6.0_DE.zip` or `ZUGFeRD_2.6.0_EN.zip`.
   Replace `FRENCH_PACKAGE` with the path of the downloaded French zip file or of the folder it was unpacked to.
3. Run the test. Without an imported package, the test for that package is skipped.

   ```sh
   just fetch-test-inputs
   dotnet run --project tests/Raitung.Documents.Tests -- -class Raitung.Documents.Tests.FacturX110ExampleCorpusTests
   ```

In a separate December 2026 check, all 163 official Factur-X PDFs passed veraPDF (PDF/A-3b)
and Mustang 2.27.0. One French example had two `BR-FXEXT-E-08ini` warnings in both XML and
PDF form. The four XRechnung examples were outside that comparison. Neither package has
invalid examples, so the negative cases are synthetic.

Selecting a validation release applies to the embedded XML. The [packed hybrid checks](hybrid-pdf.md#what-the-hybrid-declares)
inspect PDF/A, XMP and page text separately on generated documents. They cannot establish
full semantic equivalence for arbitrary incoming pages.

## What changes with Factur-X 1.10?

The schema differences are listed under
[What Factur-X 1.10 allows that 1.09.2 doesn't](#what-factur-x-110-allows-that-1092-doesnt). The rules and code
lists of the two releases differ as follows. The list comes from comparing the files of each profile.

- **Rule identifiers:** Every assertion has an identifier and a severity flag. The rules for the Canary Islands
  (IGIC) and for Ceuta and Melilla (IPSI) are renamed from `BR-AF-*` and `BR-AG-*` to `BR-IG-*` and `BR-IP-*`.
  `CII-SR-464` and `CII-SR-471` are removed.
- **BASIC WL, BASIC and EN 16931:** `BR-CO-25` is new, as a warning: an invoice with an amount due needs a due
  date or payment terms.
- **EXTENDED:** `BR-FXEXT-13` and `BR-FXEXT-14` allow one gross and one net price group without a `TypeCode`.
  `BR-FXEXT-27` and the warning `BR-FXEXT-CO-32` are new. `BR-FXEXT-04`, `CII-SR-465` and `CII-SR-466` are
  removed.
- **Code lists:** New ISO 6523 scheme identifiers, among them `0249` to `0251`, the electronic address scheme
  `9960`, and the Spanish VAT exemption reason codes `VATEX-ES-*`.

The table shows the verdict and the rules with a warning or an error for each fixture, with no release selected
and with `FacturXRelease.V110`. Mustang-CLI 2.26.0 and 2.27.0 give the same verdict in each cell.
"Additional warning" stands for `RAITUNG-PAYMENT-TERMS-MISSING`, one of
[Raitung's own checks](validation.md#checks-beyond-the-published-rules), which don't change the verdict.
[Fixtures][fx110-changes] · [Recorded reference results][fx110-changes-oracle] · [Test][fx110-release-tests]

| Fixture | Change | 1.09.2 | 1.10 |
| --- | --- | --- | --- |
| `minimum-legal-scheme-0251` | Scheme `0251` for the seller's legal registration | Invalid: `FX-SCH-A-000410` | Valid |
| `minimum-legal-scheme-unknown` | Scheme `9999`, which neither release knows | Invalid: `FX-SCH-A-000410` | Invalid: `FX-SCH-A-000410` |
| `basic-wl-exemption-vatex-es` | Exemption reason code `VATEX-ES-IVA20` | Invalid: `FX-SCH-A-000181` | Valid |
| `basic-wl-exemption-code-unknown` | Exemption reason code `VATEX-XX-1` | Invalid: `FX-SCH-A-000181` | Invalid: `FX-SCH-A-000181` |
| `basic-wl-no-payment-terms` | No due date and no payment terms | Valid, additional warning | Valid, warning `BR-CO-25` |
| `basic-exemption-vatex-es` | Exemption reason code `VATEX-ES-IVA20` | Invalid: `FX-SCH-A-000510` | Valid |
| `basic-no-payment-terms` | No due date and no payment terms | Valid, additional warning | Valid, warning `BR-CO-25` |
| `basic-unit-code-too-long` | Unit code `HOUR` | Invalid: `FX-SCH-A-000534` | Invalid: schema |
| `en16931-global-id-scheme-0249` | Scheme `0249` for the seller's global identifier | Invalid: `FX-SCH-A-000579` | Valid |
| `en16931-no-payment-terms` | No due date and no payment terms | Valid, additional warning | Valid, warning `BR-CO-25` |
| `en16931-igic` | VAT category `L` (IGIC) | Valid | Valid |
| `en16931-igic-without-seller-tax-id` | Category `L` without a seller VAT identifier | Invalid: `BR-AF-02` | Invalid: `BR-IG-02` |
| `en16931-exemption-code-unknown` | Exemption reason code `VATEX-XX-1` | Invalid: `FX-SCH-A-000589` | Invalid: `FX-SCH-A-000589` |
| `extended-exemption-vatex-es` | Exemption reason code `VATEX-ES-IVA20` | Invalid: `FX-SCH-A-000855`, warning `BR-FXEXT-E-08rev` | Valid, warning `BR-FXEXT-E-08rev` |
| `extended-two-applied-net-prices` | Two net price groups without a `TypeCode` | Invalid: schema | Invalid: `BR-FXEXT-14` |
| `extended-line-status-code-unknown` | Line status code `TYPE_LINE` | Invalid: `FX-SCH-A-000334` | Invalid: `FX-SCH-A-000334` |

### Reproduce a 1.09.2 verdict

A validator without a release gives the 1.09.2 verdict in every Raitung version, so no code change is needed. To
state the release in code, pass `FacturXRelease.V1092`. Save a [fixture][fx110-changes] such as
`en16931-no-payment-terms.xml` and validate it with both releases:

```csharp
using Raitung.Cii;
using Raitung.Validation;

var xml = File.ReadAllBytes("en16931-no-payment-terms.xml");
foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
{
    var report = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(xml);
    Console.WriteLine($"{report.RuleSets[0].Version} {report.Status} {string.Join(" ", report.Findings.Select(f => f.RuleId))}");
}
```

It prints `1.09.2 Valid RAITUNG-PAYMENT-TERMS-MISSING` and `1.10.0 Valid BR-CO-25`. The first warning is
[Raitung's own](validation.md#checks-beyond-the-published-rules), the second comes from the 1.10 rules. The reference
validators are Mustang-CLI 2.26.0 for 1.09.2 and Mustang-CLI 2.27.0 for 1.10; Mustang-CLI 2.27.0 holds the 1.10 files
only.

## What changes with Peppol BIS Billing 3.1.0?

When both the seller and buyer are in Germany, rule `DE-R-T02` checks the URL of an external supporting document
(BT-124). The test adds the relative URL `support.pdf` to a German invoice. The document passes the UBL 2.1
schema. [Base invoice][base-invoice] · [Invoice with the relative URL][de-url]

The original comparison for [issue #41][issue41] ran both rule pairs in SaxonC-HE 12.8 with the ISO
Schematron compiler. The [issue #32][issue32] corpus records both verdicts from Saxon-HE 12.8 in the KoSIT
validator, compiling each layer independently. [Original compiler settings][iso-compiler] ·
[3.0.22 oracle results][oracle3022] · [3.1.0 oracle results][oracle310]

| Upstream rules applied to the same invoice | CEN UBL findings | Peppol UBL findings | Invoice verdict |
| --- | --- | --- | --- |
| 3.0.22 | None (1.3.16) | One warning, `DE-R-T02` | **Valid** |
| 3.1.0 | None (1.3.17) | One fatal finding, `DE-R-T02` | **Invalid** |

OpenPeppol's tests for this rule change the expected finding from a warning to an error for the same German
invoice. [3.0.22 reference test](https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/38d693d71d28d813781323a6ca97324edcc4d239/rules/unit-UBL-DE/UBL-IN_DE-R-T02.xml#L1369-L1376)
· [3.1.0 reference test](https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/35f81dfd97a01043af84e4c546686fd6ff824877/rules/unit-UBL-DE/UBL-IN_DE-R-T02.xml#L1369-L1376)
· [3.1.0 release notes](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/#_version_3_1_0)

### Reproduce the 3.0.22 verdict

In an empty directory, create a .NET 10 console project and pin the validation package. Use the fetch script
from the v1.3.0 checkout to download both 3.0.22 files and verify their SHA-256 checksums.

```sh
dotnet new console --framework net10.0
dotnet add package Raitung.Validation --version 1.3.0
sh /path/to/raitung/eng/fetch-peppol-rules.sh rules-3.0.22
```

Save the [invoice with the relative URL][de-url] as `de-url.xml` in the project directory and replace `Program.cs` with the following code.

```csharp
using Raitung.Validation;

var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    Scenarios = ValidationScenarios.PeppolBilling,
    PeppolBillingRules = PeppolBillingRules.FromDirectory("rules-3.0.22"),
});
var report = validator.Validate(File.ReadAllBytes("de-url.xml"));
Console.WriteLine(report.Status);
foreach (var finding in report.Findings)
{
    Console.WriteLine($"{finding.RuleId} {finding.Severity}");
}
```

Run `dotnet run` from the project directory. It prints `Valid` and `DE-R-T02 Warning`.

[v100]: https://github.com/dariuszparys/raitung/releases/tag/v1.0.0
[v120]: https://github.com/dariuszparys/raitung/releases/tag/v1.2.0
[packages]: https://www.nuget.org/packages/Raitung.Validation#versions-body-tab
[releases]: https://github.com/dariuszparys/raitung/releases
[issue41]: https://github.com/dariuszparys/raitung/issues/41
[issue32]: https://github.com/dariuszparys/raitung/issues/32
[base-invoice]: https://github.com/dariuszparys/raitung/blob/v1.3.0/tests/oracle/corpora/peppol-billing/01-invoice.xml
[iso-compiler]: https://github.com/dariuszparys/raitung/blob/v1.3.0/eng/oracle/refresh.py#L180-L200
[de-url]: https://github.com/dariuszparys/raitung/blob/042e6f96e13b0ba2ffd273e9812b438f5b9c2d71/tests/oracle/corpora/peppol-billing/19-german-external-document.xml
[oracle3022]: https://github.com/dariuszparys/raitung/blob/042e6f96e13b0ba2ffd273e9812b438f5b9c2d71/tests/oracle/expected/peppol-billing.tsv
[oracle310]: https://github.com/dariuszparys/raitung/blob/042e6f96e13b0ba2ffd273e9812b438f5b9c2d71/tests/oracle/expected/peppol-billing-3.1.0.tsv
[peppol-usage]: https://github.com/dariuszparys/raitung/blob/042e6f96e13b0ba2ffd273e9812b438f5b9c2d71/README.md#validate-a-peppol-bis-billing-document
[ferd-26]: https://www.ferd-net.de/aktuelles-veranstaltungen/aktuelles/news/zugferd-26-neues-release-bringt-die-e-rechnung-weiter-voran
[mustang227]: https://github.com/ZUGFeRD/mustangproject/releases/tag/core-2.27.0
[fx110-fixtures]: ../tests/Raitung.Documents.Tests/Fixtures/factur-x-1.10
[fx110-tests]: ../tests/Raitung.Documents.Tests/FacturX110Tests.cs
[fx110-receipt-oracle]: ../tests/oracle/expected/cii-facturx-1.10-receipt.tsv
[fx110-changes]: ../tests/oracle/corpora/cii-facturx-1.10
[fx110-changes-oracle]: ../tests/oracle/expected/cii-facturx-1.10.tsv
[fx110-release-tests]: ../tests/Raitung.Validation.Tests/FacturXReleaseTests.cs
[ferd-download]: https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-english
[fx110-examples]: ../tests/Raitung.Documents.Tests/Expected/factur-x-1.10-examples.tsv
[fx110-manifest]: ../eng/factur-x-1.10-examples.sha256
[fnfe-download]: https://www.fnfe-mpe.org/factur-x/
[fx110-fr-examples]: ../tests/Raitung.Documents.Tests/Expected/factur-x-1.10-fr-examples.tsv
[fx110-fr-manifest]: ../eng/factur-x-1.10-fr-examples.sha256
