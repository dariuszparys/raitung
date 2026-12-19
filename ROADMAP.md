# Raitung roadmap

Our goal is to give .NET applications a dependable way to create, receive and validate European
e-invoices offline. Recipients should be able to see exactly what a supplier sent, and senders
should know what will reach the recipient.

## Current focus

**Preserve information when converting invoices.** A valid invoice can still lose information
when an application reads it or converts it between CII and UBL. Show which details remain
only in the original document and which would change, disappear or be rounded on export.
Let recipients compare business terms across formats, including an invoice and its correction.

## Next

**Reconcile invoice totals with the amount charged.** A shop should be able to calculate an
invoice from prices that include VAT and see how discounts, charges and rounding affect the
VAT breakdown and amount due. If the result differs from the checkout total, show where the
difference arose and explain it in German or English so the sender can decide how to resolve it.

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

- **Keep results reproducible.** Preserve deterministic output and let applications repeat a
  validation check with the same rules they used originally.
- **Keep processing local.** Maintain Native AOT support and let applications work offline
  without relying on external services.

[Milestones](https://github.com/dariuszparys/raitung/milestones) track capabilities and standards
transitions. We choose versions when preparing a release. A milestone can span several releases.

[Standards compatibility](docs/standards-compatibility.md) ·
[Versioning and support](docs/versioning.md) ·
[Release history](https://github.com/dariuszparys/raitung/releases)
