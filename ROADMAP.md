# Raitung roadmap

## 1.6.0 — Incoming invoice processing

An invoice inbox should be able to open XML and hybrid PDFs through one API. The
[1.6.0 milestone](https://github.com/dariuszparys/raitung/milestone/1) separates opening the document
from reading the `Invoice` model. If a required field is missing, the application can still send the
original XML to the validator and show the sender what needs correcting.

1. [Select the same PDF attachment for every check (#63)](https://github.com/dariuszparys/raitung/issues/63).
   Let callers opt into XMP selection for validation and visible-text comparison. Report competing
   filenames when the choice is ambiguous. Existing calls keep their filename priority.
2. [Detect the format from the contents (#64)](https://github.com/dariuszparys/raitung/issues/64).
   Identify PDF or XML input and distinguish CII, UBL Invoice and UBL CreditNote by the XML root
   and namespace. Report the specification identifier (BT-24) when available.
3. [Introduce the optional `Raitung.Documents` package (#65)](https://github.com/dariuszparys/raitung/issues/65).
   Combine detection and attachment selection for byte arrays and streams. Preserve the XML byte
   for byte and let the caller read the model on demand.
4. [Verify the packaged reader (#66)](https://github.com/dariuszparys/raitung/issues/66).
   Compare the results with the existing readers and extractor across the test corpora, then
   exercise the NuGet package in an offline Native AOT application.

## Proposed follow-up releases

- **1.7.0 — Validation diagnostics.** Help applications point to the field that needs correcting.
  Start with totals and VAT. Add the business term, model property, expected and actual amounts
  where known, and explanations in German and English. Preserve the original findings and verdict.
- **1.8.0 — Command-line tools.** Use the same reader and diagnostics to inspect, extract and
  validate invoices, compare PDF text with XML and manage external rule files. Support batch
  processing with JSON output and documented exit codes.

## Other priorities

1. **Prepare and check outgoing Peppol invoices.** Provide a helper that sets the specification
   and business process identifiers and a check that reports missing data, such as a buyer's
   electronic address, before writing XML. Include an invoice and a credit note that pass the
   selected Peppol rules using the packaged API. [Current Peppol example](samples/Raitung.Samples.Aot/Program.cs)
2. **Report conversion losses before UBL export.** Let callers check which populated model fields
   will change or disappear when written as UBL. For example, when a CII contact has both a contact
   name and a department, identify the department that UBL will omit. Cover the documented cases
   with round-trip tests. [Known UBL round-trip exceptions](docs/decisions.md#what-ubl-cannot-carry-the-documented-exceptions-of-the-round-trips)

## XRechnung 4.0

Compare the published preview with Raitung's invoice model and record which CII and UBL mappings
need to change. Start with repeatable buyer references and the new early payment discount group.
KoSIT expects the final bundle in spring 2027. Once it publishes the rules and validator
configuration, implement 4.0 alongside 3.0 and verify both versions against the KoSIT validator
before releasing 4.0 support. [Implementation issue](https://github.com/dariuszparys/raitung/issues/49) ·
[KoSIT preview and bundle status](https://xeinkauf.de/xrechnung/version-4/)

## Backlog

**PDF consistency on partially readable documents.** Investigate whether Blattkern can distinguish
a blank page from one that displays text as vector outlines. Use a two-page hybrid invoice with
readable text on the first page and the invoice number drawn as outlines on the second. The target
is a `NotCheckable` result for that case and an `Inconsistent` result when the number is genuinely
absent from an otherwise readable invoice. [Current check and limitations](README.md#consistency-of-a-hybrid-pdf)

## Released

**[1.5.0](https://github.com/dariuszparys/raitung/releases/tag/v1.5.0) — Hybrid PDFs.** Callers can
[raise the parser limit for a large carrier](https://github.com/dariuszparys/raitung/issues/46)
during preflight and writing, opt into carrier repairs, supply missing TrueType fonts and
[use XMP to select an invoice during extraction](https://github.com/dariuszparys/raitung/issues/51).

**1.4.0 — Peppol BIS Billing 3.1.0 validation.** Callers can select 3.1.0 for UBL invoices and credit notes
or reproduce a 3.0.22 verdict. OpenPeppol makes 3.1.0 mandatory on **22 February 2027**.
[Standards compatibility and example verdicts](docs/standards-compatibility.md) ·
[Implementation and tests](https://github.com/dariuszparys/raitung/pull/44) ·
[OpenPeppol release notes](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/#_version_3_1_0)
