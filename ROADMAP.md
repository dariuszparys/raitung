# Raitung roadmap

Our goal is to give .NET applications a dependable way to create, receive and validate European
e-invoices offline. Recipients should be able to see exactly what a supplier sent, and senders
should know what will reach the recipient.

## Current focus

**Keep the supplier's data visible and intact.** When an application reads a CII or UBL invoice,
the recipient should learn which information did not reach the invoice model and where it stands in
the original. After an unrelated edit, supported details such as line exemption reasons, delivery
parties and object references should still be there. If a target format cannot carry something,
the sender should know before writing.

## Standards transitions

**Support EN 16931:2026 and XRechnung 4.0 alongside XRechnung 3.0.** Identify how the revised
standard affects CII and UBL, then verify both generations against their respective rules.
Give applications time to migrate while keeping earlier validation results reproducible.

## Longer-term direction

**Help recipients review incoming invoices.** Let accounts teams preview a supplier’s invoice
and share reproducible validation findings while keeping the original XML available.

**Catch problems before sending.** Help senders prepare Peppol invoices and credit notes and
identify missing or inconsistent information before transmission.

**Bring the same checks to the command line.** Teams should be able to inspect a single invoice
or automate offline validation of an entire directory without writing a .NET application.

## Ongoing priorities

- **Keep conversion losses visible.** As CII and UBL evolve, help recipients compare business
  terms, see which details remain only in the original document and recognize gaps in coverage.
- **Keep results reproducible.** Preserve deterministic output and let applications repeat a
  validation check with the same rules they used originally.
- **Keep processing local.** Maintain Native AOT support and let applications work offline
  without relying on external services.

[Milestones](https://github.com/dariuszparys/raitung/milestones) track capabilities and standards
transitions. We choose versions when preparing a release. A milestone can span several releases.

[Standards compatibility](docs/standards-compatibility.md) ·
[Versioning and support](docs/versioning.md) ·
[Release history](https://github.com/dariuszparys/raitung/releases)
