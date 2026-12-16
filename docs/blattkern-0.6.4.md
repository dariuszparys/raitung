# Raitung 1.5.2 PDF qualification

`Raitung.Pdf` and `Raitung.Pdf.Rendering` both require Blattkern `[0.6.4]`.
The public API stays the same. Package validation uses Raitung 1.5.1 as the baseline.

## Changes for existing callers

- **Producer offsets.** A cross-reference entry may point at a line break before the object
  number. A compressed object offset may count the separator after the object stream header.
  These synthetic cases exercise the Microsoft Print to PDF and Spire.PDF conventions.
- **File header.** `HybridPdf.Check` and `CreateWithReport` report `UnsupportedHeader` for
  padding after the version. An existing invoice can still be read. PDF/A-3 requires the
  version at byte zero, followed immediately by CR, LF or CRLF and then a comment starting
  with at least four bytes above 127. The two bytes after `%PDF-1.7` distinguish CRLF
  from space-LF or tab-LF even though all three put the binary comment at the same offset.
  An incremental update preserves these bytes.
- **Object delimiters.** Indentation immediately before a retained indirect object number
  prevents an archival update, even with an exact cross-reference offset. Expect `Unreadable`
  with a carrier diagnostic. A recognizable existing invoice still gives `AlreadyHybridInvoice`.
  See [PDF/A-3 rules 6.1.2 and 6.1.9](https://github.com/veraPDF/veraPDF-validation-profiles/wiki/PDFA-Parts-2-and-3-rules#rule-612-1).
- **Metadata and null entries.** Indirect catalog and XMP type names work for merging
  metadata and selecting an invoice. Literal null entries for catalog `/AA` or form `/XFA`
  are treated as absent. References to null remain blocked. An indirect `/XFA` also leaves
  the signature state uncertain.
- **Consistency.** Inherited page properties can make the visible invoice checkable.
  Malformed page rotation or resources produce `NotCheckable` with `PageNotReadable`
  even on an otherwise empty page. Callers must not use partial page text as evidence.

## Compatibility and conformance

The first two columns use the published 1.5.1 assemblies. The 0.6.3 experiment loaded the
backend directly in an isolated process because 1.5.1 pins 0.6.2. The last column uses
locally packed release candidates. A pass means that the hybrid passed both external validators.

| Carrier | 1.5.1 / 0.6.2 | 1.5.1 / 0.6.3 experiment | 1.5.2 / 0.6.4 |
| --- | --- | --- | --- |
| CRLF, LF or CR header | Pass | Pass | Pass |
| Space-LF or tab-LF | Unreadable | Invalid PDF, 6.1.2-1 | UnsupportedHeader |
| Microsoft or Spire offset | Unreadable | Pass | Pass |
| Indentation counted by the cross-reference entry | Unreadable | Invalid PDF, 6.1.9-1 | Unreadable |
| Indentation with exact offset | Invalid PDF, 6.1.9-1 | Invalid PDF, 6.1.9-1 | Unreadable |
| Literal null `/AA` | ForbiddenAction | Pass | Pass |
| Literal null `/XFA` | ForbiddenFormSetting | Pass | Pass |
| Indirect catalog `/Type` | Unreadable | Pass | Pass |
| Indirect XMP `/Type` or `/Subtype` | InvalidMetadata | Pass | Pass |

The [carrier tests](../tests/Raitung.Pdf.Tests/HybridPdfTests.cs) check the original byte prefix,
exact XML recovery and repeatable output. The [consistency tests](../tests/Raitung.Pdf.Tests/ConsistencyTests.cs)
also exercise clipping, rotation, page overrides and malformed siblings. All 104 pinned
[public hybrids](../tests/Raitung.Pdf.Tests/Expected/hybrid-samples.tsv) kept their expected
verdicts (98 consistent, 3 inconsistent and 3 not checkable).

With the Native AOT sample included, the [gate](../eng/conformance-gate.sh) checked 44
positive files and 23 deliberate negatives. A padded header, indented object or indirect
null can give an overall **valid** Mustang 2.26.0 summary with **invalid** PDF and **valid**
XML. The gate checks the individual components. For these negative probes it also requires
the specific veraPDF 1.30.4 rule failure. The probes modify controls after creation so that
the production writer never needs to emit a forbidden carrier.

Pre-flight cannot guarantee PDF/A conformance. Two older limitations reproduced with both
published backends and the candidate. A page using a named font or image found only in
inherited resources can fail 6.2.2-2 despite matching rendered pixels. Certain existing
stream lengths and line endings can fail 6.1.7.1. Validate the final hybrid independently.

## Comparison with 1.5.1

| Rendered document | Pages | 1.5.1 bytes | 1.5.2 bytes |
| --- | ---: | ---: | ---: |
| German invoice | 1 | 27,246 | 27,246 |
| Long German invoice | 2 | 84,964 | 84,964 |
| English credit note | 4 | 80,085 | 80,085 |
| Short English credit note | 1 | 26,942 | 26,942 |

On macOS arm64 with .NET SDK 10.0.403, all four packed-consumer PDFs were byte-identical
across releases and in fresh JIT and Native AOT processes. The embedded CII, extracted text,
word positions and every 144 dpi RGB pixel matched across all eight pages with Poppler 26.07.
All four documents passed PDF/A-3b and Mustang on both releases.

## Reproduce the qualification

Use a fresh checkout, .NET 10 with Native AOT tools, Python, Poppler, Docker and `just`.
Before upstream publication, put the packed Blattkern 0.6.4 in a local directory and set
`RestoreAdditionalProjectSources` to its absolute path. After publication repeat with that
variable unset and a fresh cache to qualify the signed package. Keep the two package feeds
and their output directories separate.

```bash
set -eu
export NUGET_PACKAGES="$PWD/artifacts/qualification-cache"
export RAITUNG_PDF_EXPORT_DIR="$PWD/artifacts/pdf-export"
export RAITUNG_EXPORT_DIR="$PWD/artifacts/xml-export"
just fetch-test-inputs
just fetch-peppol-rules
just fetch-peppol-rules 3.1.0
just fetch-oracles
just oracle-refresh cii-cen-examples ubl-cen-examples peppol-examples peppol-examples-3.1.0
just build
just test
just pack
just publish-sample
just conformance

mkdir -p artifacts/packages-1.5.1
for id in Raitung Raitung.Ubl Raitung.Pdf Raitung.Pdf.Rendering Raitung.Schematron Raitung.Validation Raitung.Validation.Pdf; do
  lower=$(echo "$id" | tr '[:upper:]' '[:lower:]')
  curl -fsSL "https://api.nuget.org/v3-flatcontainer/$lower/1.5.1/$lower.1.5.1.nupkg" \
    -o "artifacts/packages-1.5.1/$id.1.5.1.nupkg"
done
python3 -I eng/qualify_renderer.py artifacts/packages-1.5.1 artifacts/rendered-1.5.1 --aot
python3 -I eng/qualify_renderer.py artifacts/packages artifacts/rendered-1.5.2 \
  --compare-with artifacts/rendered-1.5.1 --aot
cmp artifacts/rendered-1.5.1/SHA256SUMS artifacts/rendered-1.5.2/SHA256SUMS
./eng/conformance-gate.sh artifacts/rendered-1.5.2
```
