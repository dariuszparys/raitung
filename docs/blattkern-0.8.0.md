# Blattkern 0.8.0 and PDF/A-3b reports

## Changes for existing callers

The development builds of `Raitung.Pdf` and `Raitung.Pdf.Rendering` now require Blattkern
`[0.8.0]`. Use 0.8.0 if your app references Blattkern directly alongside these builds.
Existing Raitung calls continue to work. The published Raitung 1.5.2 packages still
require `[0.6.4]`.

[Blattkern 0.8.0](https://github.com/dariuszparys/blattkern/releases/tag/v0.8.0) can generate
standard XMP for a new report with an associated data file. An app using that API alongside
the [previous development packages](https://github.com/dariuszparys/raitung/tree/7b5f548dcac1749d476f7f587a2f8ebdbda2bd02)
received NuGet warning `NU1608` for both exact 0.7.0 pins. The same consumer now restores
with warnings treated as errors.

The [invoice writer](../src/Raitung.Pdf/Internal/WriterAdapter.cs) still supplies
`ReplacementXmp`. Factur-X needs its own extension schema and invoice properties. Blattkern's
standard generator refuses a carrier that already has catalog XMP or document information.
Raitung merges existing XMP or builds the invoice packet from the document information.

## Compatibility checks

Both sets of packages could read the [report fixture](../tests/Raitung.Pdf.Tests/Carriers/CarrierFactory.cs)
that Blattkern 0.8.0 generated with `activity.xml` attached as data.
Before embedding, `InvoiceReader.Open` reported `MissingInvoice`. After embedding, it
selected `factur-x.xml` and returned the exact CII bytes. The report retained its title,
author, creation date and associated source XML. The source XML stayed separate from the
invoice's supporting documents.

With the same inputs and timestamp, the 0.7.0 and 0.8.0 builds produced byte-identical
hybrids under the JIT and Native AOT. Both test cases passed veraPDF 1.30.4 and Mustang
2.26.0, including Mustang's separate PDF and XML checks. `CheckConsistencyWithXmp` returned
`Consistent` for a page showing the invoice values and `Inconsistent` for a page showing
only the work log.

The [upgrade checks](versioning.md#pdf-engine-upgrades) and `just qualify-documents`
covered 641 inputs. All 104 public hybrids retained the same selected XML, validation
findings and consistency results. As [with 0.7.0](blattkern-0.7.0.md), 91 were consistent,
3 inconsistent and 10 not checkable. The four renderer outputs had identical embedded
CII, text positions and pixels at 144 dpi across all eight pages.

## Remaining limit on visible text

Three of the ten files have unreadable invoice models. Each of the other seven draws
five contact icons with malformed Unicode mappings in a Symbola font. Blattkern 0.8.0
returns no glyphs for the affected page. Both `CheckConsistency` and
`CheckConsistencyWithXmp` report `NotCheckable` with `PageNotReadable`.
[Blattkern #94](https://github.com/dariuszparys/blattkern/issues/94) tracks exposing
the readable text and gaps. [Raitung #127](https://github.com/dariuszparys/raitung/issues/127)
tracks how to use that evidence without guessing missing characters.
