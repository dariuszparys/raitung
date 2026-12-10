# Raitung roadmap

## Next release

**Peppol BIS Billing 3.1.0 validation.** Let callers select 3.1.0 for UBL invoices and credit notes
before OpenPeppol makes it mandatory on **22 February 2027**. Callers must also be able to reproduce
a 3.0.22 verdict. Test both releases against Saxon, including an invoice whose external-document URL
produces a warning under 3.0.22 and a fatal finding under 3.1.0. Verify release selection from a
packaged Native AOT application. [Issue #32](https://github.com/dariuszparys/raitung/issues/32) ·
[OpenPeppol release notes](https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/release-notes/#_version_3_1_0)

**Standards compatibility table.** Publish a table alongside the Peppol update showing which
Factur-X, XRechnung and Peppol rule versions each Raitung release supports. Identify the bundled
and caller-supplied files, their upstream sources, checksums and licence notices. Use the existing
reference tests to show which invoice verdicts change when upgrading. [Issue #41](https://github.com/dariuszparys/raitung/issues/41)

## Following priorities

1. **Prepare and check outgoing Peppol invoices.** Provide a helper that sets the specification
   and business process identifiers and a check that reports missing data, such as a buyer's
   electronic address, before writing XML. Include an invoice and a credit note that pass the
   selected Peppol rules using the packaged API. [Current Peppol example](samples/Raitung.Samples.Aot/Program.cs)
2. **Report conversion losses before UBL export.** Let callers check which populated model fields
   will change or disappear when written as UBL. For example, when a CII contact has both a contact
   name and a department, identify the department that UBL will omit. Cover the documented cases
   with round-trip tests. [Known UBL round-trip exceptions](docs/decisions.md#what-ubl-cannot-carry-the-documented-exceptions-of-the-round-trips)

## Backlog

**PDF consistency on partially readable documents.** Investigate whether Blattkern can distinguish
a blank page from one that displays text as vector outlines. Use a two-page hybrid invoice with
readable text on the first page and the invoice number drawn as outlines on the second. The target
is a `NotCheckable` result for that case and an `Inconsistent` result when the number is genuinely
absent from an otherwise readable invoice. [Current check and limitations](README.md#consistency-of-a-hybrid-pdf)
