# Raitung 1.5.1 PDF qualification

## Changes for existing callers

`Raitung.Pdf` and `Raitung.Pdf.Rendering` both pin [Blattkern 0.6.2](https://www.nuget.org/packages/Blattkern/0.6.2)
to `[0.6.2]`. If you reference Blattkern directly, use the same version. The public API and
the meanings of the existing problem kinds are unchanged.

- **Searchable scans.** `HybridPdf.Check` and `HybridPdf.CreateWithReport` accept unembedded fonts
  used exclusively for invisible text (`3 Tr`). They skip the resolver for those fonts and preserve
  the searchable text. `CheckConsistency` still compares only visible text. Painting or clipping
  with the same font on any page still requires embedding. This includes text in a tiling
  pattern, which starts in fill mode even after `3 Tr`. A repair or refusal identifies the first such page.
- **Signature status.** A widget on a page but missing from the form's field tree makes the
  signature state ambiguous. Pre-flight and creation report `DigitallySigned`, even with repairs
  enabled. A correctly registered empty signature field alone remains acceptable.
- **Actions.** Pre-flight follows `/Next` and reports `ForbiddenAction` for chained JavaScript
  or Launch actions. Opting into `PdfRepairs.Actions` can remove the whole opening or annotation
  action, including permitted navigation in that chain. References still used elsewhere survive.
- **Malformed streams.** If a page or invoice stream requests a preset zlib dictionary,
  pre-flight on the page or extraction of the invoice reports `Unreadable`. Callers can handle
  the usual `HybridPdfException.Problems` on creation or extraction.
- **Output bytes.** `InvoicePdfRenderer.Render` embeds a shared subset of Lato across pages and
  uses lossless Flate compression where it saves space. Expect different PDF hashes from 1.5.0.
  Fixed inputs still produce identical bytes within a version. When you supply a finished carrier,
  the incremental update still preserves every original byte. Opt-in font repair still embeds
  the full program you supply.

## Complete hybrid invoices

The [packed consumer](../eng/renderer-consumer/Program.cs) rendered the same
[four examples](../tests/Raitung.Pdf.Rendering.Tests/RendererFixtures.cs) with published
Raitung 1.5.0 and locally packed 1.5.1. Each process used one Blattkern version for both
page creation and CII attachment, 0.5.1 and 0.6.2 respectively. Sizes include the XML,
metadata and output intent.

| Document | Pages | 1.5.0 bytes | 1.5.1 bytes | Reduction | Unchanged CII bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| German invoice, 1 line | 1 | 675,057 | 27,246 | 95.96% | 4,858 |
| German invoice, 48 lines | 2 | 754,541 | 84,964 | 88.74% | 60,084 |
| English credit note, 1 line | 1 | 674,329 | 26,942 | 96.00% | 4,576 |
| English credit note, 36 lines | 4 | 766,421 | 80,085 | 89.55% | 51,967 |

For the one-page invoice, the 656,568-byte full font became a 20,388-byte subset stored in
13,512 bytes. The page content shrank from 5,734 to 1,469 bytes. The Unicode map also
compressed. The XML stayed uncompressed, so it accounts for most of the longer documents.

On macOS arm64 with .NET SDK 10.0.403, fresh JIT and Native AOT runs of the candidate produced
identical PDFs. Each consumer recovered the exact CII and passed validation and consistency
checks. Poppler 26.07.0 found identical CII, extracted text, word positions and 144 dpi RGB
pixels across releases on all eight pages. All four documents from each release passed
veraPDF 1.30.4 (PDF/A-3b) and Mustang 2.26.0. The regular conformance gate compares all eight
pages with [reviewed 72 dpi rasters](../tests/Raitung.Pdf.Rendering.Tests/Expected/Pages)
from 1.5.0, including both pages of the long German invoice and the short English credit note.

The conformance gate also accepted the two-font OCR scan. Changing only the text mode to
`0 Tr` gave two failed font checks under PDF/A-3 clause 6.2.11.4.1. The chained Launch
probe failed clause 6.5.1 before repair and passed both validators after repair.

In the tiling pattern test, Poppler rendered visible letters even though veraPDF 1.30.4
accepted the unembedded font. The [pre-flight test](../tests/Raitung.Pdf.Tests/FontEmbeddingTests.cs)
requires `FontNotEmbedded` before repair. The gate checks that Poppler stops substituting the font
after repair and that the 144 dpi grayscale pixels stay identical.

## Reproduce the comparison

Run from the repository root with .NET 10, Native AOT build tools, Python, Poppler and Docker.
Start with empty package directories. The two consumer runs use separate temporary restore
directories. Pointing `NUGET_PACKAGES` at a nonexistent directory keeps the usual local
dependency cache out of the list of feeds, so Blattkern comes from nuget.org.

```bash
set -eu
just pack
mkdir -p artifacts/packages-1.5.0
for id in Raitung Raitung.Pdf Raitung.Pdf.Rendering Raitung.Validation Raitung.Validation.Pdf Raitung.Schematron Raitung.Ubl; do
  lower=$(echo "$id" | tr '[:upper:]' '[:lower:]')
  curl -fsSL "https://api.nuget.org/v3-flatcontainer/$lower/1.5.0/$lower.1.5.0.nupkg" \
    -o "artifacts/packages-1.5.0/$id.1.5.0.nupkg"
done
NUGET_PACKAGES="$PWD/artifacts/empty-cache" python3 -I eng/qualify_renderer.py \
  artifacts/packages-1.5.0 artifacts/rendered-1.5.0
NUGET_PACKAGES="$PWD/artifacts/empty-cache" python3 -I eng/qualify_renderer.py \
  artifacts/packages artifacts/rendered-1.5.1 --compare-with artifacts/rendered-1.5.0 --aot
just publish-sample
./eng/conformance-gate.sh artifacts/rendered-1.5.1
```
