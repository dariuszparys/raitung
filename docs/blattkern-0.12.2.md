# Blattkern 0.12.2, hybrid PDFs in the browser

## Changes for existing callers

After Raitung 2.1.0, `Raitung.Pdf` and `Raitung.Pdf.Rendering` require Blattkern `[0.12.2, 0.13.0)`. Raitung 2.0.0
and 2.1.0 required exactly [`[0.12.1]`](blattkern-0.12.1.md).

- `InvoicePdfRenderer.Render` and `HybridPdf.Create` now work in WebAssembly, for example in Blazor. They failed with
  `Cryptography_UnknownHashAlgorithm, MD5`, because .NET has no MD5 in the browser and every embedded invoice
  carries an MD5 checksum. Encrypted PDFs [still cannot be read there](hybrid-pdf.md#create-pdfs-in-the-browser).
- Nothing changes on other platforms. The PDFs keep the same bytes.
- You can now reference a later patch of Blattkern directly. See [which versions are accepted](versioning.md#choose-the-blattkern-version).
  If you reference `0.12.1` directly, raise it to `0.12.2` or remove the reference. Otherwise the restore fails with NU1605.

## What was compared

- The 104 [public hybrid samples](../eng/hybrid-samples.sha256) gave the same results, including all findings and notices.
- All 174 invoices in the checked-in CII corpora that the renderer supports gave the same bytes as with Raitung 2.1.0.
- One program ran on Linux and in Chromium 159, both on .NET 10. It rendered an invoice in German and in English,
  embedded the XML into the sample's blank page and into a page printed by Chromium, extracted it again, validated all
  four PDFs and compared their text with the XML. It also opened two PDFs written by ZUGFeRD-csharp. The results and
  the bytes of the four PDFs were the same. Firefox and WebKit were not tested. CI repeats the rendering part in
  Node.js with the [packed renderer](../eng/renderer-browser).
- A project that references only the packed `Raitung.Pdf.Rendering` restored `0.12.2`, although later versions
  were available. With a direct reference to a later patch it restored that patch without a warning.
