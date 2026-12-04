# Decisions

Design decisions with a one-line reason each. Newest milestone last. Decisions taken by the user are
marked "(user)"; everything else was decided while implementing and may be revisited.

## Before M1 (user)

- Build a new library instead of extending an existing one. (user)
- MIT licence; single target `net10.0`; the core package has no dependencies. (user)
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
- **One solution file `Rechnungswerk.slnx`** at the root holding `src/`, `tests/` and `samples/`; spikes stay out
  of it because they are throwaway and switch the repository rules off.
- **The bundled XSDs are pinned to one Mustang commit** (`56dc21c9`, Factur-X 1.09.2) and listed in
  `THIRD-PARTY-NOTICES`; pinning makes the build reproducible and the licence trail exact.

### Model

- **Namespaces:** model in `Rechnungswerk`, code lists and profiles in `Rechnungswerk.CodeLists`, calculation in
  `Rechnungswerk.Calculation`, CII syntax in `Rechnungswerk.Cii`, shared validation result types
  (`ValidationIssue`, `ValidationReport`) in the root namespace. `Rechnungswerk.Validation` is left free for the M3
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
- **BT-11 project reference: CII requires a project name that EN 16931 does not have**; `ProjectReference.Name`
  defaults to `"Project reference"` and round-trips whatever a read document carries.
- **The invoicing period (BG-14) is a property of the invoice**, although the semantic model nests it in BG-13;
  in CII and UBL it is a header element and independent of any delivery.

### Calculation

- **`InvoiceCalculator.Calculate` returns a new invoice with BT-131, percentage-based allowance and charge amounts,
  BG-23 and BG-22 filled in.** Inputs that cannot be derived (prepaid amount BT-113, rounding amount BT-114, VAT in
  accounting currency BT-111, exemption reasons BT-120/BT-121) are taken from the invoice passed in.
- **Every amount is rounded to two decimals at the point where EN 16931 defines it** (line net amount, allowance or
  charge from a percentage, VAT per category) and sums are exact sums of rounded values. That matches how the
  official rules recompute BR-CO-10 to BR-CO-16 on two-decimal values.
- **Rounding mode: half away from zero (commercial rounding).** A credit note then mirrors the invoice exactly. The
  only official rule that recomputes a rounded product, BR-CO-17, rounds `abs(basis) × rate`, which is the same as
  half away from zero, and allows a tolerance of one unit anyway.
- **Negative zero is normalised to zero.** `decimal` can carry a sign on zero; Saxon-based validators treat an
  untyped `-0.00` as not equal to `0` (BR-Z-09, BR-CO-14, see the M0 Schematron results).
- **`TotalsVerifier` reports deviations with the rule IDs BR-CO-10 to BR-CO-17**, so M3 can compare its verdicts with
  the official Schematron rules. It mirrors their semantics, not the calculator: XPath `round` (halves towards
  positive infinity), the ±1 tolerance of BR-CO-17 and the alternative form of BR-CO-15. It computes in `decimal`,
  where the official rules sum `xs:double`; differences can only show at the last cent of very long invoices.

### CII

- **Writer writes the model faithfully and does not recalculate.** Recalculation is an explicit step; the writer must
  also be able to write a deliberately wrong invoice (negative tests in M3).
- **Element order follows the Factur-X 1.09.2 XSD; the reader dispatches on element names inside each parent** and
  skips unknown elements, so order and absent optional elements do not matter.
- **Deterministic output:** UTF-8 without BOM, `\n` line ends, two-space indent, fixed prefixes `rsm`, `ram`,
  `qdt`, `udt`, invariant culture; amounts are written with at least two decimals, other numbers exactly as given.
- **The reader throws `InvoiceReadException` with format issues (line and position)** on malformed XML and on
  missing mandatory elements; schema validation is a separate call that reports all XSD errors.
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

- **One `XmlSchemaSet` per profile is compiled once and shared across threads.** Validation only reads it; the
  tests validate in parallel. Microsoft does not document `XmlSchemaSet` as thread-safe for this use, so this is
  the first thing to revisit if validation ever misbehaves under load.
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

## M2: PDF package (`Rechnungswerk.Pdf`)

### Dependencies and packaging

- **PdfPig `0.1.17-alpha-202611292238-b740a`, the latest version on nuget.org (a nightly), is the only new
  dependency.** It is Apache-2.0 and managed; the package uses its parser and its public token writer, and the AOT
  sample publishes with them without warnings.
- **`Rechnungswerk.Pdf` is versioned with the suffix `alpha` while PdfPig is a nightly.** `dotnet pack` without
  the suffix fails with NU5104 (a stable package must not depend on a prerelease) because warnings are errors; with
  it, the package packs cleanly.
- **QuestPDF and PdfPig's own writer are test tooling only**: they generate the difficult carriers. QuestPDF is
  proprietary (Community licence) and never a library dependency; PDFsharp is not used at all.
