# Raitung roadmap

The [versioned milestones](https://github.com/dariuszparys/raitung/milestones) show the planned release order.
Work on incoming Factur-X 1.10 invoices and the EN 16931:2026 model can start in parallel with
the 1.6.0 reader. Dates below come from the standards bodies. Raitung release dates are still open.

## Independent PDF releases

Raitung and Blattkern ship independently. The
[Independent PDF releases milestone](https://github.com/dariuszparys/raitung/milestone/9) tracks work
that can proceed without a new invoice format or a coordinated package release.

1. [Make engine upgrades a Raitung decision (#97)](https://github.com/dariuszparys/raitung/issues/97).
   Evaluate a change to the [qualified version](docs/versioning.md#pdf-engine-upgrades) when a
   supported invoice is affected, a security fix applies, a feature needs it or a maintainer requests it.
   [Blattkern handles its own release checks](https://github.com/dariuszparys/blattkern/issues/70).
2. [Separate PDF attachment reading from invoice selection (#98)](https://github.com/dariuszparys/raitung/issues/98).
   Test the selection rules for [#63](https://github.com/dariuszparys/raitung/issues/63) with in-memory
   attachments and verify the same cases through the Blattkern adapter.
3. [Give Raitung its own repair flag mappings (#99)](https://github.com/dariuszparys/raitung/issues/99).
   Keep the permissions callers grant stable when an engine changes.

Keep these contracts internal. Treat page evidence, archival updates and page drawing as
separate capabilities. Consider public providers only when a second engine demonstrates a
concrete need.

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
4. [Limit input sizes and allow cancellation (#73)](https://github.com/dariuszparys/raitung/issues/73).
   Bound the bytes read and the decoded XML size. Let an inbox cancel a stream read, including
   when the stream cannot seek.
5. [Inspect supporting documents (#86)](https://github.com/dariuszparys/raitung/issues/86).
   List BG-24 references and retrieve selected embedded files from the original XML even when
   the full invoice cannot be read. Apply size limits and leave external links untouched.
6. [Verify the packaged reader (#66)](https://github.com/dariuszparys/raitung/issues/66).
   Compare the results with the existing readers and extractor across the test corpora, then
   exercise the NuGet package in an offline Native AOT application.

## 1.7.0 — ZUGFeRD 2.6 and Factur-X 1.10

[FeRD recommends testing incoming invoices first](https://www.ferd-net.de/aktuelles-veranstaltungen/aktuelles/news/zugferd-26-neues-release-bringt-die-e-rechnung-weiter-voran)
for the **4 January 2027** change. The [1.7.0 milestone](https://github.com/dariuszparys/raitung/milestone/3)
covers the move from CII D22B to D25A-1.

1. [Check incoming XML and hybrids by profile (#74)](https://github.com/dariuszparys/raitung/issues/74).
   Show what can be opened, validated and read, including any data the model loses.
2. [Update schemas, code lists and validation rules (#75)](https://github.com/dariuszparys/raitung/issues/75).
   Compare verdicts with Mustang and keep earlier Factur-X results reproducible.
3. [Read and write EXTENDED pricing terms (#76)](https://github.com/dariuszparys/raitung/issues/76),
   including negative unit prices and VAT-inclusive amounts.
4. [Verify hybrid invoices through the packaged API (#77)](https://github.com/dariuszparys/raitung/issues/77).
   Check PDF metadata, embedded XML, visible text and PDF/A conformance.

## Later 1.x releases

| Milestone | What callers can do |
| --- | --- |
| [1.8.0 — Invoice review, diagnostics and evidence](https://github.com/dariuszparys/raitung/milestone/4) | [Preview incoming CII and UBL invoices and credit notes as standalone PDFs using the supplied amounts (#87)](https://github.com/dariuszparys/raitung/issues/87), [locate totals and VAT errors in German or English (#78)](https://github.com/dariuszparys/raitung/issues/78) and [export the original verdict, input hash and rule versions as JSON (#79)](https://github.com/dariuszparys/raitung/issues/79). |
| [1.9.0 — Outgoing Peppol and UBL preflight](https://github.com/dariuszparys/raitung/milestone/5) | [Prepare and check invoices and credit notes for Peppol (#80)](https://github.com/dariuszparys/raitung/issues/80) and [see which fields UBL export would omit or change (#81)](https://github.com/dariuszparys/raitung/issues/81). |
| [1.10.0 — Command-line tools](https://github.com/dariuszparys/raitung/milestone/6) | [Process invoices in batches and compare PDF text with XML (#82)](https://github.com/dariuszparys/raitung/issues/82) and [fetch and verify external rules for offline use (#83)](https://github.com/dariuszparys/raitung/issues/83). |

Peppol BIS Billing 3.1.0 validation is already available. For the **22 February 2027** transition,
[select `PeppolBillingRelease.V310` explicitly](README.md#validate-a-peppol-bis-billing-document).
The overloads without a release argument select 3.0.22. The 1.9.0 helpers concern outgoing documents.

## XRechnung 4.0

The [2.0.0 candidate milestone](https://github.com/dariuszparys/raitung/milestone/7) tracks changes
to the shared EN 16931:2026 model. [Map the CII and UBL changes (#84)](https://github.com/dariuszparys/raitung/issues/84)
in the [preview gap list](https://github.com/dariuszparys/raitung/issues/49/artifacts/1), starting with
repeatable buyer references and early payment discounts. Decide whether the changes require a
major release under the [compatibility policy](docs/versioning.md). Revisit the mappings when
FeRD publishes its next Factur-X release.

[KoSIT reports](https://xeinkauf.de/xrechnung/version-4/) that the syntax bindings are published
and expects the final bundle in spring 2027. [XRechnung 3.0 remains in effect through at least
31 July 2027](https://xeinkauf.de/xrechnung/versionen-und-bundles/). Once the final rules and
validator configuration are available, [support 4.0 alongside 3.0 (#49)](https://github.com/dariuszparys/raitung/issues/49)
and verify both versions against KoSIT.

## Backlog

- [Investigate partially readable PDFs (#85)](https://github.com/dariuszparys/raitung/issues/85).
  Once [Blattkern reports painted vector paths](https://github.com/dariuszparys/blattkern/blob/main/ROADMAP.md#future-page-evidence),
  compare a second page containing an outlined invoice number with blank and decoration-only
  pages. A painted path alone cannot establish that the number is present.
- [Compare revisions by business term (#88)](https://github.com/dariuszparys/raitung/issues/88).
  Revisit how to match repeated lines after [UBL preflight (#81)](https://github.com/dariuszparys/raitung/issues/81)
  establishes field references and [the EN 16931:2026 review (#84)](https://github.com/dariuszparys/raitung/issues/84)
  clarifies which business terms can repeat.

## Released

**[1.5.2](https://github.com/dariuszparys/raitung/releases/tag/v1.5.2) — PDF carrier compatibility.**
Both PDF packages use [Blattkern 0.6.4](docs/blattkern-0.6.4.md). They accept the tested
Spire.PDF and Microsoft Print to PDF offsets and refuse incompatible headers and object
delimiters before an archival update.

**[1.5.1](https://github.com/dariuszparys/raitung/releases/tag/v1.5.1) — PDF reliability.**
[Both PDF packages](https://github.com/dariuszparys/raitung/issues/72) use Blattkern 0.6.2.
Searchable scans can keep unembedded fonts used only for [invisible OCR text](https://github.com/dariuszparys/raitung/issues/90).
[Qualification and rendering comparison](docs/blattkern-0.6.2.md)

**[1.5.0](https://github.com/dariuszparys/raitung/releases/tag/v1.5.0) — Hybrid PDFs.** Callers can
[raise the parser limit for a large carrier](https://github.com/dariuszparys/raitung/issues/46)
during preflight and writing, opt into carrier repairs, supply missing TrueType fonts and
[use XMP to select an invoice during extraction](https://github.com/dariuszparys/raitung/issues/51).

**1.4.0 — Peppol BIS Billing 3.1.0 validation.** Callers can select 3.1.0 for UBL invoices and credit notes
or reproduce a 3.0.22 verdict. OpenPeppol makes 3.1.0 mandatory on **22 February 2027**.
[Standards compatibility and example verdicts](docs/standards-compatibility.md) ·
[Implementation and tests](https://github.com/dariuszparys/raitung/pull/44) ·
[OpenPeppol release notes](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/#_version_3_1_0)
