# Create and inspect hybrid PDFs

Use `Raitung.Pdf.Rendering` to generate both the visible pages and the embedded XML
from one invoice. With an existing PDF, use `Raitung.Pdf` to
[embed an invoice or extract its XML](#use-an-existing-pdf).
Both packages support Native AOT. If you also reference Blattkern, use the exact
[version required by the PDF packages](blattkern-0.8.1.md#changes-for-existing-callers).

## Render an invoice

Use the [calculated invoice](writing-invoices.md#calculate-totals-and-write-cii) for both the
visible A4 pages and the embedded `factur-x.xml`. The template supports Factur-X EN 16931
commercial invoices (380) and credit notes (381).

```csharp
using Raitung.Pdf.Rendering;

byte[] germanPdf = InvoicePdfRenderer.Render(invoice);
byte[] englishPdf = InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions
{
    Language = InvoicePdfLanguage.English,
});
```

The first page uses a business-letter layout. The seller's letterhead and the buyer's postal
address come above the invoice or credit-note heading. The item table leads into the VAT
breakdown, totals and amount due. Payment terms and bank details follow. The renderer preserves
supplied amounts and party text. Long line items continue across pages under repeated table
headings. The embedded Lato font works offline, including under Native AOT.
The metadata timestamp defaults to midnight UTC on the issue date. Set `Timestamp` to override it.
A field the template cannot display raises `InvoicePdfRenderException` with its source and reason.
For unsupported text, the diagnostic includes the Unicode code point. The page writer supports
printable ASCII, precomposed Latin-1 letters and selected punctuation and symbols.
[Blattkern character repertoire and limits](https://github.com/dariuszparys/blattkern/blob/v0.8.1/docs/PAGE-WRITING.md)

## Use an existing PDF

To supply your own visible pages, pass the carrier PDF to `Raitung.Pdf`.

```csharp
using Raitung.Pdf;

byte[] carrier = File.ReadAllBytes("invoice.pdf");          // the PDF that shows the invoice
byte[] hybrid = HybridPdf.Create(carrier, invoice);          // PDF/A-3b with factur-x.xml embedded

EmbeddedInvoice? embedded = HybridPdf.Extract(hybrid);       // null when there is no invoice XML
Invoice fromPdf = embedded!.ReadInvoice();                    // fromPdf == invoice
```

When a PDF carries several recognized invoice attachments, `HybridPdf.ExtractWithXmp(hybrid)`
selects the one named by the Factur-X or ZUGFeRD XMP `DocumentFileName`. Read the selected
attachment from `Invoice`. If XMP fails to name exactly one candidate, `Invoice` is null and
`CompetingFileNames` lists one filename per candidate. A single candidate needs no XMP.

`HybridPdf.Create` also takes the XML as bytes or streams. By default, BT-24 selects the
profile. The profile determines the file name (`factur-x.xml` or `xrechnung.xml`) and
`/AFRelationship` (`Data` for MINIMUM and BASIC WL, `Alternative` otherwise).
`HybridPdfOptions` lets you set the profile, file name, relationship and timestamp.

A carrier the pre-flight check rejects raises a `HybridPdfException`
whose `Problems` say why. `HybridPdf.Check` returns them without creating anything. To check
PDF/A conformance, run veraPDF on your own carriers as the
[conformance gate](../CONTRIBUTING.md#check-pdfa-conformance) does for the test carriers.

Pre-flight and writing each allow 250,000 parsed PDF values and operators by default. For a known
carrier with a long page content stream, pass a higher limit for that call. The byte and nesting
limits still apply.

```csharp
var options = new HybridPdfOptions { MaximumParsedValues = 2_000_000 };
byte[] hybrid = HybridPdf.Create(carrier, invoice, options);
```

Pass the same options to `HybridPdf.Check(carrier, options)` to run pre-flight on its own.

The incremental PDF/A-3b update preserves the original PDF bytes. Raitung merges
XMP metadata, adds an sRGB output intent when needed and associates the embedded CII
file with the document. With a fixed timestamp, the same input produces the same output.

`HybridPdf.Extract` searches embedded and associated files for `factur-x.xml`,
`zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` and `xrechnung.xml`, ignoring case.
For a signed or encrypted carrier, an existing invoice, missing fonts used for painting
or clipping, or incompatible device colours, check `HybridPdfException.Problems`.
Some problems allow [opt-in repairs](#repair-a-carrier-before-embedding-the-invoice).

### Embed an existing invoice XML file

Start with a PDF that already displays the invoice and its CII XML file (for example, Factur-X or
ZUGFeRD 2.x). Save the following .NET 10 file as `HybridInvoice.cs`. It embeds the XML, saves a
new PDF, then reopens that file to read the invoice number and issue date. It also checks that the
extracted XML matches the input byte for byte.

```csharp
#:package Raitung.Pdf@1.6.0

using Raitung.Pdf;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: HybridInvoice.cs <existing.pdf> <invoice.xml> <output.pdf>");
    return 1;
}

var pdfBytes = File.ReadAllBytes(args[0]);
var xmlBytes = File.ReadAllBytes(args[1]);
var outputPath = args[2];

// Embed the supplied CII XML bytes in the existing PDF.
var hybridBytes = HybridPdf.Create(pdfBytes, xmlBytes);
using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write))
{
    output.Write(hybridBytes);
}

// Reopen the saved PDF and read its invoice attachment.
using var savedPdf = File.OpenRead(outputPath);
var embedded = HybridPdf.Extract(savedPdf)
    ?? throw new InvalidDataException("The saved PDF has no invoice attachment.");

if (!embedded.Xml.Span.SequenceEqual(xmlBytes))
{
    throw new InvalidDataException("The extracted XML differs from the input.");
}

var invoice = embedded.ReadInvoice();
Console.WriteLine($"Saved {outputPath}");
Console.WriteLine($"Attachment: {embedded.FileName} ({embedded.Xml.Length} bytes)");
Console.WriteLine($"Invoice: {invoice.Number}, issued {invoice.IssueDate:yyyy-MM-dd}");
return 0;
```

Run it with the .NET 10 SDK. Use a new filename for the output because `FileMode.CreateNew`
protects existing files from being overwritten.

```sh
dotnet run --file HybridInvoice.cs -- existing.pdf invoice.xml hybrid.pdf
```

## Consistency of a hybrid PDF

[`ValidatePdf`](validation.md#validate-the-xml-in-a-pdf) checks the embedded XML.
Use `HybridPdf.CheckConsistency` to compare the visible text with the invoice values.
It returns a separate report and leaves the validation verdict unchanged.

```csharp
PdfConsistencyReport report = HybridPdf.CheckConsistency(hybrid);
foreach (string notice in report.Notices)
{
    Console.WriteLine(notice);
}
if (!report.IsConsistent)
{
    Console.WriteLine($"{report.Status} {report.NotCheckableReason}".TrimEnd());
}
foreach (PdfConsistencyCheck finding in report.Findings)
{
    Console.WriteLine($"{finding.Id} ({finding.Severity}): {finding.Message}");
}
```

It reads the CII attachment and searches the visible text of every page for the invoice number
(BT-1), the issue and due dates (BT-2, BT-9), the seller's and buyer's VAT identifiers (BT-31,
BT-48), the IBANs (BT-84) and the totals (BT-109, BT-110, BT-112, BT-115), in the forms they are
commonly printed in (`1.190,00`, `1,190.00`, `03.12.2026`, `3 December 2026`, an IBAN in groups of
four, a VAT identifier with spaces). The invoice number, seller's VAT identifier, IBAN
and total with VAT in EUR carry warning severity. Other checks are informational.
Findings have identifiers such as `PDF-BT-112-NOTFOUND` and `PDF-BT-84-MISMATCH`.

| Status | Meaning |
| --- | --- |
| `Consistent` | All warning-level values were confirmed. The check cannot establish full equality between the PDF and XML. |
| `Inconsistent` | A warning-level value is missing or the page shows a different IBAN or seller VAT identifier. A `Mismatch` includes both values and the page. |
| `NotCheckable` | Inspect `NotCheckableReason`. Possible causes include a missing attachment, unreadable CII, insufficient or unreliable text and a page the parser cannot read. |

### Limits of the comparison

- A PDF whose text is all scanned, converted to outlines, or in fonts without a Unicode mapping is
  not checkable. When a warning-tier value is missing and a page shows images without text, the
  report is not checkable, because the value may stand there.
- `UnresolvedGlyphPages` lists the 1-based pages with visible glyphs that could not be decoded.
  Check it or read `Notices` even when the status is `Consistent`. For example, an unreadable
  telephone icon can leave all invoice values readable. Both consistency APIs use the same
  [rules for incomplete text](blattkern-0.8.1.md).
- A gap inside a value or touching its boundary prevents that match. A fully readable repetition
  can establish the value. Otherwise a gap may hide it, so the check reports `Unresolved`
  (for example `PDF-BT-1-UNRESOLVED`). A different readable IBAN or seller VAT identifier
  still appears as a `Mismatch` with its page. In either case, an unconfirmed warning-tier value
  makes the status `NotCheckable` with `UnreliableText` unless another reason takes precedence.
- The image-only rule excludes blank pages and pages where the parser finds neither text
  nor images. This can happen when letters are outlines, text is undrawn or the parser
  skips damaged content. If the rest of the document is readable, a warning-level value
  found only there can lead to `Inconsistent`.
- The reader can see white text on white, very small text and text hidden behind an image.
  It ignores undrawn text such as the invisible text layer of a scan.
- An invoice number may wrap across consecutive visible lines on the same page. For example,
  `INV-123` can match `INV-` at the end of one line and `123` at the start of the next.
  The text runs containing the fragments must overlap horizontally, and their baselines must be at
  most two font sizes apart. Text in neighbouring table cells does not extend either run.
  A letter or digit immediately before or after the complete number makes it part of a longer
  identifier and prevents a match. Dates, VAT identifiers, IBANs and totals each need to appear on one line.
- Rotated text (including all text on a page turned by `/Rotate`) and amounts without decimals
  other than `1.190,-` are not found.
- The search covers the entire text. A total of 119,00 can match another field that
  prints 119,00, regardless of its label.
- The comparison supports CII attachments. A UBL attachment gives `NotCheckable`.

## Repair a carrier before embedding the invoice

Repairs are disabled by default. Enable the relevant flags in `Repairs` if you accept their effects
on display, printing or interaction. `Actions` can also change a carrier that passes pre-flight.
For example, it removes a printable link annotation’s `/AA` dictionary even when the only action
in it is the permitted `NextPage` navigation.

| Flag | Change in the hybrid PDF |
| --- | --- |
| `PdfRepairs.Interpolate` | Sets `/Interpolate` to `false` on image XObjects. A viewer may show sharper pixels when scaling the image. The appended revision contains another copy of the encoded image, increasing the file size. |
| `PdfRepairs.AnnotationFlags` | Sets the print bit on indirect page annotations that lack it, except pop-ups. The annotation can now appear on paper. Other flag bits are preserved. |
| `PdfRepairs.Actions` | Removes the catalog’s `/OpenAction` or an indirect page annotation’s `/A` if it contains JavaScript or Launch anywhere in its `/Next` chain. This can remove permitted navigation in the same chain. Also removes the entire additional-actions dictionary (`/AA`) from the catalog, pages, indirect page annotations and indirect fields in the AcroForm field tree. |
| `PdfRepairs.EmbedTrueTypeFonts` | Embeds the full supplied TrueType program. A viewer that substituted a different font for the original invoice may display different glyph shapes in the hybrid. Setting `FontResolver` enables this flag automatically. |

```csharp
var options = new HybridPdfOptions
{
    Repairs = PdfRepairs.Interpolate | PdfRepairs.AnnotationFlags | PdfRepairs.Actions,
};
HybridPdfResult result = HybridPdf.CreateWithReport(carrier, xml, options);
File.WriteAllBytes("hybrid.pdf", result.Pdf);
foreach (var repair in result.AppliedRepairs)
{
    var location = repair.Page is int page ? $" on page {page}" : "";
    Console.WriteLine($"{repair.Kind} on object {repair.ObjectNumber} {repair.Generation}{location}");
}
```

The report lists each repair with the first known one-based page number, or `null` for an object
with no known page. Removing an action can produce several entries, including the retired action
object. The output starts with the original carrier bytes, including historical action data,
and preserves its page content streams.
The same carrier, XML, options and timestamp produce identical bytes.

`HybridPdf.Check(carrier, options)` returns an empty list when the carrier passes with the selected
repairs. If a problem remains, pre-flight and `HybridPdfException.Problems` include all original
problems and any newly detected ones. Inline images and incompatible device colours require
separate treatment. Encrypted and digitally signed carriers are rejected.

### Supply a missing TrueType font

Searchable scans need no font resolver for fonts used exclusively in invisible text mode
(`3 Tr`). The OCR text stays searchable. `CheckConsistency` ignores it when comparing visible
values. If the same font paints or clips text anywhere in the document, even on a later page,
it must be embedded.

Supply font programs by the exact `/BaseFont` name in the carrier. This example handles a PDF
that calls its regular and bold faces `Lato` and `Lato,Bold`.

```csharp
var fonts = new Dictionary<string, byte[]>(StringComparer.Ordinal)
{
    ["Lato"] = File.ReadAllBytes("Lato-Regular.ttf"),
    ["Lato,Bold"] = File.ReadAllBytes("Lato-Bold.ttf"),
};
var options = new HybridPdfOptions { FontResolver = name => fonts.GetValueOrDefault(name) };
HybridPdfResult result = HybridPdf.CreateWithReport(carrier, xml, options);
```

The resolver can run during both `HybridPdf.Check` and creation. Raitung uses only the bytes the
caller supplies. The caller is responsible for the font licence. An exact PostScript name still
works. Since [Blattkern 0.7.0](blattkern-0.7.0.md),
a case-sensitive family name can identify Regular and the family
followed by `,Bold` can identify Bold. The font metadata must confirm the family and style
unambiguously. For example, `Arial,Bold` can match `Arial-BoldMT` when the supplied face and
carrier descriptor agree. The repaired PDF uses the PostScript name. Each `AppliedRepairs`
entry retains the carrier's original `BaseFont`, object number, generation and first page where
the font paints or clips text.

Embedding supports simple, nonsymbolic TrueType fonts in indirect dictionaries with WinAnsi or
MacRoman encoding and no `/Differences`. Blattkern checks embedding permissions and the mapping
and advance of each character used with that font, including invisible ones.

On refusal, `HybridPdf.Check` and `HybridPdfException.Problems` identify the affected font
dictionary and give a typed reason.

| Problem kind | Reason |
| --- | --- |
| `FontUnavailable` | The resolver returned `null`, or font embedding was requested without a resolver. |
| `FontEmbeddingForbidden` | The font's permissions forbid full outline embedding. |
| `IncompatibleFontMetrics` | The width table is missing or malformed, or a used glyph's advance differs by more than 0.5 units on the PDF's 1000-unit scale. |
| `FontNameMismatch` | The name or style conflicts with the carrier or the metadata cannot establish the match. |
| `UnsupportedFontEncoding` | The encoding is missing, unsupported or contains `/Differences`. |
| `IncompatibleFontMapping` | A used code has no matching character or glyph. |
| `UnsupportedFont` | The font type or program is unsupported or malformed. |
