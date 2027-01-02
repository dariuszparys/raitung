# Decisions

Design decisions with a one-line reason each. Newest milestone last. Decisions taken by the user are
marked "(user)"; everything else was decided while planning or implementing a milestone and may be revisited.

## Before M1 (user)

- Build a new library instead of extending an existing one. (user)
- Apache-2.0 licence; single target `net10.0`; the core package has no dependencies. (user)
- **Support .NET 11 with the `net10.0` packages.** CI runs the tests and the packed document and renderer
  consumers on both versions. A separate `net11.0` build would only make the packages larger until Raitung needs
  something that .NET 10 lacks. (user)
- Immutable records for the model; hand-written `XmlWriter`/`XmlReader`, no `XmlSerializer`, no reflection, so
  the package is trimming- and AOT-compatible. (user)
- Profiles, URNs and code lists are data; output is deterministic; format errors (XSD/syntax) are reported apart
  from business-rule errors. (user)
- The Schematron engine reproduces Saxon where Saxon departs from the specification (negative zero). (user, M0)

## M1: core package

### Projects and tooling

- **Test framework: xUnit v3 on Microsoft.Testing.Platform.** It is the most widely used framework for .NET
  libraries, so contributors know it, and `[Theory]` data suits the rounding cases; MSTest would have worked as well.
  The tests run on Microsoft.Testing.Platform (`global.json` `test.runner`) because the .NET 10 SDK refuses the
  VSTest path for xUnit v3 4.x; `Microsoft.NET.Test.Sdk` and the VSTest adapter are therefore not referenced.
- **CA1707 (underscores in names) is suppressed in the test project only**; sentence-style test names read better
  in failure output.
- **One solution file `Raitung.slnx`** at the root holding `src/`, `tests/` and `samples/`; spikes stay out
  of it because they are throwaway and switch the repository rules off.
- **The bundled XSDs are pinned to one Mustang commit** (`56dc21c9`, Factur-X 1.09.2) and listed in
  `THIRD-PARTY-NOTICES`; pinning makes the build reproducible and the licence trail exact.

### Model

- **Namespaces:** model in `Raitung`, code lists and profiles in `Raitung.CodeLists`, calculation in
  `Raitung.Calculation`, CII syntax in `Raitung.Cii`, shared validation result types
  (`ValidationIssue`, `ValidationReport`) in the root namespace. `Raitung.Validation` is left free for the M3
  package, whose name it is. The CII code knows the model; the model knows nothing about CII, so a UBL package can
  sit beside it (M4).
- **The model follows the EN 16931 semantic model (BT/BG), not the CII tree.** Each property documents its BT or
  BG number. A syntax-neutral model is what makes UBL an addition.
- **Records with `init` properties, not positional records.** Most business terms are optional; named
  initialisers stay readable and adding a term later is not a breaking change.
- **Collections are `ValueList<T>`, an immutable list with value equality.** `ImmutableArray<T>` and
  `IReadOnlyList<T>` compare by reference, so two equal invoices would not be equal records; the round-trip test
  needs value equality.
- **Codes are plain strings in the model, with named constants** (`VatCategoryCodes.StandardRate = "S"`). Enums
  would turn every new code into a code change and would lose unknown codes when reading; strings keep exactly what
  is on the wire.
- **Amounts are `decimal`, dates are `DateOnly`.** `decimal` keeps the scale (`100.00` stays `100.00`) and computes
  amounts exactly; invoice dates have no time of day.
- **Totals (BG-22), the VAT breakdown (BG-23) and line net amounts (BT-131) are stored in the model, not derived
  on the fly.** A read invoice must keep the values it carries, also wrong ones, so that validation (M3) can
  report them.
- **Nullability follows the XSD (minOccurs), not the business rules.** A property is required (`required` or
  non-nullable) only where the Factur-X EN16931 XSD requires the element; for example BT-81 payment means code is
  nullable because the reader must accept a schema-valid document that lacks it, and BR-49 is M3's job.
- **BG-32 item attributes are `Item.Properties` of type `ItemProperty`**, not `ItemAttribute`: a type name ending
  in "Attribute" trips CA1711 and reads like a .NET attribute.
- **BG-17 credit transfer has `Iban` and `ProprietaryId` side by side** (CII has two elements for BT-84), so a read
  document keeps which of the two it used.
- **`Contact.DepartmentName` exists next to `Contact.Name`.** CII has both elements and both map to BT-41; the
  FeRD rule CII-SR-465 forbids using both at once, which callers must respect (the writer does not merge them).
  Either one satisfies BR-DE-5 in `XRechnungInvoice.Check`, as in the XRechnung rules; UBL gets the department as name.
- **BT-11 project reference: CII requires a project name that EN 16931 does not have**; `ProjectReference.Name`
  defaults to `"Project reference"` and round-trips whatever a read document carries.
- **The invoicing period (BG-14) is a property of the invoice**, although the semantic model nests it in BG-13;
  in CII and UBL it is a header element and independent of any delivery.

### Calculation

- **`InvoiceCalculator.Calculate` returns a new invoice with BT-131, percentage-based allowance and charge amounts,
  BG-23 and BG-22 filled in.** Inputs that cannot be derived (prepaid amount BT-113, rounding amount BT-114, VAT in
  accounting currency BT-111, exemption reasons BT-120/BT-121) are taken from the invoice passed in.
- **Preserve the header of MINIMUM and BASIC WL invoices.** Both profiles omit the lines needed for
  recalculation. BASIC WL still supplies BT-106, so only BR-CO-10 is unavailable to the totals verifier.
- **Accumulate signed amounts as scaled `BigInteger` values.** A running `decimal` sum can lose cents before
  opposing lines cancel. Retain sub-cent inputs until the applicable rounding step and reject any required
  result that cannot fit exactly in the public `decimal` field.
- **Rounding mode: half away from zero (commercial rounding).** A credit note then mirrors the invoice exactly. The
  only official rule that recomputes a rounded product, BR-CO-17, rounds `abs(basis) × rate`, which is the same as
  half away from zero, and allows a tolerance of one unit anyway.
- **Negative zero is normalised to zero.** `decimal` can carry a sign on zero; Saxon-based validators treat an
  untyped `-0.00` as not equal to `0` (BR-Z-09, BR-CO-14, see the M0 Schematron results).
- **Supply zero for a missing XRechnung category O rate when building BG-23.** BR-DE-14 requires the
  header rate (BT-119) while BR-O-05 forbids the line rate (BT-152). VAT grouping stays unchanged.
- **`TotalsVerifier` reports deviations with the rule IDs BR-CO-10 to BR-CO-17**, so M3 can compare its verdicts with
  the official Schematron rules. It mirrors their semantics, not the calculator: XPath `round` (halves towards
  positive infinity), the ±1 tolerance of BR-CO-17 and the alternative form of BR-CO-15. Neither exception hides
  an unrepresentable result. Exact decimal sums may differ from rules using `xs:double` on large or fractional inputs.

### CII

- **Writer writes the model faithfully and does not recalculate.** Recalculation is an explicit step; the writer must
  also be able to write a deliberately wrong invoice (negative tests in M3).
- **Element order follows the Factur-X 1.09.2 XSD; the reader dispatches on element names inside each parent** and
  skips unknown elements, so order and absent optional elements do not matter.
- **Deterministic output:** UTF-8 without BOM, `\n` line ends, two-space indent, fixed prefixes `rsm`, `ram`,
  `qdt`, `udt`, invariant culture; amounts are written with at least two decimals, other numbers exactly as given.
- **The reader throws `InvoiceReadException` with format issues (line and position)** on malformed XML and on
  missing mandatory elements; schema validation is a separate call that reports all XSD errors.
- **The CII reader reads a note without content, a payment card without number and an attachment without file name or
  MIME code as empty text**: D16B, against which KoSIT checks XRechnung in CII, makes them optional and no rule
  rejects their absence, so refusing the file would lose a valid invoice. UBL requires the card number and the MIME
  code by XSD and the file name by rule (UBL-DT-07), so the UBL reader still refuses a file without them.
- **XSD schemas are embedded resources resolved by a resolver that only knows those resources**; DTDs are prohibited
  and no URI is ever fetched.

### Code lists and profiles

- **Code lists are embedded text resources generated from the Factur-X code list database** (FeRD/FNFE
  `codedb`, Apache-2.0, pinned to commit `63db372a`, see `THIRD-PARTY-NOTICES`), regenerated with
  `eng/extract-codelists.py`. Data files keep code changes out of code list updates; they are loaded lazily into
  frozen sets.
- **Profiles are records in `InvoiceProfiles`** with the BT-24 URN, alternative URNs, the Factur-X conformance level
  and file name, and the embedded XSD name. Only EN 16931 has an XSD in M1; the others exist so that detection works
  and later profiles are additions.

### Validation

