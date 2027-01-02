# Contributing to Raitung

Thank you for helping. Bug reports with a sample invoice and fixes with a test are the most useful contributions.
For a larger change, such as a new package, a new format or a change to the public API, open an issue first so the
approach can be agreed before you write the code.

## Prerequisites

- .NET SDK 10
- Python 3, for the scripts in `eng/`
- Docker for the external validators (Mustang, veraPDF, KoSIT) and for the isolated invoice reader check on Linux
- Poppler's `pdftoppm`, `pdftotext` and `pdfdetach` for visual and attachment checks
- Optional: [just](https://github.com/casey/just), to run the recipes in `justfile`

## Build and test

1. Download the test inputs that are not in the repository (the CEN EN 16931 rules, the XRechnung test suite and the
   hybrid PDF samples of ZUGFeRD/corpus):

   ```bash
   just fetch-test-inputs
   ```

   Without them, the tests that need them are skipped with a message.

2. Build and run the tests:

   ```bash
   just build
   just test
   ```

   CI also runs these builds on .NET 11. To do that locally, install a .NET 11 runtime next to the .NET 10 SDK and
   start a test project directly, with the version that `dotnet --list-runtimes` shows:

   ```bash
   dotnet --fx-version 11.0.1 tests/Raitung.Tests/bin/Debug/net10.0/Raitung.Tests.dll
   ```

3. Optional: If you changed the hybrid PDF code, run the conformance gate in Docker:

   ```bash
   just conformance
   just qualify-hybrids
   ```

4. Optional: If you changed packaging, pack and check the packages:

   ```bash
   just pack
   ```

5. Run `just qualify-documents` to [verify the packed reader](#verify-the-packed-invoice-reader)
   on Linux or macOS. The [oracle instructions](#oracle) explain when to update reference results.

### Publish the Native AOT sample

The sample writes a Factur-X hybrid PDF, an XRechnung and a Peppol BIS Billing invoice.
The two fetch steps provide the rules for the UBL validations.

```bash
just fetch-cen-rules
just fetch-peppol-rules
just publish-sample
```

To check the generated invoices with Mustang in Docker, run `just mustang`.

### Check PDF/A conformance

The conformance gate checks single- and multipage German invoices, English credit notes
and hybrid invoices from the generated carriers. These include opt-in repairs, Factur-X,
XRechnung in CII and the AOT sample's PDF if published. Each positive case must pass
veraPDF (PDF/A-3b) and Mustang. Every negative probe must fail. Both validators run in
Docker, and the first run downloads the Mustang jar. To include the AOT sample locally, run
`just publish-sample` first; CI always publishes it.

CI checks conformance before each release and on pull requests unless they change only
unpackaged documentation or issue and pull request templates. The project README ships
in every package, so editing it still runs CI.

For the TrueType fixtures, including the Regular and Bold aliases, Poppler renders the original
carrier with the supplied fonts and the hybrid with their embedded copies. The gate requires
identical grayscale pixels at 144 dpi.

```bash
just conformance
```

### Verify packed hybrids

```bash
just qualify-hybrids
```

This tests the [profile and release matrix](docs/hybrid-pdf.md#choose-the-factur-x-release)
on Linux or macOS with Docker and Poppler. The temporary [consumer](eng/hybrid-consumer)
restores all eight local packages in a fresh cache. The gate checks hashes, dependencies and
the Blattkern version, then disables networking for the JIT and trimmed Native AOT processes.
It uses Linux containers in CI and `sandbox-exec` on macOS. Setup can require network access.

The gate compares the two processes' bytes, checks the file specifications, XMP, selected XML
and validation reports, then uses Poppler to extract the XML and compare text and page pixels.
veraPDF checks PDF/A-3b. The two checksum-verified Mustang CLIs run separately, 2.26.0 for
1.09.2 and 2.27.0 for 1.10. Both check the rendered EN 16931 examples. The €9.99 sample requires
the [known Mustang rounding warning](docs/standards-compatibility.md) on XML and PDF. See `eng/out/hybrids/`
for reports. The separate `just conformance` gate retains its 2.26.0 baseline.

### Verify the packed invoice reader

```bash
just qualify-documents
```

This fetches the test inputs, packs the solution and builds a temporary consumer from the
NuGet packages. It checks the restored package hashes and dependencies, then compares XML
bytes, models, validation findings and supporting files with the direct readers and PDF
extractor. It reports differences by fixture and fails if an expected input is missing.

The consumer runs under the JIT and as a trimmed Native AOT executable. The native run uses
a read-only Docker container without networking on Linux (as in CI) or `sandbox-exec` on
macOS. Fetching inputs, restoring packages and preparing the runtime image can require network
access. For a local comparison without isolation, including on Windows, run
`python eng/qualify_documents.py artifacts/packages` after `just fetch-test-inputs` and
`just pack`. To build the consumer for .NET 11, add `--framework net11.0`. This needs both SDKs in one
directory. Use a separate directory for them, because Blattkern's checks take the newest SDK they find.

### Oracle

The oracle runs Saxon-HE 12.8 on the CEN, FeRD, XRechnung and Peppol rules. The Peppol check compares
both rule sets separately, using the ISO Schematron compiler to produce the reference stylesheets.
The XRechnung tests also compare the KoSIT validator's verdicts. Tests use saved expectations under
`tests/oracle/expected/` and can run without Docker or Java. Download the CEN and Peppol rules and
examples, XRechnung test suite and hybrid PDF samples to run the tests that depend on these inputs.

The comparison with KoSIT's `scenarios.xml` needs `just fetch-oracles`. For the CEN and Peppol
upstream examples, generate expectations locally in `.tools/oracle/expected/` with the oracles
in Docker. Run `just oracle-refresh` to refresh all corpora, or pass their names to refresh a subset.
For example, the following commands refresh the authored and upstream Peppol corpora for both releases.

```bash
just fetch-oracles
just oracle-refresh peppol-billing peppol-billing-3.1.0 peppol-examples peppol-examples-3.1.0
```

The Factur-X rules exist in two releases. Mustang-CLI 2.26.0 is the reference for 1.09.2 and Mustang-CLI
2.27.0 for 1.10. The corpora `cii-facturx-1.10`, `cii-facturx-1.10-receipt`
and `cii-facturx-1.10-pricing` record the rules of both
releases and both Mustang verdicts. The corpora ending in `-facturx-1.10` run the 1.10 rules on the documents
of `cii-testdata`, `cii-random` and `cii-generated`. After you change a fixture of the release, refresh its corpus.

```bash
just oracle-refresh cii-facturx-1.10 cii-facturx-1.10-receipt
```

The KoSIT validator accepts the generated EN 16931 and XRechnung examples in both CII
and UBL (`tests/oracle/corpora/*-generated`). A test fails if the writers' output drifts
from them. After a deliberate change to a writer, regenerate the examples and refresh
their expectations.

```bash
just update-generated-corpora
just oracle-refresh cii-generated cii-generated-facturx-1.10 ubl-generated cii-facturx-1.10-pricing
```

For the design rationale, see [the decisions](docs/decisions.md). The early feasibility
experiments in `spike/` are outside the solution.

### Compare the calculator with the totals model

`tests/reference/InvoiceTotals.dfy` states the rules BR-CO-10 to BR-CO-17 and the VAT groups in
[Dafny](https://dafny.org/), proves that they allow exactly one result, and computes it. `just test` compares
`InvoiceCalculator` with 504 stored results. To prove the model again and compare 20,000 new cases, run the following
command on Linux x64 or macOS. It downloads Dafny into `.tools/`.

```bash
just totals-reference
```

A failure names the seed, the invoice and the first business term that differs. Repeat it with
`just totals-reference <seed>`. After you change the model, run `just update-totals-reference`.
[What is proved, tested and assumed](docs/totals-evidence.md) lists what this check covers and what it doesn't. Update
that page when you change the model.

## Check compatibility and prepare a release

Run `just pack` after changing a public API. The .NET SDK compares each package with its
published NuGet baseline, including parameter names used by named arguments. Keep existing
signatures and add overloads for new options. Review changes to output and validation results
against the [versioning and support policy](docs/versioning.md).

Keep `PackageValidationBaselineVersion` in [src/Directory.Build.props](src/Directory.Build.props)
at the latest stable release in the same major version. Update it after publication on NuGet.
For the first release of a new major, remove the baseline when bumping the major version.
If `main` already has breaking changes before that, list them in `CompatibilitySuppressions.xml` beside the
project, so that `just pack` still reports any other. Remove it together with the baseline.
The release workflow checks the baseline against the previous stable tag.

Include a **Changes for existing callers** section in every GitHub release. Describe changes
to existing calls, including any effect on generated bytes, verdicts, diagnostics and the
Blattkern version. If nothing changes for existing callers, write “None.”

## Conventions

- Warnings are errors. The build enforces the code style and the recommended analyzers.
- Output is deterministic: the same input gives the same bytes. Tests compare written XML and PDFs byte for byte.
- The packages are trimming- and Native AOT-compatible. Don't add reflection-based serialization.
- Write code, comments, commit messages and documentation in English.
- Record design decisions with a one-line reason in
  [docs/decisions.md](https://github.com/dariuszparys/raitung/blob/main/docs/decisions.md).

## AI-assisted contributions

You may use AI tools. [AGENTS.md](https://github.com/dariuszparys/raitung/blob/main/AGENTS.md) holds the
instructions for coding agents; most agents read it on their own, and `CLAUDE.md` imports it.

- Under AI assistance, list only the harness (the tool you ran) and model ID, one pair per row.
  If you used no AI, replace the table with "None".
- You are the author: read and understand every line before you submit it, and be ready to explain it in review.
- Run the tests yourself. A pull request whose tests weren't run, or that edits expectations to make tests pass,
  isn't merged.
- Don't paste AI-generated text into issues or reviews without checking it. A bug report needs an input that
  reproduces the problem.

## What must not be committed

- The CEN EN 16931 rules and examples: they are licensed under EUPL-1.2. The scripts in `eng/` download them into
  the ignored `.tools/` folder.
- Official specification packages you downloaded yourself; keep them in the ignored `specs/` folder.
- Real invoices. Replace names, addresses, tax and bank identifiers with invented data before you add a document to
  a test or an issue.

If you add a third-party file to a package, list it with its origin, licence and changes in
[THIRD-PARTY-NOTICES](https://github.com/dariuszparys/raitung/blob/main/THIRD-PARTY-NOTICES).

## Licence

Raitung is licensed under the Apache License, Version 2.0. By submitting a contribution, you agree that it is
licensed under the same terms, as section 5 of the licence describes.
