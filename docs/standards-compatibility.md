# Standards compatibility by Raitung release

Find your `Raitung.Validation` version in the last column. A starting version applies through this
checkout unless the row gives a last version. For example, 1.0.0 and 1.1.0 have the same coverage.
Versions 1.2.0 and 1.3.0 also support Peppol 3.0.22, and 1.4.0 adds Peppol 3.1.0.
The table describes the source, including versions in preparation. NuGet lists the versions available
to install. [Published packages][packages] · [Release history][releases]

| Validation scenario and tested rules | Document syntax | Raitung.Validation versions |
| --- | --- | --- |
| Factur-X 1.09.2 / ZUGFeRD 2.5 (MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED) | CII D22B | From [1.0.0][v100] |
| EN 16931 (CEN 1.3.16) | CII D16B (KoSIT), UBL 2.1 Invoice and CreditNote | From [1.0.0][v100] |
| XRechnung 3.0.2, including CVD (CEN 1.3.16 + XRechnung rules 2.6.0) | CII D16B, UBL 2.1 Invoice and CreditNote | From [1.0.0][v100] |
| XRechnung 3.0.2 Extension (CEN 1.3.16 + XRechnung rules 2.6.0) | CII D16B, UBL 2.1 Invoice | From [1.0.0][v100] |
| Peppol BIS Billing 3.0.22 (OpenPeppol's CEN 1.3.16 layer) | UBL 2.1 Invoice and CreditNote | From [1.2.0][v120] |
| Peppol BIS Billing 3.1.0 (OpenPeppol's CEN 1.3.17 layer) | UBL 2.1 Invoice and CreditNote | From 1.4.0 |

Peppol validation is opt-in. The loader overloads without a release argument select 3.0.22.
In the 1.4.0 source, pass `PeppolBillingRelease.V310` to select 3.1.0 or `PeppolBillingRelease.V3022`
to select 3.0.22 explicitly. [Usage example][peppol-usage]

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

| Profile | Detect and open | Recover the XML | Read the model | Validate with the embedded 1.09.2 rules |
| --- | --- | --- | --- | --- |
| MINIMUM | Yes | Byte for byte | Yes | Same verdict as before if the invoice has the header delivery group. Invalid if it omits the group. |
| BASIC WL | Yes | Byte for byte | Yes | As for MINIMUM |
| BASIC | Yes | Byte for byte | Yes | As for MINIMUM |
| EN 16931 | Yes | Byte for byte | Yes | As for MINIMUM |
| EXTENDED | Yes | Byte for byte | Yes, without the new pricing terms. No, if a line has no VAT category. | As for MINIMUM. Also invalid if the invoice uses a new pricing element. |

Each cell holds for standalone XML and for the same XML embedded in a hybrid PDF.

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

- The model has no members for price variations, the effective net price or the amounts that include VAT.
  `CiiReader` skips them. `InvoiceDocument.Xml` and the validator still see them.
- `CiiReader` reads the price group without a `TypeCode` as the applied price. Raitung 1.6.0 and earlier take the
  last net price group instead, so a variation that follows the applied price replaces BT-146.
- If a line has no VAT category (BG-30), `ReadInvoice` throws `InvoiceReadException`. `InvoiceDocument.Xml` stays
  available for validation and storage. This affects a `GROUP` line (BT-X-8) that omits `ApplicableTradeTax`,
  which 1.09.2 also allows, and a line that omits `SpecifiedLineTradeSettlement`, which only 1.10 allows.
- If a line's `ApplicableTradeTax` has no category code, `ReadInvoice` also throws `InvoiceReadException`. The
  EXTENDED profile allows this in 1.09.2 and in 1.10; two French sub-line examples contain only a `DueDateTypeCode`.
- A negative unit price is read as supplied.

### Limits when you validate

- The packages embed the Factur-X 1.09.2 schemas and rules. If an invoice uses a structure that only 1.10 allows,
  the 1.09.2 schema rejects it. The report is `Invalid` with schema findings, and the rule set is `Skipped`.
- If an invoice is valid in both releases, Raitung applies the 1.09.2 rules and code lists. Rules and codes that
  1.10 adds, changes or removes aren't applied. [Issue #75][issue75] tracks validation with the 1.10 release.

### What is tested, and what isn't

**Synthetic fixtures.** The [fixtures][fx110-fixtures] cover all five profiles. For each profile, one fixture is
valid in both releases and one omits the header delivery group. Five more EXTENDED fixtures cover price variations,
a negative unit price, amounts that include VAT, the effective net price and a `GROUP` line without a settlement
group. [Tests][fx110-tests]

Each fixture is valid against the 1.10 schema and Schematron of its profile, taken from `schema/ZF_260` and
`schematron/ZF_260` in [Mustang-CLI 2.27.0][mustang227]
(JAR SHA-256 `731ec37f62048202ca28b0d05c4e66ec96363acd547ae0c39fec1d979a83bb70`). These files match the schemas,
rules and code lists in the official package, apart from line endings and file names. Raitung's own Schematron
engine runs the rules. To repeat the check from a checkout:

```sh
just fetch-test-inputs
dotnet run --project tests/Raitung.Documents.Tests -- -class Raitung.Documents.Tests.FacturX110Tests
```

**Official examples.** The ZUGFeRD 2.6 package holds 65 example invoices, each as an XML file and as a hybrid PDF:
61 in the five Factur-X profiles and 4 XRechnung invoices. [Recorded result for each file][fx110-examples]

- All 130 files open. The XML embedded in each PDF equals the XML file of the same example, apart from line endings.
- All 61 Factur-X examples are valid with the embedded 1.09.2 rules and with the 1.10 schema and rules. No example
  uses a structure that only 1.10 allows, so the synthetic fixtures are the only test of those structures.
- The model keeps the value of every element of the MINIMUM, BASIC WL, BASIC, EN 16931 and XRechnung examples.
- Of the 28 EXTENDED examples, the model reads 26. Reading and then writing them loses between 1 and 68 elements
  for each example, because the model has no members for most EXTENDED terms. Two examples with `GROUP` lines
  can't be read.

**French examples.** The FNFE-MPE package "5. FACTUR-X 1.10 - FR Examples all Profiles" holds 102 example
invoices, each as a commented XML file and as a hybrid PDF: 19 in each of the MINIMUM, BASIC WL, BASIC and
EN 16931 profiles and 26 in EXTENDED. [Recorded result for each file][fx110-fr-examples]

- All 204 files open. The XML embedded in each PDF equals the XML file of the same example, apart from line endings.
- All 102 examples are valid with the embedded 1.09.2 rules and with the 1.10 schema and rules. No example uses a
  structure that only 1.10 allows.
- The model keeps the value of every element of the MINIMUM, BASIC WL, BASIC and EN 16931 examples.
- Of the 26 EXTENDED examples, the model reads 21. Twelve keep every element value; reading and then writing the
  other nine loses between 1 and 16. Five examples with sub-lines can't be read: three have a line without a VAT
  category (BG-30), and two have a line whose `ApplicableTradeTax` holds no category code.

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

Not tested yet:

- The verdicts of the Mustang 2.27.0 reference validator for the fixtures and the examples.
- An invalid 1.10 invoice. Neither package has negative examples.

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
[issue75]: https://github.com/dariuszparys/raitung/issues/75
[mustang227]: https://github.com/ZUGFeRD/mustangproject/releases/tag/core-2.27.0
[fx110-fixtures]: ../tests/Raitung.Documents.Tests/Fixtures/factur-x-1.10
[fx110-tests]: ../tests/Raitung.Documents.Tests/FacturX110Tests.cs
[ferd-download]: https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-english
[fx110-examples]: ../tests/Raitung.Documents.Tests/Expected/factur-x-1.10-examples.tsv
[fx110-manifest]: ../eng/factur-x-1.10-examples.sha256
[fnfe-download]: https://www.fnfe-mpe.org/factur-x/
[fx110-fr-examples]: ../tests/Raitung.Documents.Tests/Expected/factur-x-1.10-fr-examples.tsv
[fx110-fr-manifest]: ../eng/factur-x-1.10-fr-examples.sha256