- **The sRGB profile is the 456-byte CC0 `sRGB-v2-micro.icc`** (Compact ICC Profiles); a full sRGB profile would add
  3 KB to every hybrid without a benefit for validation. Listed in THIRD-PARTY-NOTICES.

### Writing the update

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
  `FacturXVersion` "1.0", `FacturXConformanceLevel`, `FacturXFileName`, `FacturXRelationship`.
- **`/AFRelationship` defaults to `Data` for MINIMUM and BASIC WL and to `Alternative` for the others**, as Mustang
  2.26 writes it: those two profiles are not complete invoices, so the XML is not an alternative representation of
  the PDF. The value is configurable.
- **XRECHNUNG uses ConformanceLevel "XRECHNUNG", the file name `xrechnung.xml` and `fx:Version` "1.0"**, as Mustang
  writes it. These values were checked against Mustang's source rather than the ZUGFeRD 2.5 specification, which is
  behind a download form that is not to be submitted.

### Pre-flight check

The update adds metadata, an output intent and an attachment; it does not change content. The pre-flight check
rejects what it cannot fix, each with a `PdfProblemKind`; the veraPDF rule each one prevents is in brackets.

- **File level**: a header other than `%PDF-1.0` to `%PDF-1.7` plus a binary comment (6.1.2-1); encryption
  (6.1.3-2 and others, `Encrypted`); a damaged last cross-reference section (`Damaged`); a file PdfPig cannot open
  (`Unreadable`).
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

### Extraction

- **Extraction looks in the embedded files name tree and in the catalog's `/AF`**, matches the tree key, `/UF` and
  `/F` against `factur-x.xml`, `zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` (ZUGFeRD 1.0) and `xrechnung.xml`
  ignoring case, and prefers that order, then associated files. It returns the bytes; `ReadInvoice()` parses them
  with the CII reader on demand.

### Conformance gate

- **`eng/conformance-gate.sh` (`just conformance`) checks every hybrid with veraPDF `--flavour 3b` and Mustang
  `--action validate`**, both in Docker, and fails on any mismatch with a manifest written by the export test. A
  valid file must pass both and have no Mustang warning; an invalid file must fail at least one.
- **Negative probes**: a PDF without XML (fails both), an invoice with a wrong total (passes veraPDF, fails Mustang
  with BR-CO-15), and every carrier the pre-flight check rejects for a PDF/A reason, embedded with the check
  switched off. The manifest names the ISO 19005-3 clause for each of those, and the gate requires veraPDF to fail
  a rule of that clause. This shows that the gate detects failures and that each rejection has the stated reason.
- **The gate downloads the Mustang jar itself** into the git-ignored `eng/.tools`, so it works from a fresh clone.

### R008

- **The CII writer never writes an empty element.** Elements are opened lazily and written only when they get
  content; text that is empty or only white space counts as absent, so an optional group whose children are all
  absent leaves no trace. PEPPOL-EN16931-R008 counts whitespace-only elements as empty.
- **The one exception is `ram:ApplicableHeaderTradeDelivery`**, which the XSD requires even when the invoice has no
  delivery information; an invoice without BG-13, BT-72 and the advice references still gets the R008 warning from
  Mustang (and stays valid). Inventing delivery data is not an option.
- **The `multi-rate` and `credit-note` samples now have an actual delivery date (BT-72)**, so that all M1 samples
  pass Mustang without any warning; `CiiEmptyElementTests` covers the case without delivery data.

## M3: Schematron engine (`Rechnungswerk.Schematron`) and validation (`Rechnungswerk.Validation`)

### Taken by the coordinator

- **Own arbitrary-precision decimal (`BigInteger` plus scale) that reproduces Saxon's division**, not
  `System.Decimal`: 28 digits are not enough for Saxon's scale rule (max(18, sa - sb + 18), half down). (coordinator)
- **A dynamic error in a test is a finding with outcome "error" for that rule, and the report's status becomes
  "not checkable"**: Saxon aborts the whole run and the KoSIT validator then reports a processing error and
  rejects; per-rule errors keep every other result while still never passing the document. (coordinator)
- **The engine runs the CEN and KoSIT XRechnung UBL rules already in M3**, with real pattern matching for rule
  contexts, verified against the oracle; Peppol BIS rules are out of scope. (coordinator)
- **Own engine in C#, no third-party package (SaxonCS-HE rejected); where Saxon departs from the specification the
  engine follows Saxon and reports a notice.** (user)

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
  format finding; PDF/A conformance is veraPDF's job (see M2).
- **The validation package is a prerelease (`alpha`)** because it depends on `Rechnungswerk.Pdf`, itself a
  prerelease while PdfPig is a nightly; NuGet does not allow a stable package to depend on a prerelease (NU5104).
- **The AOT sample validates its invoice and hybrid and fails on any warning or error finding**, so a regression in
  the writer, the engine or AOT compatibility breaks `just publish-sample`.
