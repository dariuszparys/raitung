# Contributing to Rechnungswerk

Thank you for helping. Bug reports with a sample invoice and fixes with a test are the most useful contributions.
For a larger change, such as a new package, a new format or a change to the public API, open an issue first so the
approach can be agreed before you write the code.

## Prerequisites

- .NET SDK 10
- Python 3, for the scripts in `eng/`
- Docker, for the external validators (Mustang, veraPDF, KoSIT); only needed for the conformance gate and the oracle
- Optional: [just](https://github.com/casey/just), to run the recipes in `justfile`

## Build and test

1. Download the test inputs that are not in the repository (the CEN EN 16931 rules and the XRechnung test suite):

   ```bash
   just fetch-test-inputs
   ```

   Without them, the tests that need them are skipped with a message.

2. Build and run the tests:

   ```bash
   just build
   just test
   ```

3. Optional: If you changed the hybrid PDF code, run the conformance gate in Docker:

   ```bash
   just conformance
   ```

4. Optional: If you changed packaging, pack and check the packages:

   ```bash
   just pack
   ```

The [README](https://github.com/dariuszparys/rechnungswerk/blob/main/README.md#build-and-test) describes the oracle
tests and how to refresh their expectations after a writer or rule change.

## Conventions

- Warnings are errors. The build enforces the code style and the recommended analyzers.
- Output is deterministic: the same input gives the same bytes. Tests compare written XML and PDFs byte for byte.
- The packages are trimming- and Native AOT-compatible. Don't add reflection-based serialization.
- Write code, comments, commit messages and documentation in English.
- Record design decisions with a one-line reason in
  [docs/decisions.md](https://github.com/dariuszparys/rechnungswerk/blob/main/docs/decisions.md).

## What must not be committed

- The CEN EN 16931 rules and examples: they are licensed under EUPL-1.2. The scripts in `eng/` download them into
  the ignored `.tools/` folder.
- Official specification packages you downloaded yourself; keep them in the ignored `specs/` folder.
- Real invoices. Replace names, addresses, tax and bank identifiers with invented data before you add a document to
  a test or an issue.

If you add a third-party file to a package, list it with its origin, licence and changes in
[THIRD-PARTY-NOTICES](https://github.com/dariuszparys/rechnungswerk/blob/main/THIRD-PARTY-NOTICES).

## Licence

Rechnungswerk is licensed under the Apache License, Version 2.0. By submitting a contribution, you agree that it is
licensed under the same terms, as section 5 of the licence describes.
