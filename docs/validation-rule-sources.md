# Validation rule sources

## Files embedded in the NuGet packages

The [stable releases in the compatibility table](standards-compatibility.md) embed the same resources, and 1.7.0 adds the two Factur-X 1.10 rows. The archive checksums identify the upstream downloads from which the files were taken.

| Standard | Package contents | Upstream source, SHA-256 and licence |
| --- | --- | --- |
| Factur-X 1.09.2 / ZUGFeRD 2.5 | `Raitung.Validation` embeds `FACTUR-X_<profile>.sch` and the matching `FACTUR-X_<profile>_codedb.xml` for MINIMUM, BASIC-WL, BASIC, EN16931 and EXTENDED. | `schematron/ZF_250/` in [Mustang-CLI 2.26.0][mustang]. [JAR SHA-256 and Apache-2.0 notice][ferd-rules]. |
| Factur-X profile schemas | `Raitung` embeds the CII XSDs for the same five profiles. | [Mustang commit for EN16931][mustang-en] and `schema/ZF_250/` in [Mustang-CLI 2.26.0][mustang] for the other four. [Sources, JAR SHA-256 and Apache-2.0 notice][ferd-schemas]. |
| Factur-X 1.10 / ZUGFeRD 2.6 | `Raitung.Validation` embeds `FACTUR-X_<profile>.sch` and the matching `FACTUR-X_<profile>_codedb.xml` for the same five profiles. The files declare version 1.10.0. | `schematron/ZF_260/` in [Mustang-CLI 2.27.0][mustang227], JAR SHA-256 `731ec37f62048202ca28b0d05c4e66ec96363acd547ae0c39fec1d979a83bb70`. [Apache-2.0 notice][notices]. |
| Factur-X 1.10 profile schemas | `Raitung` embeds the CII D25A-1 XSDs for the same five profiles. | `schema/ZF_260/` in the same JAR. [Apache-2.0 notice][notices]. |
| XRechnung 3.0.2 | `Raitung.Validation` embeds `common.sch`, `cii/XRechnung-CII-validation.sch` and `ubl/XRechnung-UBL-validation.sch`. The caller supplies the CEN layer below. | `schematron/` in [KoSIT XRechnung Schematron 2.6.0][xr]. [ZIP SHA-256 and Apache-2.0 notice][xr-notice]. |
| CII D16B and UBL 2.1 schemas | `Raitung` embeds the UN/CEFACT D16B XSDs. `Raitung.Validation` embeds the UBL Invoice and CreditNote XSDs and their common schema modules. | [KoSIT configuration 2026-08-31][config], directories `resources/cii/16b/xsd` and `resources/ubl/2.1/xsd`. [ZIP SHA-256 and UN/CEFACT, OASIS and component notices][schema-notices]. |

