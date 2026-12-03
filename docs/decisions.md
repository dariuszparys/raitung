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
  valid, and XRechnung (M3) will decide whether to fill it.
