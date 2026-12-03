# PDF spike results (M0)

As of 2026-12-03. Run it with `./spike/pdf/run.sh` (needs .NET SDK 10, Docker and Google Chrome).

## Question

Can any finished PDF be turned into a valid hybrid invoice (PDF/A-3b with an embedded
`factur-x.xml`) on a permissively licensed, fully managed PDF stack?

## Answer

**Yes, with PdfPig.** After embedding, all five carrier PDFs pass veraPDF and Mustang, and two runs
with the same input produce the same bytes.

| Carrier PDF | Carrier alone: veraPDF 3b | PdfPig spike: veraPDF 3b | PdfPig spike: Mustang | PdfPig spike: byte-identical | Balsoft: veraPDF 3b / Mustang |
|---|---|---|---|---|---|
| Chrome (headless, `--print-to-pdf`) | no | yes | valid | yes | yes / valid |
| WeasyPrint 70.0 | no | yes | valid | yes | yes / valid |
| WeasyPrint 70.0 with `--pdf-variant pdf/a-3b` | yes | yes | valid | yes | yes / valid |
| QuestPDF 2026.9.2 | no | yes | valid | yes | yes / valid |
| MigraDoc 6.2.4 | no | yes | valid | yes | yes / valid |

Tools: PdfPig `0.1.17-alpha-202611292238-b740a`, veraPDF 1.30.4 (`--flavour 3b`),
Mustang-CLI 2.26.0 (`--action validate`), Balsoft.Hive.EInvoice.Pdf 1.2.2.

Negative check: Mustang rejects a PDF without XML ("Not a PDF/A-3") and a hybrid invoice with a
wrong grand total (BR-CO-15, BR-CO-16). So the gate does detect errors.

## What the spike does

`PdfSpike/Program.cs` appends an incremental update with `PdfIncrementalUpdateBuilder`:

1. a new XMP stream with `pdfaid:part=3`, `pdfaid:conformance=B` and the Factur-X extension schema,
2. an sRGB output intent if the carrier has none (profile `assets/sRGB-v2-micro.icc`, CC0),
3. a replaced catalog that references both,
4. `factur-x.xml` as an embedded file with `/AFRelationship /Alternative` and `/AF` in the catalog.

PdfPig is the only dependency of `PdfSpike`.

## Findings

- **The carrier's bytes stay unchanged.** The update is only appended.
- **Both kinds of cross-reference section work:** the classic table (Chrome, QuestPDF, MigraDoc,
  WeasyPrint) and the cross-reference stream (WeasyPrint in PDF/A mode).
- **The carriers lack exactly what the update adds:** XMP with the PDF/A identification, a file
  identifier in the trailer, and an output intent for DeviceRGB/DeviceGray. All five tools had
  already embedded their fonts.
- **Order matters.** The catalog has to declare PDF/A-3 before `AddEmbeddedFile` is called. Only
  then does PdfPig write `/AFRelationship` and `/AF`.
- **Reproducible output needs a workaround.** PdfPig generates the file identifier (`/ID`) at
  random and offers no way to supply it. Apart from that the output is already identical. The
  spike overwrites the random hex digits afterwards with a hash of the inputs
  (`DeterministicId.cs`). For the library this is a stopgap: better to contribute an option to
  PdfPig or to write the trailer ourselves.
- **Existing XMP is replaced, not merged.** The spike takes title, creator and producer from the
  document information dictionary; anything else in the carrier's XMP is lost. The library has to
  merge here.
- **Balsoft passes the same gate.** For these inputs our own PDF code is therefore not more
  conformant. The difference lies elsewhere: Balsoft rewrites the PDF through PDFsharp 6.2.4 (the
  frozen MIT line), while the spike leaves it untouched. Balsoft is also not reproducible with a
  fixed `Timestamp`: for Chrome, WeasyPrint and QuestPDF two runs differed in about 170 bytes.
- **Native AOT works.** `PdfSpike` publishes with `PublishAot` without warnings and produces the
  same bytes as the normal build (see `spike/aot`).

## What the spike does not show

- **No difficult carriers.** Fonts that are not embedded, transparency, images, CMYK, several
  pages, forms, and encrypted, linearized or damaged files were not tested. An appended update
  cannot repair missing fonts in principle.
- **Known trouble spots of appended updates are missing from the test set:** a catalog inside an
  object stream, existing attachments or an existing `/Names` tree, and a carrier that is already
  a hybrid invoice. Only one of the five carriers used a cross-reference stream.
- **Only the EN 16931 profile and PDF/A-3b.** Other profiles, `xrechnung.xml` and PDF/A-3a/3u are
  missing.
- **The PdfPig feature exists only in nightly builds.** The API may change before 0.1.17. A stable
  package with a prerelease dependency is expected to raise warning NU5104 when packed;
  `dotnet pack` was not run in the spike.
- **Extraction** was only spot-checked (`PdfSpike extract` finds `factur-x.xml`).

## Recommendation

Build `Rechnungswerk.Pdf` on PdfPig. After this result, the fallback to an own writer that the plan
allows for is not needed. Until PdfPig 0.1.17 is released as stable, the package itself stays a
prerelease with a pinned nightly. Before M2, extend the test set with difficult carriers so that the
library's pre-flight check knows what it has to reject.
