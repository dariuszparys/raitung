# Raitung roadmap

Our goal is to give .NET applications a dependable way to create, receive and validate European
e-invoices offline. Recipients should be able to see exactly what a supplier sent, and senders
should know what will reach the recipient.

## Current focus

**Make incoming invoices as easy to handle as outgoing ones.** An application should be able to
open CII and UBL documents and hybrid PDFs through one workflow. Even if a required field is
missing, an accounts team should still be able to inspect supporting documents, validate the
original XML and tell the supplier what needs correcting.

## Next

**Help people resolve discrepancies.** When a VAT total looks wrong, a recipient should be able
to see the amounts the supplier entered, understand which calculation failed and share enough
information for the supplier to reproduce the result.

**Catch problems before sending.** Help senders prepare invoices for Peppol and warn them when
exporting to another format would change or omit information.

## Longer-term direction

**Bring the same checks to the command line.** Teams should be able to inspect a single invoice
or automate offline validation of an entire directory without writing a .NET application.

## Ongoing priorities

- **Keep standards upgrades predictable.** For ZUGFeRD 2.6 and Factur-X 1.10, prioritize receiving
  invoices before expanding what senders can generate. As EN 16931 evolves, aim to support
  XRechnung 4.0 alongside 3.0 so applications can migrate at their own pace.
- **Keep results reproducible.** Preserve deterministic output and let applications repeat a
  validation check with the same rules they used originally.
- **Keep processing local.** Maintain Native AOT support and let applications work offline
  without relying on external services.

[Planned releases](https://github.com/dariuszparys/raitung/milestones) ·
[Standards compatibility](docs/standards-compatibility.md) ·
[Versioning and support](docs/versioning.md) ·
[Release history](https://github.com/dariuszparys/raitung/releases)
