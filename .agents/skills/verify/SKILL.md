---
name: verify
description: "Check a change to Raitung (e-invoices: CII, UBL, XRechnung, ZUGFeRD / Factur-X PDFs, validation): build and test it, then call the built library with real documents and try to break it. Use before committing any change to Raitung's src/ or tooling, but not for docs or tests alone. Blattkern has its own verify skill."
---

Run everything from the Raitung repository root. Read AGENTS.md and CONTRIBUTING.md, and record HEAD and local
changes. Every change needs the source checks. A change to `src/` also needs the caller checks.

## Source checks

1. Run `just fetch-test-inputs` in a new checkout, or when the inputs changed.
2. Run `just build` and `just test`, even for tooling. The build enforces the analyzers and the code style. Inspect
   the skipped tests and report missing corpora separately.
3. Run the extra commands under "Commands" in AGENTS.md for package, Native AOT and hybrid PDF changes:
   - Run `just publish-sample` before `just conformance`, so that the gate includes the sample.
   - Before either standalone Mustang gate (`just mustang` or `just conformance`), run
     `sh eng/oracle/fetch-oracles.sh --mustang-only`. Use the verified
     `.tools/oracle/mustang/Mustang-CLI-2.26.0.jar` in `eng/.tools/`. Compare any existing copy and stop on a mismatch.
   - Use the packed consumers in `.agents/skills/release-readiness/SKILL.md` for the affected paths.

Preserve fixed bytes and oracle files. Do not override Blattkern in ordinary verification.

## Caller checks

These look at what a caller of the library gets, not at whether the tests pass.

1. Write a small program in `artifacts/verify/` (ignored by git) that uses the changed API the way a caller would.
   Start from this one and change the projects and calls to fit:

   ```csharp
   // artifacts/verify/check.cs
   // dotnet run --no-cache artifacts/verify/check.cs -- tests/oracle/corpora/cii-generated/full.xml artifacts/verify/out.pdf
   #:project ../../src/Raitung.Documents/Raitung.Documents.csproj
   #:project ../../src/Raitung.Pdf.Rendering/Raitung.Pdf.Rendering.csproj
   #:project ../../src/Raitung.Validation.Pdf/Raitung.Validation.Pdf.csproj
   using Raitung.Documents;
   using Raitung.Pdf;
   using Raitung.Pdf.Rendering;
   using Raitung.Validation;

   using var input = File.OpenRead(args[0]);
   var document = await InvoiceReader.OpenAsync(input);
   var invoice = document.ReadInvoice();
   Console.WriteLine($"{document.Container} / {document.Syntax} {invoice.Number}: {new InvoiceValidator().Validate(document.Xml.ToArray())}");

   var pdf = InvoicePdfRenderer.Render(invoice);
   File.WriteAllBytes(args[1], pdf);
   var same = pdf.AsSpan().SequenceEqual(InvoicePdfRenderer.Render(invoice));
   Console.WriteLine($"PDF: {new InvoiceValidator().ValidatePdf(pdf)}, visible text: {HybridPdf.CheckConsistency(pdf).Status}, repeatable: {same}");
   ```

   Keep `--no-cache`: without it, `dotnet run` reuses the previous build of the program and misses your changes in
   `src/`. Inputs: `tests/oracle/corpora/` (CII and UBL), `samples/rendered-invoices/` (PDFs), `.tools/corpora/`.
   UBL and XRechnung validation reports `NotCheckable` until you pass
   `new InvoiceValidatorOptions { CenRules = CenRules.FromDirectory(".tools/rules/cen-1.3.16") }` to the validator.
2. Try to break the change. Pick the cases that fit it:
   - the same invoice as CII, as UBL and inside a PDF; a credit note; an invoice with only the mandatory fields
   - amounts that round badly, several VAT rates, reverse charge, allowances and charges
   - umlauts, very long names, enough lines for several pages, German and English labels
   - empty, truncated or wrong XML, a PDF without an invoice: expect the documented error, not a crash
   - the same call twice, and under the `de-DE` culture: the bytes must be identical
3. Let other tools judge the output, because Raitung's reader and validator can share a bug with its writer:
   - Written XML: `just publish-sample`, then `just mustang`.
   - PDF/A: `docker run --rm -v "$PWD/artifacts/verify:/data:ro" verapdf/cli:latest --flavour 3b --format text /data/out.pdf`
   - Page layout: `pdftoppm -r 80 -png artifacts/verify/out.pdf artifacts/verify/page`, then open the PNGs and look
     for cut-off, overlapping or missing text.
   - Hybrid PDF code: `just conformance`.
4. Turn each bug you found into a test with a synthetic invoice.

## Report

Say what you ran and what it showed, including what you could not run and why. If something didn't build or start,
give the error. Report XML recovery, model fidelity, schema and business rules, page evidence and PDF/A independently.

## Cloud sessions

In a Claude Code cloud session, install the tools first and start Docker:

```bash
apt-get update && apt-get install -y --no-install-recommends dotnet-sdk-10.0 dotnet-sdk-aot-10.0 zlib1g-dev just
(dockerd > /tmp/dockerd.log 2>&1 &)
```

`just conformance` stops there at the font comparison, because the preinstalled Poppler ignores the font
configuration of the check ("Lato-Regular did not resolve"). Report it as not run and leave it to CI. The veraPDF
command above still works.
