# Raitung roadmap

## Raitung 1.4.0

**Peppol BIS Billing 3.1.0 validation.** Callers can select 3.1.0 for UBL invoices and credit notes
or reproduce a 3.0.22 verdict. OpenPeppol makes 3.1.0 mandatory on **22 February 2027**.
[Standards compatibility and example verdicts](docs/standards-compatibility.md) ·
[Implementation and tests](https://github.com/dariuszparys/raitung/pull/44) ·
[OpenPeppol release notes](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/#_version_3_1_0)

## Next priorities

1. **Prepare and check outgoing Peppol invoices.** Provide a helper that sets the specification
   and business process identifiers and a check that reports missing data, such as a buyer's
   electronic address, before writing XML. Include an invoice and a credit note that pass the
   selected Peppol rules using the packaged API. [Current Peppol example](samples/Raitung.Samples.Aot/Program.cs)
2. **Report conversion losses before UBL export.** Let callers check which populated model fields
   will change or disappear when written as UBL. For example, when a CII contact has both a contact
   name and a department, identify the department that UBL will omit. Cover the documented cases
   with round-trip tests. [Known UBL round-trip exceptions](docs/decisions.md#what-ubl-cannot-carry-the-documented-exceptions-of-the-round-trips)
3. **Support large carrier PDFs.** Let callers raise the parser limit for an individual PDF when
   creating a hybrid invoice. Apply that limit to both preflight and writing. Verify that the
   reported carrier fails at the default limit and succeeds with a higher one, and that its
   invoice XML can be extracted byte for byte. [Large carrier report and test case](https://github.com/dariuszparys/raitung/issues/46)

## XRechnung 4.0

Compare the published preview with Raitung's invoice model and record which CII and UBL mappings
need to change. Start with repeatable buyer references and the new early payment discount group.
KoSIT expects the final bundle in spring 2027. Once it publishes the rules and validator
configuration, implement 4.0 alongside 3.0 and verify both versions against the KoSIT validator
before releasing 4.0 support. [Implementation issue](https://github.com/dariuszparys/raitung/issues/49) ·
[KoSIT preview and bundle status](https://xeinkauf.de/xrechnung/version-4/)

## Backlog

**Identify the invoice when a PDF contains several candidates.** Let callers ask which attachment
the PDF names as its invoice. When several distinct attachments have recognized invoice filenames,
use the XMP `DocumentFileName` if it identifies exactly one of them. Otherwise report the competing
filenames. Cover a PDF containing both `factur-x.xml` and `ZUGFeRD-invoice.xml`, with and without
a matching XMP entry. [Example from Mustang](https://github.com/AlexZeitler/zugpferd/issues/37)

**PDF consistency on partially readable documents.** Investigate whether Blattkern can distinguish
a blank page from one that displays text as vector outlines. Use a two-page hybrid invoice with
readable text on the first page and the invoice number drawn as outlines on the second. The target
is a `NotCheckable` result for that case and an `Inconsistent` result when the number is genuinely
absent from an otherwise readable invoice. [Current check and limitations](README.md#consistency-of-a-hybrid-pdf)
