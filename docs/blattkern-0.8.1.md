# Blattkern 0.8.1 and incomplete page text

## Changes for existing callers

The development builds of `Raitung.Pdf` and `Raitung.Pdf.Rendering` both require Blattkern
`[0.8.1]`. Align any direct reference with that exact version. Published Raitung 1.5.2
uses `[0.6.4]`.

`HybridPdf.CheckConsistency` and `CheckConsistencyWithXmp` can now compare the readable
parts of a page whose font maps some glyphs to unpaired UTF-16 surrogates. The first
API still selects by filename. The second still uses XMP to resolve competing files.
The change concerns visible text only. XML validation remains a separate check.

- Read `PdfConsistencyReport.UnresolvedGlyphPages` for the 1-based page numbers, or
  `Notices` for a message. Even a `Consistent` report can have gaps.
- Handle the new `PdfConsistencyOutcome.Unresolved` and finding ID
  `PDF-<term>-UNRESOLVED`. A gap may hide a value that the reader could not confirm.
  This applies to information fields too. Only warning-tier fields affect the verdict.
- A comparison that ran keeps its `Checks` even if gaps prevent a verdict. A different,
  fully readable IBAN or seller VAT identifier still produces a `Mismatch` with its value
  and page. The expected value might also be present. In that case the overall status is
  `NotCheckable`, as it is for any unconfirmed warning-tier field with incomplete text.

## What counts as evidence

On [0.7.0](blattkern-0.7.0.md) and [0.8.0](blattkern-0.8.0.md), a single malformed
destination could cost the entire page. The [0.8.1 reader](https://github.com/dariuszparys/blattkern/releases/tag/v0.8.1)
preserves each glyph's position and advance when called with `allowInvalidToUnicodeText: true`.
Raitung opts in only when reading page text. Structural errors still give
`NotCheckable / PageNotReadable`.

The [page reader](../src/Raitung.Pdf/Internal/PageTextReader.cs) uses each glyph's
`HasUnicodeMapping` after applying the visibility rules. Invisible glyphs and deliberate
empty mappings do not signal gaps. A visible unresolved glyph counts against the
existing readability threshold and stays in the text as a barrier. A match cannot
cross it or use it to establish a boundary. A complete occurrence elsewhere, even
on another page, can establish the value.

An unresolved glyph can represent more than one character. The reader cannot infer
its content from the font name, apparent position or surrounding digits. When a
warning-tier value remains unconfirmed, the result is `NotCheckable / UnreliableText`
unless an earlier check takes precedence. The minimum of 20 visible letters, the
10% limit on unreliable letters and the rules for scans still apply. Text drawn as
outlines remains a [separate limitation](https://github.com/dariuszparys/raitung/issues/85).

## Public hybrid results

Both selection paths previously returned `NotCheckable / PageNotReadable` for the
seven files below. Each draws five contact icons on page 1 using the same Symbola
subset. [Three malformed mappings](https://github.com/dariuszparys/blattkern/issues/94)
are used five times to draw three telephone receivers, a globe and a mobile phone.
The reader reports all five gaps in the page evidence. Raitung reports page 1 once.
All compared fields, including every applicable warning, have complete matches
outside those gaps. No verdict depends on identifying an icon.

| File | Both consistency checks | Warning terms found | All fields found | XML validation |
| --- | --- | --- | ---: | --- |
| `Avoir_FR_type381_BASIC.pdf` | Consistent | BT-1, BT-31, BT-112 | 8/8 | NotCheckable (NoScenario) |
| `Facture_DOM_BASICWL.pdf` | Consistent | BT-1, BT-31, BT-84, BT-112 | 10/10 | Invalid |
| `Facture_DOM_MINIMUM.pdf` | Consistent | BT-1, BT-31, BT-112 | 8/8 | Invalid |
| `Facture_FR_BASICWL.pdf` | Consistent | BT-1, BT-31, BT-84, BT-112 | 10/10 | Invalid |
| `Facture_FR_MINIMUM.pdf` | Consistent | BT-1, BT-31, BT-112 | 8/8 | Invalid |
| `Facture_UE_BASICWL.pdf` | Consistent | BT-1, BT-31, BT-84, BT-112 | 10/10 | Invalid |
| `Facture_UE_MINIMUM.pdf` | Consistent | BT-1, BT-31, BT-112 | 8/8 | Invalid |

Across the [104 pinned PDFs](../eng/hybrid-samples.sha256), the totals changed from
91 consistent, 3 inconsistent and 10 not checkable to **98 consistent, 3 inconsistent
and 3 not checkable**. The other 97 retained their verdicts. The remaining three
not-checkable invoices lack a required `ChargeIndicator` in the attached CII.

The packed comparison checked the filename, association, relationship, exact XML
and validation results including findings for every file against the previous pin.
All were unchanged. Both paths selected the associated `factur-x.xml` with relationship
`Data` for the seven files above. The validation column uses the default scenarios
with CEN rules 1.3.16 supplied.

## Repeatable checks

Run `just fetch-test-inputs` and `just test` for the
[synthetic cases](../tests/Raitung.Pdf.Tests/PartialPageEvidenceTests.cs),
[two-attachment checks](../tests/Raitung.Validation.Pdf.Tests/XmpSelectionTests.cs)
and [public samples](../tests/Raitung.Pdf.Tests/HybridSampleCorpusTests.cs).
`eng/out/hybrid-samples.tsv` includes the notices. The
[upgrade checks](versioning.md#pdf-engine-upgrades) and `just qualify-documents`
also exercise the packed consumers, Native AOT, rendering and PDF conformance.
