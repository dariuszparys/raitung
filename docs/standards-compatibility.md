# Standards compatibility by Raitung release

The columns group stable `Raitung.Validation` releases that run the same validation scenarios and rule versions.
Peppol BIS Billing **3.0.22** is available from Raitung **1.2.0**. Support for **3.1.0** is tracked in
[issue #32](https://github.com/dariuszparys/raitung/issues/32) and has yet to ship in a stable release.

| Validation scenario | Document syntax | [1.0.0](https://github.com/dariuszparys/raitung/releases/tag/v1.0.0) and [1.1.0](https://github.com/dariuszparys/raitung/releases/tag/v1.1.0) | [1.2.0](https://github.com/dariuszparys/raitung/releases/tag/v1.2.0) and [1.3.0](https://github.com/dariuszparys/raitung/releases/tag/v1.3.0) |
| --- | --- | --- | --- |
| Factur-X / ZUGFeRD (MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED) | CII D22B | Factur-X 1.09.2 / ZUGFeRD 2.5 | Factur-X 1.09.2 / ZUGFeRD 2.5 |
| EN 16931 | CII D16B (KoSIT), UBL 2.1 Invoice and CreditNote | CEN 1.3.16 | CEN 1.3.16 |
| XRechnung 3.0.2, including CVD | CII D16B, UBL 2.1 Invoice and CreditNote | CEN 1.3.16 + XRechnung 2.6.0 | CEN 1.3.16 + XRechnung 2.6.0 |
| XRechnung 3.0.2 Extension | CII D16B, UBL 2.1 Invoice | CEN 1.3.16 + XRechnung 2.6.0 | CEN 1.3.16 + XRechnung 2.6.0 |
| Peppol BIS Billing (opt-in) | UBL 2.1 Invoice and CreditNote | Unavailable | OpenPeppol 3.0.22 with its CEN 1.3.16 layer |

For CII with specification identifier `urn:cen.eu:en16931:2017`, the default validator selects the Factur-X
EN 16931 profile. Select `ValidationScenarios.KoSit` to run the CEN rules for that identifier. The XRechnung
scenarios apply the severity overrides from KoSIT's 2026-08-31 configuration.
[Scenario definitions](https://github.com/dariuszparys/raitung/blob/v1.3.0/src/Raitung.Validation/ValidationScenario.cs)

For each scenario, see which files the NuGet packages embed, which to supply, and how to verify the downloads in
[Validation rule sources](validation-rule-sources.md).

## What changes with Peppol BIS Billing 3.1.0?

When both the seller and buyer are in Germany, rule `DE-R-T02` checks the URL of an external supporting document
(BT-124). To compare releases, start with the [German UBL test invoice](https://github.com/dariuszparys/raitung/blob/v1.3.0/tests/oracle/corpora/peppol-billing/01-invoice.xml)
and insert this reference immediately before `cac:AccountingSupplierParty`. The relative URL `support.pdf` has no scheme.

```xml
  <cac:AdditionalDocumentReference>
    <cbc:ID>SUPPORT-1</cbc:ID>
    <cac:Attachment>
      <cac:ExternalReference><cbc:URI>support.pdf</cbc:URI></cac:ExternalReference>
    </cac:Attachment>
  </cac:AdditionalDocumentReference>
```

The modified invoice passes the UBL 2.1 schema. For the case requested in [issue #32](https://github.com/dariuszparys/raitung/issues/32),
we ran the same XML through SaxonC-HE 12.8 with both rule pairs. Each Schematron file was compiled separately
with the [oracle's ISO Schematron compiler and settings](https://github.com/dariuszparys/raitung/blob/v1.3.0/eng/oracle/refresh.py#L180-L200).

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

Save the modified invoice as `de-url.xml` in the project directory and replace `Program.cs` with the following code.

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