Each package holds both Factur-X releases, and [the caller selects one](validation.md#select-the-factur-x-release).
The 1.10 files are copied byte for byte from the JAR. `just fetch-test-inputs` downloads the JAR, checks its
SHA-256 and unpacks the files, and a test compares the embedded files with them. FeRD and FNFE-MPE publish the
same schemas, rules and code lists in the ZUGFeRD 2.6 package, which needs a registration to download; apart from
line endings and file names, the files match.

## Files supplied by the caller

**CEN EN 16931 for XRechnung and the KoSIT EN 16931 scenarios.** Use `en16931-cii-1.3.16.zip` or `en16931-ubl-1.3.16.zip` for the syntax being checked. Raitung reads `schematron/preprocessed/EN16931-CII-validation-preprocessed.sch` or its `UBL` counterpart. From a repository checkout, `just fetch-cen-rules` verifies and unpacks both archives. [CEN 1.3.16 downloads][cen] · [Archive SHA-256][cen-zips] · [Schematron SHA-256][cen-files] · [EUPL-1.2 licence][eupl].

**Peppol BIS Billing.** Supply both files from the same OpenPeppol commit to run both validation layers. Raitung first supported the 3.0.22 pair in 1.2.0. Version 1.4.0 adds the 3.1.0 pair with explicit release selection. From 2.0.0, the loader uses 3.1.0 when no release is selected. From this checkout, `just fetch-peppol-rules 3.1.0` or `just fetch-peppol-rules 3.0.22` verifies the selected pair against the hashes below. [Verdict comparison](standards-compatibility.md#what-changes-with-peppol-bis-billing-310).

| BIS Billing release | File at the upstream commit | SHA-256 |
| --- | --- | --- |
| 3.0.22 | [CEN-EN16931-UBL.sch][old-cen] (CEN 1.3.16) | `268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3` |
| 3.0.22 | [PEPPOL-EN16931-UBL.sch][old-peppol] | `f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148` |
| 3.1.0 | [CEN-EN16931-UBL.sch][new-cen] (OpenPeppol's CEN 1.3.17 layer) | `a292cf3f33688432e37aa66da1d03aaacb4eaecbdd8ad6040f30e6310d4634d5` |
| 3.1.0 | [PEPPOL-EN16931-UBL.sch][new-peppol] | `6436303f7a2c1a4bf5eddd5c89fb0c60e2d563cd725f2ab12b2fd5ad98680ad6` |

Both `CEN-EN16931-UBL.sch` headers declare EUPL-1.2. For **`PEPPOL-EN16931-UBL.sch`**, both headers record CEN's permission to reproduce business terms. The licence for redistributing this Schematron file still needs confirmation from OpenPeppol. [3.0.22 notice][old-peppol] · [3.1.0 notice][new-peppol].

[mustang]: https://github.com/ZUGFeRD/mustangproject/releases/tag/core-2.26.0
[mustang227]: https://github.com/ZUGFeRD/mustangproject/releases/tag/core-2.27.0
[notices]: ../THIRD-PARTY-NOTICES
[mustang-en]: https://github.com/ZUGFeRD/mustangproject/tree/56dc21c9c62fbb0c2bf035116b33a1caa1155290/validator/src/main/resources/schema/ZF_250/EN16931
[ferd-rules]: https://github.com/dariuszparys/raitung/blob/v1.3.0/THIRD-PARTY-NOTICES#L101-L111
[ferd-schemas]: https://github.com/dariuszparys/raitung/blob/v1.3.0/THIRD-PARTY-NOTICES#L5-L26
[xr]: https://github.com/itplr-kosit/xrechnung-schematron/releases/tag/v2.6.0
[xr-notice]: https://github.com/dariuszparys/raitung/blob/v1.3.0/THIRD-PARTY-NOTICES#L114-L125
[config]: https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31
[schema-notices]: https://github.com/dariuszparys/raitung/blob/v1.3.0/THIRD-PARTY-NOTICES#L29-L59
[cen]: https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-1.3.16
[cen-zips]: https://github.com/dariuszparys/raitung/blob/v1.3.0/eng/fetch-cen-rules.sh#L16-L18
[cen-files]: https://github.com/dariuszparys/raitung/blob/v1.3.0/src/Raitung.Validation/CenRules.cs#L24-L29
[eupl]: https://github.com/ConnectingEurope/eInvoicing-EN16931/blob/validation-1.3.16/LICENSE.txt
[old-cen]: https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/38d693d71d28d813781323a6ca97324edcc4d239/rules/sch/CEN-EN16931-UBL.sch
[old-peppol]: https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/38d693d71d28d813781323a6ca97324edcc4d239/rules/sch/PEPPOL-EN16931-UBL.sch
[new-cen]: https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/35f81dfd97a01043af84e4c546686fd6ff824877/rules/sch/CEN-EN16931-UBL.sch
[new-peppol]: https://github.com/OpenPEPPOL/peppol-bis-invoice-3/blob/35f81dfd97a01043af84e4c546686fd6ff824877/rules/sch/PEPPOL-EN16931-UBL.sch
