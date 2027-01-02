# Blattkern 0.12.1, encrypted invoices and missing checksums

## Changes for existing callers

In Raitung 2.0.0 and 2.1.0, `Raitung.Pdf` and `Raitung.Pdf.Rendering` both require Blattkern `[0.12.1]`.
Align any direct reference with that exact version. Later releases [accept a range](blattkern-0.12.2.md). Raitung 1.6.0 to 1.9.0 used
[`[0.8.1]`](blattkern-0.8.1.md).

Many senders encrypt a PDF to restrict printing or copying, and it still opens without a password.
Raitung 1.x read such an invoice only if it used AES-256 and allowed copying, and refused the others with
the message that they need a password.

| PDF that opens without a password | Raitung 1.x | From 2.0.0 |
| --- | --- | --- |
| AES-256 (revision 6), copying allowed | Read | Read |
| RC4 (40 or 128 bits) or AES-128 | Refused | Read |
| Any of these, copying forbidden | Refused | Invoice and labels read, page text not compared |
| AES-256 as written by Acrobat 9 (revision 5), or another security handler | Refused | Refused |

- `InvoiceReader`, `HybridPdf.Extract`, `CheckMetadata` and `ValidatePdf` read the invoice in all of these cases.
- `HybridPdf.CheckConsistency` reports `NotCheckable` with the new reason `TextExtractionNotPermitted`
  if the PDF forbids copying its text. Handle this value where you switch over `PdfConsistencyNotCheckableReason`.
- A PDF that needs a password is still refused with `PdfProblemKind.Encrypted`. Raitung takes no password.
  Encryption that Raitung does not support, such as with a certificate, has the same kind and its own message.
- An encrypted PDF is still rejected as a carrier, because PDF/A forbids encryption.

Other changes also concern PDFs without encryption:

- An invoice whose compressed data ends without its checksum now opens. ZUGFeRD-csharp writes all its PDFs like this
  (tested with 17.4.0 and 18.0.1), and Raitung 1.x refused them with "Truncated FlateDecode data". An invoice that is cut
  off, or whose checksum is wrong or incomplete, is still refused.
  Version 17.4.0 leaves the checksum out of the page content too, so `HybridPdf.CheckConsistency` still reports
  `NotCheckable` with `PageNotReadable` for its PDFs.
- With a `FontResolver`, a TrueType font with a `/Differences` array is now embedded if every name in the array
  is a known character. It was refused as `UnsupportedFontEncoding` before.
- `HybridPdf.CheckConsistency` reads more text, so a PDF that was `NotCheckable` before can become `Consistent` or
  `Inconsistent`. Glyph names such as `/eacute` and `/percent` in a font without `/ToUnicode` are now understood, and a
  page box may hold indirect numbers.
- A PDF whose only cross-reference stream leaves out object zero and its own entry now opens.

## What was compared

The same program ran on both versions, with everything else unchanged. It read the invoice, compared the page
text, checked the labels, ran the pre-flight check and validated the XML.

- The 104 [public hybrid samples](../eng/hybrid-samples.sha256) gave the same results, including all findings and notices.
- All 174 invoices in the checked-in CII corpora that the renderer supports gave the same bytes.
- Five PDFs written by ZUGFeRD-csharp 17.4.0 and 18.0.1 from invented invoices were all refused before. Now all five give
  their XML. Four of them are valid, and the fifth holds a ZUGFeRD 1.0 invoice, which Raitung doesn't support.
- One rendered invoice was encrypted with qpdf in eight ways: RC4 with 40 and 128 bits, AES-128 and AES-256, two of them
  also with copying forbidden, one with a password, and Acrobat 9's AES-256 (revision 5). The first six gave the original
  XML, and the last two were refused with the matching message.

The [synthetic cases](../tests/Raitung.Pdf.Tests/EncryptedPdfTests.cs) run with `just test`.
