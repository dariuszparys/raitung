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