- **Keep one compiled `XmlSchemaSet` per CII or UBL schema resource** to avoid compiling an XSD per request.
  Both caches publish only fully compiled sets. Each call creates its own reader, settings and event handler.
  Inline schemas and schema-location hints stay disabled, so the
  [.NET 10 validator](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.Xml/src/System/Xml/Schema/XmlSchemaValidator.cs#L148-L172)
  uses the compiled set without adding schemas from the document. The
  [parallel check for #60](../benchmarks/README.md#parallel-check) matched serial results on eight workers
  for valid CII and UBL documents, schema errors and Schematron failures on incorrect totals.
  This is evidence for this read-only use on .NET 10. The
  [.NET 11 validator](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.Xml/src/System/Xml/Schema/XmlSchemaValidator.cs)
  differs only in the wording of two messages, and CI repeats the check there too.
  The [API reference](https://learn.microsoft.com/en-us/dotnet/api/system.xml.schema.xmlschemaset?view=net-10.0)
  gives no general thread-safety guarantee. CI repeats the check on Linux and Windows.
- **`ReportValidationWarnings` is on and every schema event is an error, plus an explicit root element check.**
  Without the flag, `XmlSchemaSet` silently accepts a root element from an unknown namespace.

### Reader limits (accepted for M1)

- **The reader keeps the type code and text of the first `SpecifiedTradeSettlementPaymentMeans` only** and merges
  the accounts of all of them; EN 16931 has one BT-81 per invoice.
- **The gross price (BT-148) shares its base quantity with the net price (BT-149).** CII has one per price; the
  writer writes BT-149 to both, and the reader takes the net price's value, falling back to the gross price's.
- **Seller and buyer identifiers (BT-29, BT-46) come back with the `ID` ones first and the `GlobalID` ones after**,
  because the XSD orders them that way; an invoice that interleaves them round-trips with the same items in a
  different order.
- **Elements that the XSD allows but EN 16931 does not use are skipped**; `CiiReaderTests.UnmappedElements` lists
  them.

### External check

- **Mustang 2.26.0 (Apache-2.0) in Docker (`eclipse-temurin:21-jre`) is the external validator for M1**, run by
  `eng/mustang-validate.sh` over every generated sample, the hand-written full fixture and the AOT sample. It runs
  XSD and the FeRD/CEN Schematron rules without the EUPL rule files being in this repository.
- **The PEPPOL-EN16931-R008 warning ("empty element") on invoices without delivery data is accepted.** It is caused
  by `ApplicableHeaderTradeDelivery`, which the XSD requires even when empty; Mustang still reports the invoices as
  valid, and XRechnung (M3) will decide whether to fill it. *Superseded in M2, see "R008" below.*

## M2: PDF package (`Raitung.Pdf`)

### Dependencies and packaging

- **PdfPig `0.1.17-alpha-202611292238-b740a`, the latest version on nuget.org (a nightly), is the only new
  dependency.** It is Apache-2.0 and managed; the package uses its parser and its public token writer, and the AOT
  sample publishes with them without warnings. *Superseded by the switch to Blattkern; see "PDF backend: Blattkern"
  below. PdfPig remains test tooling.*
- **All five packages share the prerelease version in `Directory.Build.props`.** The PDF package depends on a PdfPig nightly.
  *Superseded after the first prerelease: there are six packages, and the two that depend on PdfPig take their
  own prerelease suffix; see "After the first prerelease" below.*
- **QuestPDF and PdfPig's own writer are test tooling only**: they generate the difficult carriers. QuestPDF is
  proprietary (Community licence) and never a library dependency; PDFsharp is not used at all.
- **PdfPig is referenced with an exact version range, `[0.1.17-alpha-202611292238-b740a]`** (decided after the first
  prerelease). `Directory.Packages.props` holds the range, so the packed `Raitung.Pdf` declares it too and a
  consumer's restore cannot pick another PdfPig. PdfPig's README says that below 1.0.0 minor versions change the
  public API without warning, and the hybrid writer depends on its parser and token writer, so every PdfPig change
  is a deliberate, tested step: Dependabot proposes it as a pull request of its own, the conformance job in CI
  checks it with veraPDF and Mustang, and `eng/test_packages.py` checks the packed range. The cost: consumers get a
  PdfPig fix only through a Raitung release. (user) *Superseded by the switch to Blattkern, whose later patches are
  accepted after Raitung 2.1.0. PdfPig keeps its exact pin as test tooling.*
- **Dependabot skips PdfPig nightlies and proposes the stable 0.1.17.** Nightlies have no release notes and only the
  tests use PdfPig, so following them costs reviews without a benefit. (user)
- **The sRGB profile is the 456-byte CC0 `sRGB-v2-micro.icc`** (Compact ICC Profiles); a full sRGB profile would add
  3 KB to every hybrid without a benefit for validation. Listed in THIRD-PARTY-NOTICES.

### Writing the update

*Superseded by the switch to Blattkern: Blattkern writes the update, by the rules of its technical spec, and the
decisions below record the PdfPig-based writer. Checked on the conformance gate's output: the update is still
appended to the unchanged carrier with a section of the carrier's type, the first half of `/ID` is kept, the embedded
files name tree is still rewritten flat with its old nodes replaced by `null`, and the XML stream still has `/Params`
Size, ModDate and an MD5 `/CheckSum`. What changed: the XML is embedded uncompressed, and Blattkern derives the
second half of `/ID`.*

- **An own incremental-update writer on PdfPig's public `TokenWriter`, not PdfPig's `PdfIncrementalUpdateBuilder`
  plus a byte patch.** The builder writes a random `/ID` from a private method; patching bytes after the fact (the
  M0 spike) is fragile. Our writer controls the trailer, so the output is deterministic by construction.
- **The update's cross-reference section has the type of the carrier's last one**: a classic table after a table,
  an unfiltered cross-reference stream after a stream. Mixing them confuses some readers; an unfiltered stream needs
  no compressor and is a few hundred bytes.
- **The last section is found by parsing the final `startxref` and matching PdfPig's parsed sections by offset.**
  A carrier whose `startxref` does not point at a readable section (PdfPig had to search the file) is rejected as
  `Damaged`; appending to it would produce a file that is broken in a different way.
- **`/ID`: the carrier's first half is kept, the second half is the first 16 bytes of SHA-256 over the carrier and
  the update body.** ISO 32000 says the first half identifies the document and the second changes with each
  version; hashing the inputs makes the same input give the same bytes and any change give a new ID. A carrier
  without `/ID` gets two equal halves, as a new document would.
- **The timestamp (the attachment's `/ModDate`, and `xmp:MetadataDate` when the XMP is new) is injectable through
  `HybridPdfOptions.Timestamp`, defaulting to now.** Determinism is opt-in rather than a fixed date, so that real
  documents carry a real date.
- **The XML is embedded Flate-compressed (`ZLibStream`), with `/Params` Size, ModDate and an MD5 `/CheckSum`.**
  The checksum is what PDF 1.7 specifies; MD5 is used for that format field only (CA5351 suppressed there).
- **The embedded files name tree is rewritten flat and sorted by key bytes; its old intermediate and leaf nodes are
  replaced by `null`.** A flat tree is always valid; veraPDF inspects unreachable objects too, so an orphaned node
  holding a non-conforming file specification would still fail 6.8.
- **The carrier's own attachments are made PDF/A-3 conforming by metadata only**: a missing `/AFRelationship`
  becomes `/Unspecified`, a missing MIME type `application/octet-stream`, direct file specifications in the tree
  become indirect objects, and every attachment is added to the catalog's `/AF`. The embedded file bytes are copied
  unchanged.
- **An existing `GTS_PDFA1` output intent is kept; otherwise the profile of another output intent (e.g. PDF/X) is
  reused with `/S /GTS_PDFA1`; otherwise the bundled sRGB profile is added.** Reusing the carrier's profile keeps
  its colour intent; sRGB is the safe default for RGB and gray content.

### XMP

- **XMP is built and merged with `System.Xml.Linq`**, which is AOT-safe, and wrapped in an `xpacket` header and
  trailer. The metadata stream is unfiltered, so that it stays readable without a PDF parser.
- **Merging keeps every property of the carrier's XMP and replaces only the PDF/A identification and the invoice
  block**: all `pdfaid:*`, all Factur-X (`urn:factur-x:...`), ZUGFeRD 2.0 and ZUGFeRD 1.0 properties, in element and
  attribute form, and their extension schema entries are removed; then `pdfaid:part=3`, `conformance=B`, the `fx`
  properties and the Factur-X extension schema are added (to an existing `pdfaExtension:schemas` bag if there is
  one).
- **The result always claims PDF/A-3B**, even when the carrier was PDF/A-2 or PDF/A-3A/U: an update cannot prove
  the A/U requirements (tagging, Unicode mapping) still hold.
- **A new XMP mirrors the Info dictionary** (Title, Author, Subject, Keywords, Creator, Producer, creation and
  modification dates), so that the two stay consistent (PDF/A-1 requires it, and readers compare them); the Info
  dictionary itself is left unchanged. A merged XMP keeps the carrier's dates.

### Profile data

- **The XMP and attachment values are profile data in `InvoiceProfile`**: `FacturXDocumentType` "INVOICE",
  `FacturXVersion` ("1.0" except for XRECHNUNG), `FacturXConformanceLevel`, `FacturXFileName`, `FacturXRelationship`.
- **`/AFRelationship` defaults to `Data` for MINIMUM and BASIC WL and to `Alternative` for the others**, as Mustang
  2.26 writes it: those two profiles are not complete invoices, so the XML is not an alternative representation of
  the PDF. The value is configurable.
- **XRECHNUNG uses ConformanceLevel "XRECHNUNG", the file name `xrechnung.xml`, `Alternative` and `fx:Version` "3.0".**
  All four XRechnung PDFs in the official ZUGFeRD 2.6 package have exactly these values. The older official samples
  for XRechnung 2.1 say "2.1", so the value names the XRechnung version. Mustang 2.27.0 accepts "3.0". Raitung 1.x wrote
  "1.0", so this comes with 2.0.0. The "2p1" of one example in the Factur-X 1.10 text is not used, because Mustang rejects it
  and no official PDF has it.
- **The caller chooses the profile for the XRechnung extension and CVD.** No official example or rule that we found says
  how a PDF with one of them is labelled, so Raitung doesn't pick a label for them.

### Pre-flight check

The update adds metadata, an output intent and an attachment; it does not change content. The pre-flight check
rejects what it cannot fix, each with a `PdfProblemKind`; the veraPDF rule each one prevents is in brackets.

- **File level**: a header other than `%PDF-1.0` to `%PDF-1.7` plus a binary comment (6.1.2-1); encryption
  (6.1.3-2 and others, `Encrypted`); a damaged last cross-reference section (`Damaged`); a file PdfPig cannot open
  (`Unreadable`). *Since the switch to Blattkern, Blattkern's carrier inspection supplies the file and content findings
  and Raitung adds the invoice-name and XMP findings; the kinds are unchanged.*
- **An existing invoice attachment under any of the four historical names** (`AlreadyHybridInvoice`): a second
  invoice would make the document ambiguous; the caller must start from the original PDF.
- **Fonts that are used (selected with `Tf` in a content stream) and not embedded** (6.2.11.4.1-1,
  `FontNotEmbedded`). Fonts that sit in resources but are never used are not judged, as veraPDF does not either.
- **Device colours the output intent does not cover**: DeviceCMYK under an RGB intent and DeviceRGB under a CMYK
  intent, in content, images, inline images, shadings and patterns (6.2.4.3-3, `DeviceColourNotCovered`).
  DeviceGray is covered by any intent.
- **Content PDF/A forbids**: `/Interpolate true`, alternate images, OPI, PostScript and reference XObjects (6.2.8-3,
  `ForbiddenXObject`); LZW and external streams (6.1.7.2-1, `ForbiddenFilter`); non-standard blend modes and
  transfer functions (6.2.10-1, `ForbiddenGraphicsState`); JavaScript, Launch and other forbidden actions, `/AA` and
  non-standard named actions (6.5.1-1, `ForbiddenAction`); forbidden annotation types, annotations without the print
  flag or with the hidden, invisible or no-view flags, and annotations without the appearance PDF/A requires
  (6.3.2-1, `ForbiddenAnnotation`); `NeedAppearances true` and XFA (`ForbiddenFormSetting`).
- **XMP that cannot be merged** (`InvalidMetadata`) **or that has properties in a namespace no extension schema
  describes** (6.6.2.3.1-1/2, `UndefinedMetadataProperty`).
- **Embedded file specifications held as direct dictionaries outside the name tree and `/AF`**
  (`UnsupportedAttachment`): fixing them would mean rewriting the objects that hold them.
- **Cos-level rules are checked over every object in the file, not only the reachable ones.** That
  over-approximates (an unused object can cause a rejection) but matches veraPDF, which also reports unreachable
  objects.
- **Content streams that cannot be tokenized are not judged**; the check is a pre-flight, not a validator, and the
  documentation says to run veraPDF where it matters. Font programs, ICC profiles and image data are not inspected.
- **Errors are typed**: `HybridPdfException` with the list of `PdfProblem`s for the carrier, `ArgumentException`
  for XML that is not a CII invoice or whose profile is unknown. `HybridPdf.Check` returns the problems without
  throwing.
- **Refuse a selected profile that contradicts a known BT-24.** The PDF would be labelled as something its XML is not,
  and XML validation can't notice. An unknown identifier still needs the option, so the XRechnung extension and CVD can be
  embedded. It breaks callers that relabelled a PDF, so it comes with 2.0.0. (user)

### Extraction

- **Extraction looks in the embedded files name tree and in the catalog's `/AF`**, matches the tree key, `/UF` and
  `/F` against `factur-x.xml`, `zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` (ZUGFeRD 1.0) and `xrechnung.xml`
  ignoring case, and lists several in that order, then associated files. It returns the bytes; `ReadInvoice()` parses them
  with the CII reader on demand.
- **Every method selects the invoice by the declared XMP `DocumentFileName` (user).** With a filename priority in
  some methods, one PDF could be opened as one invoice and validated as another. `Extract` throws when the XMP names
  no unique file, because null means that there is no invoice. `ExtractWithXmp` reports the competing names instead.
  Only embedded payloads with a recognized name compete. XMP can identify one by any of its tree keys, `/UF` or
  `/F`, since the same file specification can carry several names.
- **Attachments with the same bytes count as one invoice.** A PDF can register one invoice with two file
  specifications, which 1.9.0 read. At most eight files are decoded to find the embedded ones and at most eight to compare them, which keeps the work small.

### Labels of a received PDF

- **`HybridPdf.CheckMetadata` is a report of its own.** A wrong label doesn't make the XML invalid, so the validation
  verdict stays as it is, like the comparison with the visible text.
- **Report a relationship that only France accepts as not assessed.** The PDF doesn't say which country's rules apply. 32 of
  the 104 public samples with EN 16931, BASIC or EXTENDED use `Data`, so a warning would mostly be noise.
- **A different `fx:Version` is only information.** Raitung 1.x and Mustang write "1.0" for an XRechnung, and the value
  doesn't affect the invoice.
- **Treat the relationship `Unspecified` as an open question, not as a contradiction.** It claims nothing that could be wrong.
- **Fail on oversized XMP only when invoices compete.** `ExtractWithXmp` does the same, because it doesn't read the XMP of a
  single invoice.
- **Keep the PDF's own values out of the messages.** They come from the sender. `Actual` holds them for a caller that wants them.

### Conformance gate

- **`eng/conformance-gate.sh` (`just conformance`) checks every hybrid with veraPDF `--flavour 3b` and Mustang
  `--action validate`**, both in Docker, and fails on any mismatch with a manifest written by the export test. A
  valid file must pass both and have no Mustang warning; an invalid file must fail at least one.
- **Negative probes**: a PDF without XML (fails both), an invoice with a wrong total (passes veraPDF, fails Mustang
  with BR-CO-15), and every carrier the pre-flight check rejects for a PDF/A reason, embedded with the check
  switched off. The manifest names the ISO 19005-3 clause for each of those, and the gate requires veraPDF to fail
  a rule of that clause. This shows that the gate detects failures and that each rejection has the stated reason.
- **Keep the encrypted negative probe fixed and require only 6.1.3-2.** Mustang 2.26.0 bundles veraPDF
  1.30.2, whose [revision 6 bug](https://github.com/veraPDF/veraPDF-parser/commit/40ba1b376cb985bb759b79394be1ef96eb44ee8a)
  can prevent a report for some randomly encrypted files. For an exact rule, the gate requires an invalid PDF,
  valid XML and no Mustang errors or warnings. A parser error can otherwise look like the expected rejection.
  The [synthetic control](../tests/Raitung.Pdf.Tests/Expected/probe-encrypted.pdf) was generated by encrypting
  the completed `questpdf-simple.pdf` from 1.5.2 with `CarrierFactory.Encrypt` and an empty user password.
  The unit test also creates fresh ciphertext and checks both files for exact XML and refusal of archival writes.
- **The gate downloads the Mustang jar itself** into the git-ignored `eng/.tools`, so it works from a fresh clone.
- **The conformance job in CI publishes the AOT sample before the gate**, so veraPDF and Mustang also check a hybrid
  written by a Native AOT build. A local run without the published sample skips it, as Native AOT needs a C toolchain.

### R008

- **The CII writer never writes an empty element.** Elements are opened lazily and written only when they get
  content; text that is empty or only white space counts as absent, so an optional group whose children are all
  absent leaves no trace. PEPPOL-EN16931-R008 counts whitespace-only elements as empty.
- **One of two exceptions is `ram:ApplicableHeaderTradeDelivery`**, which the XSD requires even when the invoice has no
  delivery information; an invoice without BG-13, BT-72 and the advice references still gets the R008 warning from
  Mustang (and stays valid). Inventing delivery data is not an option.
- **The `multi-rate` and `credit-note` samples now have an actual delivery date (BT-72)**, so that all M1 samples
  pass Mustang without any warning; `CiiEmptyElementTests` covers the case without delivery data.
- **The other: `ram:SpecifiedLineTradeSettlement` stays empty in 1.09.2 on a GROUP or INFORMATION line that leaves out all it holds.**
  That schema requires the element, and 1.10 doesn't.

## M3: Schematron engine (`Raitung.Schematron`) and validation (`Raitung.Validation`)

### Taken before implementation

- **Own arbitrary-precision decimal (`BigInteger` plus scale) that reproduces Saxon's division**, not
  `System.Decimal`: 28 digits are not enough for Saxon's scale rule (max(18, sa - sb + 18), half down).
- **A dynamic error in a test is a finding with outcome "error" for that rule, and the report's status becomes
  "not checkable"**: Saxon aborts the whole run and the KoSIT validator then reports a processing error and
  rejects; per-rule errors keep every other result while still never passing the document.
- **The engine runs the CEN and KoSIT XRechnung UBL rules already in M3**, with real pattern matching for rule
  contexts, verified against the oracle. Peppol BIS Billing support followed M3 (see below).
- **Own engine in C#, no third-party package (SaxonCS-HE rejected); where Saxon departs from the specification the
  engine follows Saxon and reports a notice.** (user)

### Explaining validation results

- **Pair amount explanations with unchanged findings from the same parsed XML.** A model read
  can fail or lose the occurrence, missing amount or rule-specific tolerance that explains a failure.

### Oracle and test inputs

- **`.tools/` at the repository root holds everything downloaded** (oracle tools, CEN rules, fetched corpora) and is
  git-ignored, so EUPL files cannot be committed by accident; files are staged by explicit path only.
- **Expectations are TSV: `file, ruleset, kind, id, flag, location`**, with kinds `run`, `hit`, `abort` and
  `kosit`; locations are reduced to local names (`/CrossIndustryInvoice[1]/.../@schemeID`) because SchXslt and the
  ISO skeleton write different prefixes. Only IDs, flags and locations are compared, not message texts.
- **The XRechnung test suite (8.2 MB, mostly base64 attachments) is fetched, not committed**; its expectations are
  committed and the tests skip with a message when the corpus is absent.
- **The expectations for the CEN examples stay in `.tools/oracle/expected/`**: they name EUPL files and are only
  useful together with them.
- **A missing `flag` counts as an error**, as both the KoSIT validator and Mustang treat it.

### Engine

- **Own XDM tree instead of LINQ to XML.** Node order, string values and paths are computed once per document;
  white space, comments and processing instructions are kept (Saxon keeps them without a schema); DTDs are
  prohibited and no external entity is ever resolved.
- **Names are resolved at compile time**: prefixes, functions (an unknown one is XPST0017 at load) and variables
  (to frame slots, never reused, or to global indexes). The compiled tree is immutable; all run state lives in a
  per-validation `DynamicContext`, so one schema serves any number of threads.
- **Variables are lazy, like XSLT variables**: rule `let` and `xsl:variable` are evaluated on first use, so an error
  in a variable no test uses has no effect, as in Saxon. Global variables (schema, active phase and pattern `let`)
  are evaluated once per document with the document node as context.
- **A rule context matches node N iff N is in `root(N)//(P)`** (the XSLT definition). The match set of every rule is
  computed once per document; each node is handled by the first matching rule of each pattern, which is what both
  SchXslt (priorities plus `next-match`) and the ISO skeleton generate. Absolute patterns are evaluated once from
  the root; `//name` without predicates becomes the descendant axis.
- **Abstract patterns substitute parameters by whole names** (`$Invoice` and `$Invoice_Line` are different), and
  **parameter names are trimmed**: the CEN rules declare `Additional_supporting_documents ` with a trailing space,
  which the reference compilers only match by accident of textual replacement.
- **Literal regular expressions are compiled at load**, so a bad or unsupported pattern (lookaround, `\b`) is a load
  error; dynamic ones are compiled once per run. The numerics test accepts such a load-time error as equal to the
  same error Saxon raised at run time (its oracle evaluated every case dynamically); likewise XPST0017 for a wrong
  arity equals Saxon's XTDE3160 under `xsl:evaluate`.
- **A single regex match may take 2 seconds and user functions may nest 256 deep** (also guarded by
  `TryEnsureSufficientExecutionStack`); both limits end in a dynamic error, never in a hang or a crash.
- **`document()` reads only from `SchematronResources`** (a directory with no way out, embedded resources or
  registered bytes); URIs with a scheme, absolute paths and `..` above the root are errors. Parsed documents are
  cached per schema and shared across threads.
- **Findings carry outcome `Failed`, `Reported` or `Error`; passed assertions are not listed**, which keeps a result
  small (a valid invoice has none); the validation report derives per-rule outcomes from the rule sets that ran.
- **Message text is white-space normalized** and `value-of` joins sequences with a space, as `xsl:value-of` does.
- **Third-party rule files are byte-identical to the published ones** (`.gitattributes` marks them `-text`; some
  FeRD files use CRLF), so their SHA-256 can be checked against the upstream archives.
- **Abstract-pattern parameters are also substituted in an assertion's `id`, `flag` and `role`**, as
  `iso_abstract_expand.xsl` does textually; otherwise rules that build their ID from a parameter report `$id`.

### Validation

- **Scenarios are data (`ValidationScenario`), selected by the KoSIT match expressions evaluated with the engine's
  XPath, first match wins**: the same mechanism as the KoSIT validator, so its 11 scenarios are reproduced exactly;
  `ScenarioTableTests` compares names, order, match expressions, schemas, rule sets and custom levels with the
  fetched `scenarios.xml`.
- **Two scenario lists: `Default` (the five Factur-X profiles with the FeRD XSD and rules, then the KoSIT scenarios
  without "EN16931 (CII)") and `KoSit` (exactly the KoSIT configuration)**: BT-24 `urn:cen.eu:en16931:2017` in CII is
  both the Factur-X EN 16931 profile and the KoSIT EN 16931 scenario; Factur-X users expect the FeRD check that
  Mustang runs, and the KoSIT verdict stays available with one option.
- **CII XSDs: D16B for the KoSIT scenarios, the FeRD schema of the profile for Factur-X**, as each reference
  validator does; reusing the core package's `CiiSchemaValidator` keeps one implementation.
- **The OASIS UBL 2.1 Invoice and CreditNote schemas are bundled in the validation package** (byte-identical from the
  KoSIT configuration); the xmldsig schema is read with its DTD ignored (its internal subset only declares entities
  the schema does not use), only `XmlSeverityType.Error` counts, the root element is checked explicitly, and the
  resolver serves the embedded files only. UBL is needed for XRechnung now and for M4 anyway.
- **A format error (not well-formed, DTD, XSD) ends the validation with status invalid and the rule sets marked
  skipped**: the KoSIT validator does the same, and rules over an invalid document produce noise.
- **Severity comes from the flag (then the role) as KoSIT's `default-report.xsl` derives it** (fatal/error → error,
  warning/warn → warning, information/info → information, anything else → error), **then the scenario's custom
  levels override it per rule ID** (raising and lowering): ported literally, because the verdict depends on it and 6
  corpus documents are decided by a custom level.
- **Status precedence: format error → invalid; no scenario → not checkable (`NoScenario`); any rule error → not
  checkable (`RuleErrors`) even when other rules failed; any effective error → invalid; a missing rule set → not
  checkable (`RulesNotSupplied`); otherwise valid.** A rule error means the document was not fully checked, which
  the KoSIT validator also reports as "error" rather than reject. Without CEN rules an XRechnung document can be
  invalid (an XRechnung rule found an error) but never valid.
- **The CEN rules are never bundled (EUPL-1.2); callers pass them as a directory, the two release archives or the
  two preprocessed `.sch` streams (`CenRules`)**: always the preprocessed file, which has no includes, so a single
  stream suffices. The tested release (1.3.16) is recognised by the SHA-256 of the preprocessed files; any other
  file is accepted with a notice and version `null`. `eng/fetch-cen-rules.sh` downloads and verifies the archives.
- **The Saxon-compatible rule sets are compiled eagerly when `CenRules` is created, the specification variant
  lazily; embedded rule sets are compiled once per process and flag**: a bad file fails at load, and the default
  path costs nothing extra.
- **`ValidatePdf` validates the embedded XML only** and reports a PDF that cannot be read or carries no invoice as a
  format finding; PDF/A conformance is veraPDF's job (see M2). *The methods moved to `Raitung.Validation.Pdf`
  unchanged, see "After the first prerelease" below.*
- **The AOT sample validates its invoice and hybrid and fails on any warning or error finding**, so a regression in
  the writer, the engine or AOT compatibility breaks `just publish-sample`.
- **Raitung's own checks are findings with the source "Raitung" and a `RAITUNG-` rule identifier, never errors**: callers
  see them where they already look, can filter them out, and the verdict stays the one of the KoSIT validator and Mustang.
- **The missing payment terms are reported once per document, and not at all when a rule set reported BR-CO-25**: a
  second finding for the same gap would only repeat it.
- **An XML attachment that passes every check still gets an information finding**: well-formed XML doesn't show that the
  recipient can process it, and silence would read as approval.
- **A text counts as a nested XML document when it parses as one**: CDATA and escaped text mean the same in XML, and the
  document needs no XML declaration. The number of failed attempts is limited, because each costs an exception.
- **The delivery postcode is only checked by format for Germany**: Raitung has no maintained source for the formats of
  other countries, and a wrong warning would be worse than none.
- **The encoding check reads the bytes, not the parsed document**: after parsing, UTF-16 and UTF-8 look the same.

### Peppol BIS Billing validation

- **Callers select `ValidationScenarios.PeppolBilling` for UBL Invoice and CreditNote.** Selecting by document
  root lets the published rules report an absent or incorrect specification or business process identifier.
- **The caller selects the OpenPeppol release and supplies its two UBL Schematron files.** Pinning both hashes to
  the selection prevents mixed releases. Without a selection the loader takes 3.1.0 (user), which is mandatory from 22 February 2027. Files of 3.0.22 then
  fail to load instead of changing the verdict.
- **The engine accepts literal ASCII decimal digit pictures for two-argument `format-integer`.** BIS Billing 3.1.0
  uses `'00'` for the Luxembourg VAT checksum. Other pictures fail when the schema is loaded.
- **Peppol's Saxon-compatible mode records a notice when a match predicate raises a recoverable XPath error.**
  Saxon skips that candidate and continues. An error in an assertion still makes the document not checkable.
- **Peppol validation checks the billing document.** Envelope rules require additional input from the transport
  layer and have a separate Schematron.

### Standards compatibility table

- **Use one row per scenario and tested rule version, with the first supported Raitung version.** Releases with
  identical coverage share the row. When support ends, record the last supported version. When a default changes,
  name the release that changed it alongside the relevant scenario.

## M4: UBL (`Raitung.Ubl`) and XRechnung

### Packages

- **`Raitung.Ubl` depends on the core package only and has no schema validation of its own**: the UBL 2.1
  XSDs are already bundled in `Raitung.Validation`, and the tests check every written document with it.
- **The XRechnung helper (`XRechnungInvoice`) and the Leitweg-ID check (`LeitwegId`) live in the core package
  (namespace `Raitung.XRechnung`), not in `Raitung.Ubl` as the plan's package table has it**: they work
  on the model and apply to CII as much as to UBL, and a CII-only XRechnung needs no UBL package.
- **The XML reader settings and value formatting are duplicated in the UBL package instead of opening the core's
  internals**: a few lines, and the core's public surface stays as it was. The exact number parsing (`ExactDecimal`) is
  one source file linked into `Raitung.Ubl` and `Raitung.Documents`, so that all three accept the same numbers.
- **The model is unchanged**: every UBL term has a place in it, and the CII-only distinctions (department name,
  project name, IBAN versus proprietary account) are kept as they are and mapped as described below, so the CII
  round trip of M1 is untouched.

### UBL binding (from the CEN EN 16931 UBL rules 1.3.16 and the UBL 2.1 XSD)

- **An invoice whose type code (BT-3) is in the BR-CL-01 credit note list (81, 83, 261, 262, 296, 308, 381, 396,
  420, 458, 502, 503, 532) is written as a UBL `CreditNote`, every other one as `Invoice`**: BR-CL-01 is what the
  CEN rules accept in `cbc:CreditNoteTypeCode`. Code 81 is allowed in both. It defaults to a credit note and
  becomes an invoice for the XRechnung extension because that is the extension scenario supported by KoSIT.
- **Signs are written as they are in the model, never flipped**: the binding has no sign conversion, and a credit
  note with negative quantities in CII is the same credit note in UBL.
- **A `CreditNote` follows the XSD's own element order and places BT-9 in the first `cac:PaymentMeans/cbc:PaymentDueDate`
  (UBL-CR-412), BT-11 in an `AdditionalDocumentReference` with document type 50 (UBL-SR-43)**: a credit note has no
  `cbc:DueDate` and no `cac:ProjectReference`. A credit note with a due date but no payment means throws.
- **BT-8 is mapped between the model's UNTDID 2475 codes (5, 29, 72, as CII uses them) and UBL's UNTDID 2005 codes
  (3, 35, 432)**, per BR-CL-06; other codes pass unchanged, so nothing is lost.
- **The note subject code (BT-21) is written as `#CODE#text` and read back from that form**: UBL's `cbc:Note` has no
  subject code; this is the convention of the XRechnung specification and its test suite.
- **The payment means name (BT-82), the due date of a credit note, the card (BG-18) and the mandate (BG-19) go into
  the first `cac:PaymentMeans` only; each credit transfer (BG-17) gets its own `cac:PaymentMeans`; the remittance
  information (BT-83) repeats**: UBL-SR-45, -46, -54 and -55 allow those once per document, UBL-SR-44 allows BT-83 to
  repeat.
- **The bank assigned creditor identifier (BT-90) is a `cac:PartyIdentification/cbc:ID` with scheme `SEPA` in the
  payee party when there is one, otherwise in the seller party**, as UBL-SR-29 and BR-CL-10 bind it; the reader takes
  the payee's before the seller's. An invoice that was read keeps another place.
- **BT-18 is an `AdditionalDocumentReference` with document type 130; BT-17 is `OriginatorDocumentReference`; a
  supporting document is an `AdditionalDocumentReference` without document type**, per the CEN binding.
- **Elements the XSD requires but EN 16931 does not get a placeholder: `cac:OrderReference/cbc:ID` is `NA` when only
  the sales order reference (BT-14) is given, `cac:CardAccount/cbc:NetworkID` is `NA`, a price allowance without a
  price discount (BT-147) has amount 0.00**: the Peppol BIS convention for the first two; the reader turns all three
  back into "not given". A card without number and holder gets no placeholder and is not written: the network alone
  would break the XSD. Only `NA` is taken as the placeholder order number; other fillers (the XRechnung test suite
  uses `Dummywert`) are read as a real purchase order reference.
- **Data the XSD needs but the model may lack throws `InvalidOperationException` when writing** (preceding invoice
  without number, supporting document without reference, payment data without means code, a payment card with a holder
  but no number, a VAT breakdown without BT-110 or BT-117, a credit transfer with both an IBAN and a proprietary
  identifier): writing a schema-invalid document would only move the error to the receiver.

### What UBL cannot carry (the documented exceptions of the round trips)

- **A contact's department name becomes the contact point (BT-41, BT-56) when that is empty and is dropped
  otherwise**: UBL has one `cbc:Name` in `cac:Contact`; CII's department name is the contact point's second form.
- **The project name is not written; reading gives the default name**: EN 16931 has no such term, only CII needs one.
- **BT-84 is one element in UBL; the reader puts a value of IBAN form (two letters, two digits, 11 to 30 letters or
  digits, spaces ignored) into `Iban`, anything else into `ProprietaryId`**: CII has separate elements, UBL does not.
- **A price discount of zero reads back as no discount only alongside a gross price** because UBL requires
  a placeholder amount there. Without a gross price, an explicit zero survives.
- **Check the generated round trips against `UblSamples.Normalize` and the export preview against
  the actual read.** This catches new losses and distinguishes the two zero-discount cases.

### Reader

- **The reader is tolerant: unknown elements, `ext:UBLExtensions` and any foreign namespace are skipped, a
  single-valued term whose element the XSD lets repeat takes its first occurrence, dates with a time zone lose the
  zone**; it throws `InvoiceReadException` only for terms the model requires (BT-1, BT-2, BT-3, BT-5, BT-24, the
  parties, the totals, the line essentials) and for malformed values. If a file repeats an element against the XSD,
  the last occurrence usually counts; schema validation reports such a file. DTDs are prohibited.
- **A number that does not fit a `decimal` exactly is refused in UBL as in CII**, because a rounded price or quantity
  changes the recalculated invoice while the document still validates. `InvoiceDocument.Xml` keeps the original.
- **An element without content (empty or only white space) is read as absent**: the writer never writes one, so a
  read document rewrites to the same model (the CEN example `guide-example2.xml` has an empty `cbc:LineID`); a
  required term that is empty is reported as missing.
- **XRechnung extension UBL invoices expose ordered sub invoice lines and third party payments as typed records**
  so callers can edit a header or an individual term without losing the extension data. The reader selects this
  binding by BT-24. CII and UBL CreditNote reject these groups because the full 3.0.2 binding is specific to UBL Invoice.
- **Sub-lines carry their own nullable quantity and price** because KoSIT's construction invoices omit either
  term on intermediate lines. Writers preserve stored amounts. BR-DEX-02 compares each parent with its immediate
  children, document and VAT totals count only top-level lines, and BR-DEX-09 adds third party payments to BT-115.

### XRechnung

- **Producing an XRechnung is a profile choice plus a check: `XRechnungInvoice.Prepare` sets BT-24 to the CIUS
  identifier and, when empty, BT-23 to the Peppol billing process; `XRechnungInvoice.Check` reports the BR-DE rules
  (excluding CVD), BR-TMP-2 and the Peppol rules on presence of data (R001, R005, R010, R020,
  R061) of the XRechnung Schematron 2.6.0 with their IDs and flags (fatal → error)**: it catches missing data before
  writing; the real verdict still comes from `Raitung.Validation`, which runs all rules on the written
  document. The Peppol consistency rules (R040 to R046, R053 to R055, R110, R111, R120, R121, R130) are left to the
  validator: they check amounts and structure that the calculator and the writers already produce.
- **The Leitweg-ID check follows the KoSIT "Leitweg-ID Format-Spezifikation" 2.0.2 of 2021-07-28
  (xeinkauf.de/dokumente)**: coarse address 2 to 12 digits, optional fine address of up to 30 letters (not
  case-sensitive) and digits, two check digits by ISO/IEC 7064 MOD 97-10 over both addresses (letters A = 10 to
  Z = 35, as in an IBAN), 5 to 46 characters, hyphens as separators; the specification's example
  04011000-1234512345-06 is a test.
- **The coarse address is checked for length only, not for its federal state / district / municipality structure**:
  identifiers in use and in the XRechnung test suite (for example 1234567890-54321-40) do not all follow it.
- **`Check` warns, without rule ID, about a buyer reference of Leitweg-ID form with wrong check digits**: the
  XRechnung rules do not check the digits, so a typo would otherwise only show when the routing fails.
  `TestInvoices.Full` (M1) has such a reference (04011000-12345-34); it is left as it is, since it is an EN 16931
  sample and its CII fixture is a snapshot.
- **The IBAN check of BR-DE-19 and BR-DE-20 reproduces the Schematron function `xr:checkIBAN`**, including its
  structural pattern and its verdict on a missing account (payment means 58 without a credit transfer fails
  BR-DE-19 as well as BR-DE-23-a), so `Check` gives the same rule IDs as the rules on these cases.
- **A credit transfer without account, a payment card without data and an empty preceding invoice reference count as
  missing in BR-DE-23-a, BR-DE-24-a and BR-DE-26**: the writers leave empty groups out, and the rules then fail. A
  credit transfer with only a BIC is reported too, because CII gets no account group for it.
- **An empty payment card or a single empty credit transfer doesn't break BR-DE-23-b, BR-DE-24-b or BR-DE-25-b in
  `Check`**, because nothing is written for it. Several empty transfers are still reported, since each gets a payment
  means of its own.
- **Cash discounts (Skonto) stay text in `Invoice.PaymentTerms`, and `XRechnungSkonto` writes and reads that text only
  when called**: existing invoices keep their bytes, and hand-written lines, even malformed ones, are never changed.
- **The value is called `XRechnungCashDiscount`, not `CashDiscount`**: the `#SKONTO#` form knows only days, a percentage
  and a base amount. Factur-X EXTENDED and EN 16931:2026 describe discounts with dates and amounts and need a type of
  their own.
- **`XRechnungSkonto.Format` refuses `#` in the ordinary text and puts that text before the discounts**: section 11 of the
  XRechnung specification rules `#` out there, and BR-DE-18 rejects some texts with `#` after a discount.
- **`XRechnungSkonto.Parse` leaves a line it can't read in the remaining text and reports it**: a caller that shows only the
  discounts and the text still shows everything the seller wrote.

### Tests and oracle

- **The written samples are committed as the oracle corpora `cii-generated` and `ubl-generated` (EN 16931 and
  XRechnung, nine each) and run through the KoSIT validator, Saxon and Mustang by `eng/oracle/refresh.sh`; a test
  fails when the writers' output drifts from them, and `RAITUNG_UPDATE_CORPORA=1` rewrites them**: the
  KoSIT verdicts (all "accept") are then checked in and checked without Docker and without the CEN rules, which
  closes the M3 gap that no written document had been judged by the KoSIT validator.
- **The XRechnung samples live in their own shared file (`XRechnungInvoices`), not in `TestInvoices.Generated`**:
  those are the Factur-X EN 16931 samples of the PDF and Mustang tests; an XRechnung hybrid is tested on its own.
- **`Full` is not an XRechnung sample**: its payment means 58 with card and mandate breaks BR-DE-23-b and its
  Leitweg-ID has wrong check digits; `XRechnungInvoices.Full` covers the rich case instead (SEPA direct debit with
  payee, cash discount terms, attachment, Leitweg-ID with letters).
- **Corpus documents written by others must read and, rewritten, keep their verdict: all of the XRechnung test suite
  and the CEN examples; for the rule test data, random and mutated documents a valid document must stay valid and
  any other may fail with `InvoiceReadException` only**: those corpora break the XSD or required terms on purpose,
  and a rewrite drops some errors (duplicate elements) by construction.
- **The UBL corpus verdict comparison includes XRechnung extension invoices, and targeted tests compare
  the original and rewritten extension fields in XML** because an invoice can still validate after losing data.
- **The conformance gate embeds the three XRechnung samples as CII hybrids (`xrechnung.xml`, conformance level
  XRECHNUNG) next to the Factur-X ones**: veraPDF and Mustang 2.26.0 (which applies its XRechnung rules) pass them,
  and the validator finds them valid with the CEN rules; no change to `Raitung.Pdf` was needed, the profile
  data of M1 already carried the file name.
- **The CII and UBL twins of the XRechnung test suite (`*_uncefact.xml`, `*_ubl.xml`) were compared once, not in a
  test**: they differ in content, so equality is not a property of the suite. The differences inspected were all in
  the files, none in the binding: buyer name and trading name swapped, seller identifiers, payee legal registration
  and a second preceding invoice present in one file only (01.01), city and post code exchanged in UBL (03.06a), a
  contact as department in CII and as person in UBL (01.03), a base quantity on one more line in UBL (01.02), a
  rounding amount of 0 only in CII (02.02a); the rest (01.21a, 02.01a-cvd, 01.20a) differ in values the same way.

### AOT sample

- **The AOT sample writes its invoice also as an XRechnung in UBL (`<name>-xrechnung-ubl.xml`), checks it with
  `XRechnungInvoice.Check`, reads it back and validates it; the CEN rules come from `RAITUNG_CEN_RULES`, which
  `just publish-sample` sets when `.tools/rules/cen-1.3.16` exists**: with the rules it must be valid; without them
  "not checkable (rules not supplied)" with no error or warning is accepted, since the rules cannot be bundled.

### Fixes in earlier milestones found by M4

- **The CII writer writes the VAT point date (BT-7) on the first VAT breakdown only**: CII-SR-461 (fatal) allows one
  `ram:TaxPointDate`; M1 wrote it on every breakdown, which the credit note twin of the full sample exposed when the
  CII and UBL verdicts of the same model were compared.

## Before the first release

- **The library is named Raitung, not Rechnungswerk.** The working title was already used by several German
  e-invoicing products and companies; Raitung was free on NuGet, npm, PyPI and GitHub and had no match in TMview
  or the WIPO Global Brand Database. Packages, namespaces, assemblies, resource names and the `RAITUNG_*` test
  variables all carry the new name. (user)

## After the first prerelease

### Package split and versions

- **PDF validation is its own package, `Raitung.Validation.Pdf`, so that `Raitung.Validation` carries no PdfPig
  dependency and can be released as stable.** The two `ValidatePdf` methods are extension methods on
  `InvoiceValidator` in the namespace `Raitung.Validation`, so `validator.ValidatePdf(pdf)` compiles unchanged once
  the caller references the new package. Callers must add that reference; the break is accepted while the version is
  an alpha. (user)
- **`Raitung.Validation.Pdf` builds its failure reports from the public report types; there is no
  `InternalsVisibleTo` from `Raitung.Validation` to it.** The two packages may be versioned separately, and internal
  coupling across packages fails at run time. A test fails if the `Raitung.Validation` assembly references
  `Raitung.Pdf` or PdfPig.
- **All six packages share `VersionPrefix`; `Raitung.Pdf` and `Raitung.Validation.Pdf` take their prerelease
  suffix from `PdfVersionSuffix`, the other four from `VersionSuffix`.** NuGet refuses a stable package that depends
  on a prerelease one, so the suffixes must be separable: clearing `VersionSuffix` releases the four packages as
  stable while the two PDF-dependent ones stay prereleases until PdfPig ships a stable version (since the switch to
  Blattkern: until Blattkern does). A release tag names
  the version of the core packages. `eng/test_packages.py` checks every package against its own version, every
  `Raitung*` dependency against the version of the package it names, and that no stable package has a prerelease
  dependency. (user)

- **Embed the same mole icon in every NuGet package** so the Raitung libraries are recognisable even on offline feeds.

### PDF consistency check: print forms and matching

These amend the tables of "Print forms and matching" in the technical spec of issue #10.

- **A complete invoice number (BT-1) may span consecutive visible lines on one page.** Long document numbers
  can wrap even in a full-width header. Matching keeps the identifier boundaries at both ends and follows each
  continuation within the same column so that adjacent table rows cannot supply unrelated pieces of BT-1.
  The text runs on either side of the wrap must overlap horizontally, and their baselines must be
  at most two font sizes apart. Dates, VAT identifiers, IBANs and totals use
  individual lines so neighbouring rows remain distinct.

- **For the amount's "no digit before, also not across a separator" rule, only `.`, `,` and `'` count as
  separators, not a space.** Table rows put amounts next to each other with one space (`1.000,00 190,00 1.190,00`),
  and these must be found; the cost is that `11 190,00` also matches 190.00. (user)
- **A VAT ID candidate has an upper-case letter where the invoice's value has a letter and a digit where it has a
  digit; VAT IDs and IBANs are matched and found in upper case only.** Otherwise a capitalised word such as
  `DEUTSCHLAND` is a candidate for `DE123456789` and is reported as a mismatch. (user)
- **The forms go beyond the spec's lists: `,-` with every grouping that goes with a decimal comma (`1190,-`,
  `1 190,-`, `1'190,-`), the forms with a month name with a two-digit day (`03. Dezember 2026`, `03 December 2026`,
  `December 03, 2026`), and `Dec 3, 2026`, `3.12.26`, `3/12/2026` and `12/3/2026`.** These are common ways of
  printing the same values. (user)
- **Abbreviated month names are the CLDR ones, kept as constants:** German `Jan.`, `Feb.`, `März`, `Apr.`, `Mai`,
  `Juni`, `Juli`, `Aug.`, `Sept.`, `Okt.`, `Nov.`, `Dez.`; English `Jan` to `Dec` without a dot. They are what
  .NET would print with culture data, without depending on it. (user)
- **Where an IBAN candidate could end at more than one space, the longest run that passes the check is taken.**
  The run after an IBAN can continue into `BIC ...`; a shorter or longer run passes mod 97 only by chance (1 in 97).
  A run of 15 or more characters does not continue into a group that starts with two letters and two digits, so two
  IBANs separated by one space are two candidates, not one run that may pass by chance.
- **An unpadded date (`3.12.2026`) has both day and month unpadded (`3.5.2026`); `3.05.2026` is not a form.** This
  is how unpadded dates are usually printed, and it keeps the list short.
- **Month names are compared case-sensitively.** Invoices print them capitalised; the normalisation does not fold
  case.
- **An amount with more than two decimals is rounded half away from zero before its forms are built.** EN 16931
  amounts have at most two decimals; a renderer would print the rounded value.
- **The functions are hand-written scanners, not regular expressions.** The forms depend on the value, so a
  `[GeneratedRegex]` cannot express them, and regular expressions built at run time are not wanted.

### PDF consistency check: page text

These settle what the "Text extraction" section of the technical spec of issue #10 leaves open. The two readability
thresholds and the rule for image-only pages are recorded with the check itself.

- **Lines are built from the visible letters by Raitung's own grouping, not by `Page.GetWords()`: letters whose
  baselines differ by at most 0.2 of the font size form a line, and a gap wider than 0.15 of the font size becomes
  one space.** `GetWords()` also groups invisible letters, returns words rather than lines, and decides by PdfPig's
  own rules, which may change with a nightly build; the own grouping takes the visible letters only and keeps both
  numbers named and tested. (Since the switch to Blattkern, the reader gets positioned glyphs only; the grouping is
  unchanged.) Lines are at least
  a font size apart, so 0.2 does not merge them. A space in Lato Bold is 0.243 of the font size and kerning moves
  letters closer, so 0.15 finds the spaces without splitting words. A missed space joins a value to its label, and an
  extra space splits an amount; both make a value not found. (user)
- **One control character, U+FFFD or private-use character makes the whole letter unreliable, and the letter
  counts once.** A glyph can stand for several characters (a ligature); counting such a letter as unreliable leans
  towards "not checkable", never towards comparing untrusted text. (user)
- **When several readability results apply, the first wins: page not readable, then no text, then unreliable
  text.** A page that was not read at all is the most basic reason, and with fewer than 20 letters a share of
  unreliable ones says little. (user)
- **The reader returns its lines normalised with `TextNormalization.Normalize`.** Every caller searches them with
  the matching functions, which need normalised text; normalising once in the reader means no caller can forget it.
  (user)
- **The 10 % rule for unreliable text is kept as specified for now.** The carrier with `/ToUnicode` removed reaches
  18.2 %, but 34 of its 48 unreliable letters are spaces (the subset font's space glyph has code 2); without them
  the share is 6.1 %. A generator that places words without drawing spaces can therefore pass as readable, and the
  comparison then reports values as not found. The sample files of Task 5 decide whether a check of the fonts (a
  `Type0` font with `Identity-H` and no `/ToUnicode`) is needed. (user) *Amended by the glyph evidence rule below.*
- **A missing warning-tier value with any visible unmapped glyph makes the comparison
  `NotCheckable/UnreliableText`, even below 10 %.** An unresolved Identity-H code or simple-font encoding
  difference can hide the differing character or extend a seemingly complete invoice number. A mapped printing
  elsewhere can establish the value. With no mapped match,
  even a different visible IBAN or VAT identifier cannot establish that the expected one is absent.
- **Keep readable matches and different identifiers when a visible glyph cannot be decoded.** A positive
  observation survives a gap. Report the affected pages even on success and use `Unresolved` in place of
  `NotFound` for any unconfirmed value, including information fields, since a gap may hide it.
- **A page whose reading throws is reported as not readable, and this is tested by a page reader that throws.**
  With lenient parsing, PdfPig returns an empty page for broken content (a damaged Flate stream, garbage operators,
  a form that draws itself, a broken font) instead of throwing, so no generated PDF triggers the path. Such a page
  reads as a page without text. (user) *Superseded by the switch to Blattkern: a page is not readable when
  Blattkern's page evidence carries an error for it, and the test gives the reader such a page.*
- **The crop box test uses the page as displayed: from (0, 0) to `Page.Width` × `Page.Height`.** PdfPig places
  letters relative to the crop box's lower-left corner after the page's rotation, while `Page.CropBox` is in the
  unrotated space of the page. For the same reason, text that `/Rotate` turns away from horizontal is not visible.
  *Since the switch to Blattkern, the crop box is Blattkern's displayed crop rectangle, in the same coordinates as its
  glyphs; the rule is unchanged.*

### PDF consistency check: the check

These record the decisions of the technical spec of issue #10 that the check implements, and the answers to the open
questions of its implementation plan (issue #13).

- **The check lives in `Raitung.Pdf` as `HybridPdf.CheckConsistency`, with its own report types
  (`PdfConsistencyReport`, `PdfConsistencyCheck` and three enums), not in `InvoiceValidationReport`.** It needs
  the PDF library and the invoice model, not the validator; `Raitung.Validation` stays untouched, so its verdicts cannot change
  and it stays releasable as stable. (D1, user)
- **There is no combined call on the validator in this version.** A caller runs `validator.ValidatePdf(pdf)` and
  `HybridPdf.CheckConsistency(pdf)`; a host combines the two results. The two answer different questions (is the XML
  valid, does the PDF show it), and a wrapper report on the validator would make `Raitung.Validation.Pdf`'s public
  API depend on a check whose rules may still change after Task 5. (D2, user)
- **The invoice number (BT-1), the seller VAT identifier (BT-31), the IBAN (BT-84) and the total with VAT (BT-112)
  are warnings; the dates (BT-2, BT-9), the buyer VAT identifier (BT-48) and the other totals (BT-109, BT-110,
  BT-115) are information. BT-112 is a warning only when the currency (BT-5) is EUR.** These are the values a
  reader acts on; dates and partial totals are printed in too many ways, and amounts in other currencies in too many
  formats, to warn without measuring the false-positive rate first (Task 5). (D3, user)
- **Invisible text (rendering mode 3 or 7) is ignored, so a scan with a text layer is not checkable.** The check
  compares what a person sees; reading an OCR layer would report its recognition errors as mismatches. (D4, user)
- **Findings are identified as `PDF-<term>-NOTFOUND`, `PDF-<term>-MISMATCH` or `PDF-<term>-UNRESOLVED`.**
  The identifier says the field and the outcome without a lookup table. (D5, user)
- **`ZUGFeRD/corpus` (pinned to commit `02d4b568`, the 104 PDFs of `XML-Rechnung/FX/` and `ZUGFeRDv2/correct/`) is
  the public hybrid sample corpus for false-positive measurement.** `eng/fetch-test-inputs.sh` copies only those PDFs
  into `.tools/corpora/hybrid-samples/`, so unrelated PEPPOL XMLs and `fail/`, `ZUGFeRDv1/` and `unstructured/` files
  stay out of `.tools/`. The repository's licence is Apache-2.0, but the FeRD samples carry FeRD's own usage terms, so
  none of the PDFs is committed. Each PDF's status, not-checkable reason and finding IDs are committed in
  `tests/Raitung.Pdf.Tests/Expected/hybrid-samples.tsv` (rewritten by `just update-hybrid-samples`), so a rule change
  that adds or drops a finding shows up, not only a changed status. (D6, user)
- **The hybrid samples are pinned by the SHA-256 of every PDF (`eng/hybrid-samples.sha256`), not of the archive.**
  GitHub keeps the file contents of a commit archive, but may change its bytes (with six months' notice); a pinned
  archive hash would then break every CI run. The fetched folder records the manifest's hash, so a changed selection
  is fetched again.
- **Whole amounts are also found as `1.190,-` and `1.190,–`; a bare `1190` is not.** A bare number also matches
  post codes and quantities. (D7, user)
- **The text is not checkable with fewer than 20 visible letters (`PageTextReader.MinimumVisibleLetters`), or when
  more than 10 % of them are unreliable (`PageTextReader.UnreliableLetterPercent`).** Twenty letters are less than
  any invoice prints, so fewer means the text is not there (a scan, outlines); without a Unicode mapping a large share
  of the letters comes out as control characters, while a correct PDF has none. Both are named constants with tests;
  the margin of the 10 % rule is recorded under "PDF consistency check: page text". (user)
- **When a warning-tier check is not `Found`, `Mismatch` included, and the document has a page with an image and no
  visible letter, the report is `NotCheckable` with `NoText`; the checks are kept.** The value may stand on the page
  that cannot be read, so the check cannot claim it is missing. A mismatch counts too, as the spec says. (user)
- **A page with neither visible letters nor images does not count as image-only.** PdfPig reads a damaged page as an
  empty one (since the switch to Blattkern, a page Blattkern cannot read is reported as not readable; whether every
  damaged page is detected was not checked, so the limit stays), but a blank page, text converted to outlines,
  all-invisible text and a page turned by `/Rotate` look the same, and the reader cannot tell them apart. They are compared like any other page, so a value printed only there
  is reported as not found; this is a documented limit. (user)
- **When several reasons apply, the invoice reasons come first: `NoInvoice`, `AmbiguousInvoice`, `InvoiceNotReadable`, then
  `TextExtractionNotPermitted`, `PageNotReadable`, `NoText`, `UnreliableText` (in the order of "page text"), then the image-only rule.** Without
  an invoice the PDF is not a hybrid invoice, whatever its text; the text is then not read at all. (user)
- **BT-84 is one check over all IBANs of the credit transfers; its `XmlValue` lists them, separated by `", "`.** One
  check per field keeps the report's order; with one IBAN, the usual case, it is the IBAN itself. (user)
- **When the comparison ran and the document has image-only pages, a notice names them, whatever the status.** A
  `Consistent` report would otherwise hide that part of the PDF was not compared. Under the image-only rule the one
  notice gives both the reason and the pages. (user)
- **The own values that never make a mismatch are BT-31, BT-48 and BT-63 for the seller VAT identifier, and every
  credit transfer IBAN and the debited account (BT-91) for the IBAN.** These are printed on invoices next to the
  seller's own values without being a disagreement.
- **`XmlValue` is the value as the model holds it, formatted with the invariant culture: strings unchanged, dates as
  `yyyy-MM-dd`, amounts with the model's own decimals (`1190.00`, `119`).** It shows what the XML says, not one of
  the print forms. A string that is empty or white space counts as absent, and its field is not listed: it cannot be
  printed.
- **The check compares the invoice read back from the attachment with `CiiReader`, and opens the PDF once for both
  the attachment and the text.** It compares the PDF with its own XML; `Extract` keeps its behaviour.
- **The test PDFs of the check are rendered with QuestPDF from an `Invoice`, in a German and an English style, with
  every value in its own full-width block and no-break spaces inside values.** The reader joins a baseline across the
  page, so a neighbouring column could change what a value reads as; the no-break spaces keep QuestPDF from wrapping
  inside a value. A wrong value is printed by rendering a changed copy of the invoice while the unchanged invoice is
  embedded.

### PDF backend: Blattkern

- **Qualify Blattkern upgrades independently of upstream releases.** Keeping the tested pin until Raitung needs a change preserves reproducible output and lets both projects ship independently.
- **Accept later Blattkern patches, from the tested version up to the next minor.** Blattkern's patch releases keep its API and limits, so callers can take a fix without waiting for a Raitung release. NuGet still restores the tested version by default. This replaces the exact pins below. (user)
- **Report findings and font statuses of a later Blattkern patch as `Unreadable` and `UnsupportedFont`.** Patches can add values, and a carrier with an unknown problem must be refused with a reason instead of an `ArgumentException`. Repairs are not tried on it, because nobody has checked them against that problem.
- **Require at least [Blattkern 0.12.2](blattkern-0.12.2.md) after Raitung 2.1.0.** Creating a hybrid PDF failed in the browser, because .NET has no MD5 there.
- **Pin both PDF packages to [Blattkern 0.12.1](blattkern-0.12.1.md) from Raitung 2.0.0.** Senders often restrict an invoice PDF without a password to open it, and the older pin read only one kind of that encryption. It also opens PDFs from ZUGFeRD-csharp, which leaves out the checksum after the compressed invoice. (user)
- **A PDF that forbids copying its text is not checkable instead of an error.** Its invoice stays readable, and the caller still gets the name of the attachment.
- **Raitung takes no password for a PDF.** No caller has asked for it, and it would need a new parameter on every reading method.
- **Keep the partial page evidence of [Blattkern 0.8.1](blattkern-0.8.1.md).** Opt into partial page evidence only during consistency checks so malformed Unicode destinations preserve surrounding text and the position of each gap.
- **Use [Blattkern 0.8.0's report support](blattkern-0.8.0.md).** Apps can generate PDF/A-3b reports and embed invoices in the same process without overriding either package's dependency constraint.
- **Limit the Blattkern filter to Dependabot version updates.** An explicit [target branch](versioning.md#pdf-engine-upgrades) leaves security fixes eligible while maintainers choose when to evaluate an upgrade.
- **Keep PDF operations behind internal adapters.** Raitung can test invoice policy independently of the engine without committing callers to a public provider API.
- **Give each file specification one document-local identity and a bounded payload reader.** Aliases count once, equal names can compete and a failed read cannot select another invoice.

- **Use the caller's font resolver as the opt-in to TrueType embedding.** This makes the font bytes reproducible across hosts and leaves the licence decision with the caller.
- **Verify [Regular and Bold aliases](blattkern-0.7.0.md) against the supplied face.** This preserves the original resolver key and separate name, encoding, mapping and width diagnostics.
- **Map repair permissions and reports by name.** Raitung owns the published bits, so a change to an engine enum cannot grant a new permission or mislabel a repair.
- **Use one per-document parser limit for pre-flight and writing.** This lets callers process a known large carrier while other calls retain Blattkern's default.
- **Use Blattkern’s incremental repair report and recheck the effective carrier before embedding.**
  Findings of the same kind can require different fixes, and a shared action can remain live after one use is
  removed. The caller therefore gets an empty pre-flight result only when the selected changes resolve every
  finding. On failure it gets the original diagnostics together with any new ones.
- **Skip image and print-flag repair when pre-flight finds no corresponding problem.** This avoids copying the carrier on a no-op. Action repair still runs when selected because it can remove additional actions from an otherwise accepted annotation.
- **Supersede each changed object in the appended revision.** veraPDF accepts the earlier version of a repaired
  object when the latest cross-reference points to the replacement. It can still flag an unreachable object
  whose cross-reference remains current, so Blattkern retires an indirect action that has lost its last use
  and includes that change in the report. [Blattkern 0.5.0 repair evidence](https://github.com/dariuszparys/blattkern/releases/tag/v0.5.0)

- **`Raitung.Pdf` reads and writes PDFs with Blattkern `0.2.0-alpha.2`, not PdfPig.** Blattkern is the author's own
  Apache-2.0, dependency-free, Native AOT-compatible PDF library, built for what Raitung needs: embedded files,
  associated files, catalog XMP, incremental updates, a PDF/A-3 carrier inspection and positioned glyphs. PdfPig was
  pinned to a nightly because the incremental-update support was not in a stable release (issue #8). (user)
- **Blattkern stays a package of its own and is not embedded in Raitung.** It has its own release cycle, tests and
  spec, and other code can use it. (user)
- **Blattkern is referenced with an exact version range, `[0.2.0-alpha.2]`, as PdfPig was.** Its API can change in
  any prerelease, so every update is a deliberate, tested step: Dependabot leaves it out of the grouped update, the
  conformance job checks it, and `eng/test_packages.py` checks the packed range and that no package depends on
  PdfPig. `Raitung.Pdf` and `Raitung.Validation.Pdf` stay prereleases while Blattkern is one.
- **Raitung keeps the invoice semantics; Blattkern does the PDF work.** Raitung chooses the invoice among the
  embedded files (the only one, or the one that the XMP names), builds and merges the XMP, chooses the profile,
  file name, relationship and timestamp, supplies the fallback sRGB profile, groups glyphs into lines and compares the
  text. The adapters in `src/Raitung.Pdf/Internal` (`ExtractionAdapter`, `PreflightAdapter`, `WriterAdapter`,
  `PageTextReader`) are the only code that calls Blattkern.
- **Reading accepts encrypted PDFs with an empty user password** (`OpenReadOnlyWithEmptyPassword`; since
  [Raitung 2.0.0](blattkern-0.12.1.md) RC4, AES-128 and AES-256, before that AES-256 only). Extraction, the pre-flight check and the consistency check therefore read such a PDF;
  the pre-flight check still reports it as `Encrypted`, as PDF/A forbids encryption.
- **The stream overloads refuse a PDF above 512 MiB and invoice XML above 64 MiB before buffering it**
  (`PdfStreamInput`); a seekable stream is refused by its length without being read. Refusing early bounds the
  memory a caller's stream can take. A `MemoryStream` at
  position 0 is still copied without moving its position, as before. `Raitung.Validation.Pdf` links the same file
  rather than seeing internals of `Raitung.Pdf`.
- **A signed carrier is rejected by the pre-flight check as `DigitallySigned`; a linearized carrier gets an ordinary
  update.** A certification signature, a document timestamp or a signed signature field in any revision (or a
  signature status that cannot be established) means an appended update would alter a signed document, so Blattkern
  refuses to write it and its carrier inspection reports it; `Check` and `Create` therefore reject it before writing.
  A linearized carrier is updated like any other: the result is valid but no longer linearized, which PDF/A-3 does not
  require. The PdfPig-based writer appended to both, so a signed carrier is the one case it accepted and Raitung now
  rejects. Blattkern 0.2.0-alpha.1 refused both only at the write, which is why the pin is 0.2.0-alpha.2. (user)
- **Nine malformed or over-limit test inputs are refused where PdfPig read them** (bad object-stream slots, a freed
  object shadowing a live one, conflicting hybrid cross-references, cyclic name trees and revision chains, too many
  revisions, a short cross-reference stream, a name tree deeper than 64 levels, a missing final `%%EOF`). Each is
  refused with a `HybridPdfException` (or a format error from `ValidatePdf`) that names the cause; the pre-flight
  check reports the short cross-reference stream as `Damaged`, and it still accepts the freed-object case. Blattkern's
  comparison against the PdfPig-based implementation lists them in its `integration/README.md`.
- **The AOT sample embeds a blank one-page carrier (`carrier.pdf`, from Blattkern's test fixtures) instead of drawing
  one with PdfPig.** The published sample then needs no PDF generator, and with a fixed carrier its hybrid PDF is
  reproducible.

### Continuous integration

- **Qualify packed hybrids with each release's Mustang and inspect the catalog and pages separately.**
  The releases share XMP and BT-24, and a passing XML verdict can hide a mismatched PDF.
- **Skip the test jobs when no code or project file changes.** Markdown (also `README.md`, which the packages only
  copy), agent files, images and repository settings can't change a result. The exceptions are listed in `ci.yml`, so
  an unknown file runs everything. Keeping the two required checks under their existing names lets GitHub record them
  as skipped without blocking the merge. A release tag always runs every check.

### Stable package versions

- **Check public APIs against the previous stable packages in the same major version.** This catches
  breaks in existing calls that tests compiled against the new APIs can miss. See
  [Versioning and support](versioning.md).

- **Release a major version only on the maintainer's explicit decision, a minor at most about once a month and a patch
  only for fixes.** Raitung went from 1.0.0 to 2.0.0 in about three weeks, often with one release per feature, and
  that was too fast. The cost: new features reach NuGet later. (user)
- **Raitung 1.5.2 pins both PDF packages to Blattkern `[0.6.4]`.** This keeps the producer compatibility fixes
  and [rejects padding incompatible with an incremental PDF/A-3 update](blattkern-0.6.4.md).
- **Check Mustang's PDF and XML verdicts separately.** Mustang 2.26.0 can report overall success for an invalid PDF.
- **Keep `AlreadyHybridInvoice` for a readable invoice on an unsupported carrier.** The original attachment still rules out a second invoice.
- **Raitung 1.5.1 pins both PDF packages to Blattkern `[0.6.2]`.** One backend keeps rendering and attachment on the
  [same tested version](blattkern-0.6.2.md) and detects visible pattern text even after invisible OCR text.
- **Raitung 1.5.0 pins the carrier repairs to Blattkern `[0.5.1]`.** Its field-tree traversal preserves page resources during action
  removal, and font inspection and embedding agree on the characters shown and their PDF encoding.

- **Raitung 1.0.0 pins Blattkern to `[0.2.0]`.** All six packages can share a stable version, and consumers
  restore the same PDF backend that passed the invoice conformance checks.
- **Raitung 1.1.0 pins Blattkern to `[0.3.0]`.** Consumers get the same stream decoding behavior exercised by the
  hybrid invoice corpus and conformance checks.

### A4 invoice renderer

- **Compare every qualification page with a reviewed raster.** A valid invoice can still have a layout error.
  Match only numeric page suffixes so documents with a shared filename prefix keep separate fixtures.
- **Project display rows directly from the supplied invoice before page layout.** Keeping each value with its source
  and its line, VAT row or account lets layout use the same stored amounts and text as the embedded CII.
  See the [document and payment fields](rendering-document-fields.md) and [financial fields](rendering-financial-fields.md).
- **Reject an overlength card number before layout and report only its field path**, so a full card number cannot reach
  the printable row or the diagnostic through BT-87.
- **Ship the A4 template and its pinned Lato Regular font in the optional `Raitung.Pdf.Rendering` package.**
  Blattkern `[0.4.0]` measures and draws the same font on every host, including Native AOT without installed fonts.
- **Pass the supplied invoice and an explicit timestamp to `HybridPdf.Create`.** The visible rows and the CII
  use the same stored values. Midnight UTC on the issue date makes the default as reproducible as an explicit timestamp.
- **Use the postal address, subject, items, totals and payment details as the reading order.** A recipient can
  identify the document, check how the amount due was calculated and then find the details for settlement.
  The first-page address window follows the dimensions in the
  [Deutsche Post Form B diagram, page 8](https://www.deutschepost.de/dam/dpag/images/P_p/postschule/unterrichtsmaterialien/dp-post-und-schule-themenheft-geschaeftsbriefe-022021.pdf#page=8).
- **Fit the complete recipient address before adding the optional return address.** A wrapped name or extra street
  line can otherwise push the destination country below the envelope window.
- **Keep a wrapped invoice number on one page whenever it fits.** The PDF consistency check reads BT-1 within a
  single page, including when a long seller letterhead leaves too little room for the subject.

## Incoming invoice processing

- **Use the same XMP selector for opening, extraction, validation and visible-text checks.** The `WithXmp` methods
  return the selected or competing names alongside the same report.
- **Detect the container separately from the XML root and BT-24.** A PDF signature cannot establish the
  presence of an invoice. A forward-only XML scan checks well-formedness without requiring the model or rules.
- **Use `InvoiceXmlSyntax` in the optional documents package.** Its values mirror the validator's syntax
  names without requiring the validation assembly or creating a naming conflict when both are imported.
- **Keep incoming invoices in the optional `Raitung.Documents` package.** Only importers that choose this
  entry point need both XML readers and PDF extraction. The existing model and XML validator stay independent of PDF.
- **Keep the original XML and defer model reading.** A missing model field must leave the bytes available
  for validation. Owning the XML lets the caller release the stream or reuse the input array immediately.
- **Count upload and decoded XML bytes separately.** A compressed attachment can expand far beyond
  the PDF size or a claimed stream length. Both sync and async reads share the same bounded buffer.
- **Limit incoming XML nesting to 256 elements.** The XML reader retains state at each level, so a
  small input with extreme nesting can consume far more memory than the byte limit suggests.
- **Keep PDF limits and cancellation on the existing XMP path.** A bounded destination stops ordinary
  decodes early. The engine's embedded-file reader resolves external and distinct Unicode payloads
  under its own ceiling, followed by the caller's byte check.
- **Inspect BG-24 on demand and identify files by position in the selected XML.** This keeps duplicate
  names distinct and lets callers decode one bounded file even if a sibling or the invoice model is invalid.
- **Qualify incoming invoices with a separate NuGet consumer under JIT and offline Native AOT.** Comparing
  restored package hashes prevents a cached release with the same version from hiding a packaging error.
- **In EXTENDED, read only the price group without a type code as the applied price.** Factur-X 1.10 repeats
  the gross and net price groups for variations, so taking the last group can replace BT-146 with a variation.
- **Check Factur-X 1.10 receipt with synthetic fixtures and the schemas and rules from the pinned Mustang JAR.**
  No official example uses a structure that only 1.10 allows. The JAR checksum makes the check repeatable.
- **Pin the official Factur-X 1.10 examples by file, and import them from a package the user downloads.**
  FeRD asks for a registration, so no script can fetch them. Both language editions hold the same files.
- **Pin the French Factur-X 1.10 examples as a second local corpus, imported from a zip file or a folder.**
  They add sub-line cases that the ZUGFeRD 2.6 examples lack. Browsers unpack the download, so a folder is accepted.
- **Let the caller select the Factur-X release, because both releases use the same specification identifiers.**
  Without a selection the checks apply 1.10 and the writers use 1.09.2 (user). 1.10 applies from 4 January 2027 and
  FeRD asks receivers to switch first. The generated 1.09.2 test invoices are valid with both releases, while a
  receiver that still checks with 1.09.2 can reject 1.10 output.
- **Select the Factur-X release in `InvoiceValidatorOptions`, not with a second set of scenarios.** A release
  replaces the schema, rules and code lists of all five profiles, and scenarios are matched by the identifier alone.
- **Define `FacturXRelease` in the core package.** The profile schemas live there, and `CiiSchemaValidator` needs
  the release for a schema check without `Raitung.Validation`.
- **Report the Factur-X 1.10 rule set as version `1.10.0`.** The published rule files declare this version.
- **Keep Mustang-CLI 2.26.0 as the reference for 1.09.2 next to 2.27.0 for 1.10.** The 2.27.0 JAR holds the 1.10
  files only, so it cannot reproduce a 1.09.2 verdict.
- **Record the Factur-X 1.10 reference results as oracle corpora of their own.** The existing expectation files
  stay unchanged byte for byte, which shows that the earlier results are still reproducible.
- **Skip corpora requiring Mustang verdicts by default with `--no-mustang` and reject explicit requests for them.**
  This keeps the remaining corpora refreshable without writing incomplete expectations.
- **Check the Factur-X 1.10 fixtures and examples through `InvoiceValidator` with the release selected.** The
  earlier check counted only rules that failed to evaluate, so it missed an invalid line status code in a fixture.
- **Report VAT sign and inclusion contradictions separately from XML rules.** A passing rule
  can compare absolute amounts or accept a gross total equal to net while VAT is present.

## Writing CII

- **Stage the UTF-8 blocks emitted by `XmlWriter` before writing to the destination.** A late failure leaves
  even a forward-only stream untouched. Only `ToBytes` needs a contiguous result.
- **Encode attachments directly through `XmlWriter.WriteBase64`.** This avoids allocating a second copy of
  the encoded document as a UTF-16 string while the UTF-8 blocks are held in memory.

## Factur-X EXTENDED pricing

- **Use the existing `FacturXRelease` for CII output.** Both releases share BT-24, so an explicit selection
  enables D25A-1 fields and omission of the empty header delivery while existing calls keep D22B output.
- **Keep the applied prices and one plain discount on their existing properties.** Independent ordered
  variations and adjustments preserve repeated values without changing how existing callers obtain BT-146.
- **Emit the applied price first.** Mustang 2.27.0 can use the first group in its extra arithmetic check
  even though the published rules identify the applied group by the absence of a type code.
- **Use the profile to interpret overlapping elements.** D16B price types, line status and logistics data
  have different semantics. Only out-of-order lines and settlements need buffering until BT-24 is available.
- **Fail on unrepresentable price data and lossy targets.** Guessing a price basis, selecting the last VAT
  assignment or rounding an input decimal can change the amount the recipient processes.
- **Separate price checks from both writing and XML validation.** The published rules omit informational
  arithmetic relationships. An individual amount including VAT does not select the complete calculation method.
- **Round the price product only at the specified step.** Scaled integers from the .NET runtime avoid a
  second rounding when intermediate products or divisions exceed the precision of `decimal`.
- **Distinguish exemption groups when needed.** Under BR-FXEXT-X-08b two breakdowns can share a category
  and rate. Matching the reason text and code prevents carrying BT-X-629 into the wrong group.
- **Offer EXTENDED line and charge checks independently of VAT-inclusive pricing.** Both releases
  exclude subtotals and include logistics fees even when a sender supplies only net amounts.

## Invoice calculation and reconciliation

- **Keep the selling quote separate from BT-148 and the net-price calculator.** The checkout price
  includes VAT after item discounts. A line comparison cannot settle VAT rounding for a whole group.
- **Default derived BT-146 to eight decimal places, with an explicit precision option.** It matches
  our EXTENDED example and avoids long repeating decimals that some XML processors reject.
- **Allocate fixed net adjustments by the largest remainder on exact cents.** An explicit set of
  eligible groups and a stable category and rate tie-break prevent order-dependent penny differences.
- **Record steps at the calculator's own rounding and VAT assignment points.** Reconstructing the
  calculation from the final invoice would lose intermediate prices and allocation history.
- **Compare stored amounts directly with the trace and keep checkout evidence optional.** A rounding
  explanation needs the original price because a discount error can produce the same one-cent gap.

### Checking the totals against a model

The [evidence page](totals-evidence.md) lists what is proved, compared, tested and assumed.

- **Compare the calculator with one executable Dafny model of BR-CO-10 to BR-CO-17 (`tests/reference/`), and don't prove
  the compiled code.** Its main methods hold about 2,500 bytes of IL, much of it calls into LINQ and `BigInteger`.
  A proof would have to trust a model of those and follow every refactoring, while a comparison of results only
  depends on the public API. The IL translators of the earlier experiment are retired without a replay.
- **The proofs cover the model and the comparison covers samples.** The proofs show that `Calculate` follows the
  eight rules and those of the VAT breakdown and that the rules allow no other result, for any number of lines, groups and amounts. Agreement with the C#
  code is only shown for the cases that ran.
- **The model sorts lines, allowances and charges into VAT groups itself.** Correct totals don't show that an amount is
  in the right group: two lines can change places without changing the net total, or any total if their rates are equal.
  The proofs show that every amount counts in exactly one group and that the taxable amount of a
  group doesn't depend on the order of the amounts. The order of the groups themselves is not compared.
- **The model takes rounded line amounts and their category and rate as given.** It doesn't check how BT-131 is
  calculated, whether a profile permits a rate, or third-party payments.
- **Test the EXTENDED profile with the same expected results.** A charge that becomes a logistics fee must give the same totals,
  and a subtotal or information line must not change any.
- **The model rounds halves away from zero and has no tolerance.** BR-CO-17 accepts a deviation of up to one currency
  unit, so passing the published rule does not show that a tax amount is right to the cent.
- **Keep arithmetic counterexamples apart from validation verdicts.** The published rules have alternatives and tolerances, so
  an amount can be wrong and valid, or right and invalid. The [table](totals-evidence.md#where-the-checks-disagree) records both.
  A counterexample from the model or a solver alone never changes an expected verdict or a claim about the standard.
- **Commit the model's results and keep Dafny out of the build.** The tests read `invoice-totals.txt` and fail if it
  doesn't belong to the current model. Only `just totals-reference` and `just update-totals-reference` need Dafny.

## Invoice fidelity and conversion

- **Refer to model fields by term and zero-based property path on each side.** Reordered lines can move a
  value without changing it, and diagnostics can identify an account without printing it.
- **Match lines, VAT breakdowns and multiple payment accounts only by unique keys.** An ambiguous
  occurrence needs review because pairing by position can attribute a correction to the wrong item.
- **Inspect source XML against the returned model in the documents package.** A write/read comparison
  would attribute writer changes to import and miss data absent from the model. Unmapped content stays explicit.
- **Check the original gross and net price bases before comparing line amounts.** A shared
  model basis can hide conflicting quantities, and a document total can hide offsetting line errors.
- **Select the CII net due date (BT-9) by the structure of the payment terms, never by position, wording or the later
  date.** EXTENDED allows a discount or installment deadline next to the net one, and paying by the wrong date costs
  the discount or a late fee. A missing date asks for review, a wrong one does not.
- **Take BT-20 from the same term as BT-9 and leave out a text that is not unique.** The text of one term next to the
  date of another describes an agreement that nobody made. Joining the texts would lose the dates they refer to.
- **Outside EXTENDED, a single payment term is BT-9 and BT-20 even with a discount group.** Those profiles bind the
  terms to that element and do not define the discount.
- **Trace the UBL payment code and name independently.** The reader can keep an attribute from a later
  payment method even when it discards that method's code.
- **Consume repeated UBL elements before selecting the first value.** A short-circuited read leaves
  the XML cursor stationary and prevents an import report from ever being returned.
- **Both XML readers throw when an element handler leaves its element unread.** The loop would offer the same element
  forever, and an error shows the mistake in the first test. The source position tells equal neighbours apart.
- **Report a repeated CII value that EN 16931 allows only once, and keep reading the last one.** D16B permits the
  repetition and no rule says which occurrence counts, so taking another one would change results without making them
  more correct.
- **Assess each document reference in the role that the reader gives it.** The type code decides between tender,
  invoiced object, project and supporting document, and a rewrite keeps only that role. A different supplied code is
  reported, because the document no longer says what the supplier meant.
- **Report the ID and scheme of a displaced reference separately.** Two references can share an ID and differ only in
  the scheme. The reader's rule decides which one is kept (the last in CII, the first in UBL), so nothing is guessed.
- **Report each lost value of a CII header party, not the party.** A kept name or ID says nothing about a lost address or
  tax registration, and one warning per party would hide which of them a payment or a delivery needs.
- **Leave the field empty for a party that the model does not have.** The source path names the role. Pointing a payer to
  the buyer or an invoicer to the seller would claim that both are the same party.
- **Let the finding for a lost value cover its qualifiers.** Attributes such as `listID` and `currencyID` mean little
  without the value. An attribute that the inspector checks itself, such as the scheme of a lost party ID or BT-82,
  still has its own finding, and an unknown one stays unassessed. The end of the element name (`Amount`, `Code`, `ID`)
  tells which attributes count, because the inspector has no schema types. The `name` of an empty code is reported,
  because no other finding would show that text.
- **Report lost components and serial numbers on the item of their line.** Only EXTENDED keeps them. In another
  profile the line can agree in name, price and total while the goods can no longer be identified.
- **Keep further object references in a list beside BT-18 and BT-128, and write them in every profile.** The single property
  stays what each reader always returned, the last object in CII and the first in UBL. Refusing to write them would make an
  invoice that reads fine impossible to edit; the preview and the validation name the excess.
- **Give the line object a type code with 130 as its default.** EXTENDED permits other roles there. Writing them all as 130
  would turn another document into the invoiced object.
- **Keep the components (BG-X-1), batches and serial numbers (BG-X-84) of an item under the item, not as lines or text.**
  Components have no price or VAT. As lines they would
  enter the totals, and as text in the description they would lose their identifiers.
- **Leave `Name` or `Value` of an item attribute empty if the supplier gave only a code or a measure.** Text made from them
  would look like the supplier's own words, and a nullable constructor parameter would warn every caller.
- **Refuse the code list of an attribute in 1.09.2 output.** Its rules reject `listID`, and without the list the code can mean
  something else.
- **Use null for a quantity, net price, net amount or VAT category that a GROUP or INFORMATION line leaves out (user).** A mark
  beside a placeholder zero lets code show or add up a price of 0 without a warning. The change breaks callers of 1.9.0, which
  is acceptable while there are few, so the next release is planned as 2.0.0.
- **List the breaks on `main` in `CompatibilitySuppressions.xml` and keep the 1.9.0 baseline until the version bump.** Dropping
  the baseline now would hide every other break until the release.
- **Keep the quantity, net price and VAT category `required` although they can be null.** Every sale needs them, so leaving one
  out has to be a decision. The net amount isn't required, because the calculator supplies it.
- **Report a billed line without a net amount in the totals checks, even if the other lines add up.** Counting it as zero would
  pass an invoice that the writers refuse.
- **Refuse to write a billed line or a sub-line whose net amount is null.** Earlier versions wrote 0.00 for an amount that was
  never calculated.
- **Use null for an allowance or charge amount that nobody supplied, and refuse to calculate or write it.** It used to
  become 0.00 in a valid invoice, so the buyer would pay without the discount. A base amount with a percentage still gives
  the amount, and an explicit zero stays a zero. (user)
- **Fill in percentage amounts on headings, remarks and sub-lines only where none is stored.** The writers need them, but
  nothing else on these lines is recalculated, so a stored amount stays the supplier's.
- **Let INFORMATION lines leave out the same values as GROUP lines.** The FeRD rules require them only on a detail line.
- **Refuse to calculate a line without a quantity, a net price or a VAT category.** A default would turn a missing value
  into a free or untaxed item.
- **Keep the exchange record of EXTENDED (BG-X-41) as evidence and never calculate with it.** The supplier's rate can't be
  recovered from two rounded VAT totals, and a total that differs from it is for the supplier to explain. A record without
  its mandatory values is dropped as a whole, because writing the rest would make the invoice invalid.
- **Report a lost tax exchange record without a field and never derive its rate.** Two VAT totals give a rounded quotient,
  not the rate and date that the supplier used, and BT-5 or BT-6 would look like the place where the rate went.
- **Keep a UBL tax scheme or card network only if it differs from what the writer supplies.** `FC` and `NA` only satisfy the
  schema, so null stands for them and existing models give the same bytes.
- **Leave these two codes out of CII with a finding, and don't refuse the invoice.** The tax number and the card number arrive,
  and CII has one code for every tax registration. A refusal would stop conversions that work today.
  The PDF doesn't show them either, because it shows what its XML holds.
- **Give no import finding for the UBL placeholders `NA` (order number) and zero (discount beside a gross price).** They
  state that there is no value, and the reader takes them that way, so a finding would report a loss on lossless invoices.
  Their attributes are still checked, as on any kept value.
- **Report the payee of CII payment terms without a model field.** It is a different party from the payee of the invoice
  (BG-10), and naming that field would suggest that the kept payee is the one to pay under these terms.
- **Keep the party of a UBL creditor ID (BT-90) only if it isn't the usual one.** `CreditorIdentifierParty` is null for the
  payee or, without one, the seller, so existing models and their output stay the same.
- **Do not report the UBL creditor ID (BT-90) for its place.** Seller and payee are two places for one term. Only an ID
  that the reader passes over is reported: a second one, or one at the buyer, which can't be the creditor.
- **Leave repeated accounts of one CII payment method unassessed.** The reader merges their fields into one transfer, and a
  guess could pair the IBAN of one account with the name of another.
- **Match CII prices the way the reader selects them.** A typed price is a variation in EXTENDED and the applied price
  when it stands alone in another profile. The import report uses the same rule, because matching by position alone would
  report a kept variation as a lost price.
- **Report nothing for the type `VAT` of a lost tax group.** The type never varies, so losing it loses nothing.
- **Report the code list of a CII reason code only if its term or schema doesn't imply it.** BT-98 and BT-140 use UNTDID
  5189, BT-105 and BT-145 use 7161, so losing one of these names loses nothing. Any other list changes what the code means.
- **Keep a sub-line currency or tax scheme only if it differs from BT-5 or VAT.** Existing models and their output stay the
  same, and a rewrite no longer relabels an amount that every rule set accepts. Prices share one code, because prices of
  one item in two currencies have no useful reading; these stay reported as changed, as on ordinary lines.
- **Report a CII line exemption reason outside EXTENDED and XRechnung as omitted from BG-30.** Those profiles don't use
  BT-X-96 and BT-X-97, and an equal reason in the VAT breakdown (BT-120) does not show that the line kept its own.
- **Keep the line exemption reason in XRechnung CII, and refuse it in UBL.** D16B and KoSIT accept it on a CII line, while
  the CEN rules ask to leave it out of a UBL line. An error is safer than the silent loss that a conversion had before.
- **Keep EXTENDED advance payments (BG-X-45) as evidence, never as input to a total.** BT-113 is what the parties settle
  against. A sum that differs from it is for the supplier to explain.
- **Give the parties that only EXTENDED knows their own type, `ExtendedParty`, starting with the invoicee (BG-X-36).** They
  carry a role, a second address and several contacts, which `Party` would show on every seller and buyer although no writer
  could use them. Reading is lenient, so that an incomplete party never makes an invoice unreadable that opened before.
- **Name that type after EXTENDED and not after the `TradeParty` of the XML.** That name doesn't say how the type differs from
  `Party`. Its contacts are `ExtendedContact` for the same reason. (user)
- **Put what EXTENDED adds to the payee and the delivery party into one `Details` property each.** The existing properties
  keep their meaning, and one assignment removes everything that another format can't carry.
- **Read those two parties twice in EXTENDED, first as strictly as before and then leniently for the details.** An invoice
  that was refused or accepted before gets the same answer now.
- **Refuse to write EXTENDED parties and references in a format without a place for them.** An error is safer than the
  silent loss that a conversion had before.
- **Remove refused values only in a method of its own, `WithoutRejectedValues`.** The writers keep refusing, so nothing gets lost
  unless the caller asks for it, and a conversion doesn't need one assignment per field. (user)
- **Leave values that decide the amount due in that copy.** Without a logistics charge or a third party payment the totals would
  no longer add up, so the writer keeps refusing them. Advance payments go only if BT-113 accounts for their sum, because
  the target shows no other trace of that money. `GROUP` and `INFORMATION` lines go as a whole, because a target
  without subtypes would bill them.
- **Drop a scheme on the plain `ID` of an `ExtendedParty`, with an import finding.** The rules only warn about it there. Kept, it
  would be written as a `GlobalID`, where a scheme outside the code list makes the invoice invalid.
- **Read a detail that older versions skipped leniently.** An unsupported date or number in such a detail becomes `null` with
  an import finding, so an update never makes a readable invoice unreadable.
- **Never copy a line exemption reason to BT-120 outside EXTENDED.** Lines are grouped by category and rate only, so the
  reason of one line would claim to explain the others. For the same reason BT-120 stays empty when the earlier VAT
  breakdown had several reasons for what is now one group, as after changing EXTENDED to XRechnung.
- **Ignore only the two schema location hints of the XML Schema instance namespace.** They tell a processor where to
  find a schema, so they alone need no review. Every other unknown attribute except `xml:space` can carry information.
- **Limit the inspection of sub-lines by path length times content.** Each checked field stores its full path, so a small
  file with 250 nested levels could take gigabytes. The sub-lines beyond the limit are unassessed, never assumed intact.
- **Predict export effects directly from the model, with the input and normalized target fields.**
  A sender can inspect all known incompatibilities before writing, even when the first one would stop the writer.
- **Report CII profile restrictions separately from writer outcomes.** A detailed line can survive a
  write and read even when the selected profile excludes that line.
- **Report a CII-only profile in the UBL preview, but let the writer write it.** UBL accepts any identifier, and a
  sender may replace it later. An identifier outside the known profiles isn't reported, because Peppol and national
  specifications use their own. (user)
- **Refuse an XRechnung CII with several preceding invoices (BG-3) instead of writing what D16B rejects.** Dropping or
  combining references would change which invoices a correction applies to. The caller can choose UBL, which has
  room for all of them.
- **Check amount precision separately from totals and export effects.** Decimal equality hides
  trailing zeros that the writers preserve and lexical rules count. Check CII VAT totals numerically
  per currency so a second tax amount cannot mask excess significant digits.
- **Assess conversions from the retained XML through an actual write and read.** A model comparison
  misses import losses and a prediction cannot tell whether the result can be read. Keep unmatched
  occurrences separate because an identical index on each side does not establish identity.
- **Add the EN 16931:2026 terms next to the current properties instead of replacing them.** `BuyerReference` (BT-10) and
  `PaymentTerms` (BT-20) stay as views of the first entry of new lists, so existing code and XRechnung 3.0 output don't
  change and a minor release is enough. The
  [gap list](https://github.com/dariuszparys/raitung/issues/49/artifacts/1) maps the terms.
- **Refuse to write an XRechnung 3.0 invoice that holds data only EN 16931:2026 can carry, and name every affected field.**
  Leaving out a third party charge or a discount changes what the buyer owes or may deduct, and a caller may not read a
  report. `Preview` lists the fields before writing.
- **Accept a time only in the CII issue date (BT-2), in UNTDID 2379 formats 203, 204, 205 and 208.** EN 16931:2026 adds an
  issue time (BT-166) whose format is not confirmed yet, and the date is readable in each of them. The import report names
  the lost time, and an invalid time still fails the read. In format 205 the offset is optional, because rule
  BR-FXEXT-CII-DT-097a defines the format without the offset that UNTDID 2379 gives it. The time 24:00 counts as invalid,
  because the same rule allows the hours 00 to 23 only and .NET 11 would move the date to the next day.
