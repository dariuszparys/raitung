# Create and inspect hybrid PDFs

Use `Raitung.Pdf.Rendering` to generate both the visible pages and the embedded XML
from one invoice. With an existing PDF, use `Raitung.Pdf` to
[embed an invoice or extract its XML](#use-an-existing-pdf).
Both packages support Native AOT and [WebAssembly](#create-pdfs-in-the-browser). If you also reference Blattkern,
see [which versions the PDF packages accept](versioning.md#choose-the-blattkern-version).

## Choose the Factur-X release

The same five profiles use `factur-x.xml` for Factur-X 1.09.2 (ZUGFeRD 2.5) and
1.10 (ZUGFeRD 2.6). BT-24 identifies the profile. Neither BT-24 nor XMP identifies
the rule release. Use the release agreed with the recipient.

| XMP conformance level | Default `/AFRelationship` | Embed supplied CII and validate its XML | Generate the visible pages |
| --- | --- | --- | --- |
| MINIMUM | `Data` | Both releases | Supply your own PDF |
| BASIC WL | `Data` | Both releases | Supply your own PDF |
| BASIC | `Alternative` | Both releases | Supply your own PDF |
| EN 16931 | `Alternative` | Both releases | Invoice (380) and credit note (381) within the template's field limits |
| EXTENDED | `Alternative` | Both releases, including [1.10 pricing](extended-pricing.md) with 1.10 | Supply your own PDF |

`HybridPdf.Create(carrier, invoice)` and `InvoicePdfRenderer.Render(invoice)` use the
default 1.09.2 writer. The rendered examples validate with both releases. To use
1.10-only fields, write the XML explicitly and embed those bytes. The model overload
rejects 1.10-only pricing. When forwarding XML, you can pass the sender's original
bytes directly to preserve even fields outside the [model's coverage](standards-compatibility.md).

Use `Raitung.Pdf` and `Raitung.Validation.Pdf` with a carrier and its matching invoice.

```csharp
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Validation;

byte[] xml = CiiWriter.ToBytes(invoice, FacturXRelease.V110);
byte[] pdf = HybridPdf.Create(carrier, xml);
var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    FacturXRelease = FacturXRelease.V110,
});
var check = validator.ValidatePdfWithXmp(pdf);
var report = check.Report;
```

`check.AttachmentName` records the selection. For a unique invoice the report is
the direct `validator.Validate(xml)` report with the attachment name added. Check
`report.RuleSets` for the version and whether the rules ran. The default validator
uses 1.10. A validator with 1.09.2 can reject a 1.10 document at the schema before running any rule.
Embedding well-formed CII alone does not establish invoice validity.

### What the hybrid declares

Raitung targets PDF/A-3b. It places the file in the catalog's `/AF` array and the
embedded-files name tree with matching `/F` and `/UF` and the media type `text/xml`.
For both releases the extension namespace is
`urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#`. Its four external text properties
declare the file name, document type `INVOICE` (also for credit notes), version `1.0`
and the level in the table. Keep `fx:Version` at `1.0` when selecting `V110`. Only an
[XRechnung](#embed-an-xrechnung) has another version.

The defaults follow the German table in the [Factur-X 1.10 specification][ferd]
(sections 6.2.2, 6.3.1 and 6.6.1, BR-HYBRID-03 through -15). In France BASIC, EN 16931
and EXTENDED can also use `Source` for XML from which the pages were created or
`Data` for a subset of the visible information. Choose an override only when it
describes the actual representations. BR-HYBRID-DE-01 and -02 exclude MINIMUM
and BASIC WL as German E-Rechnungen. Technical support for embedding these profiles
does not determine their suitability for a transaction. XRechnung has [separate conventions](#embed-an-xrechnung).

The text pages must convey the XML's business information without contradictions,
including quantities, price changes, adjustments and VAT (BR-HYBRID-17, -18 and -21).
They may show more detail. XML validation, PDF/A validation and the
[visible field checks](#consistency-of-a-hybrid-pdf) each cover only part of this.
For example, a valid XML report is possible even if an override sets the wrong XMP level.
[Check the labels](#check-the-labels-of-a-hybrid-pdf) to find that.
Preserving an existing supporting file in the PDF does not add a BG-24 reference to
the XML. Check the German requirements for supporting evidence in BR-FX-DE-01 and -02.
[Packed hybrid checks](../CONTRIBUTING.md#verify-packed-hybrids)

[ferd]: https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-english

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
[Blattkern character repertoire and limits](https://github.com/dariuszparys/blattkern/blob/v0.12.2/docs/PAGE-WRITING.md)

### Create PDFs in the browser

Rendering, embedding, reading and validation also work in WebAssembly, for example in a Blazor app, and create the
same bytes as on a server. [What was tested](blattkern-0.12.2.md#what-was-compared)

.NET has no AES and no MD5 in the browser, so encrypted PDFs cannot be read there, even if they open without a
password. `HybridPdf` and `InvoiceReader` then throw `PlatformNotSupportedException` or `CryptographicException`.
Send such a file to a server, or tell the user that it is encrypted.

## Use an existing PDF

To supply your own visible pages, pass the carrier PDF to `Raitung.Pdf`.

```csharp
using Raitung.Pdf;

byte[] carrier = File.ReadAllBytes("invoice.pdf");          // the PDF that shows the invoice
byte[] hybrid = HybridPdf.Create(carrier, invoice);          // PDF/A-3b with factur-x.xml embedded

EmbeddedInvoice? embedded = HybridPdf.Extract(hybrid);       // null when there is no invoice XML
Invoice fromPdf = embedded!.ReadInvoice();                    // fromPdf == invoice
```

When a PDF carries several recognized invoice attachments, every method selects the one named by
the Factur-X or ZUGFeRD XMP `DocumentFileName`. A single candidate needs no XMP, and up to
eight attachments with the same bytes count as one. If XMP fails to name exactly one candidate, `HybridPdf.Extract`
throws `HybridPdfException` with the problem `AmbiguousInvoice`. To handle that case
without an exception, call `HybridPdf.ExtractWithXmp(hybrid)`: `Invoice` is then null and
`CompetingFileNames` lists one filename per candidate. Raitung 1.x preferred `factur-x.xml` in
`Extract`, `ValidatePdf` and `CheckConsistency` and ignored the XMP there.

An encrypted PDF is read if it opens without a password and uses RC4, AES-128 or AES-256 (revision 6). Otherwise
every method refuses it with the problem `Encrypted`. If it forbids copying its text, the invoice is still read, but `CheckConsistency` reports
`NotCheckable` with `TextExtractionNotPermitted`. See [what changed for encrypted invoices](blattkern-0.12.1.md).

`HybridPdf.Create` also takes the XML as bytes or streams. By default, BT-24 selects the
profile. The profile determines the file name (`factur-x.xml` or `xrechnung.xml`) and
`/AFRelationship` (`Data` for MINIMUM and BASIC WL, `Alternative` otherwise).
`HybridPdfOptions` lets you set the profile, file name, relationship and timestamp.

Set `HybridPdfOptions.Profile` when BT-24 is not one of the identifiers in `InvoiceProfiles`. The
[XRechnung extension and CVD](#embed-an-xrechnung) need it, for example. From 2.0.0, `Create` throws an `ArgumentException`
if BT-24 denotes a known profile and the selected one is different. Raitung 1.x labelled the PDF
with the selected profile, so an XRechnung could be marked as MINIMUM. Leave the option unset, or
change BT-24 before writing the XML.

A carrier the pre-flight check rejects raises a `HybridPdfException`
whose `Problems` say why. `HybridPdf.Check` returns them without creating anything. The
exception's `IsLimitExceeded` is true if the PDF or a font from your `FontResolver` exceeded a
size, nesting or parser limit. To check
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
file with the document. With a fixed timestamp and the same version of Blattkern, the same
input produces the same output.

`HybridPdf.Extract` searches embedded and associated files for `factur-x.xml`,
`zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` and `xrechnung.xml`, ignoring case.
For a signed or encrypted carrier, an existing invoice, missing fonts used for painting
or clipping, or incompatible device colours, check `HybridPdfException.Problems`.
Some problems allow [opt-in repairs](#repair-a-carrier-before-embedding-the-invoice).

### Embed an XRechnung

For an XRechnung 3.0 in CII, `HybridPdf.Create` writes these values together:

| Value | XRechnung 3.0 | The five Factur-X profiles |
| --- | --- | --- |
| File name | `xrechnung.xml` | `factur-x.xml` |
| `/AFRelationship` | `Alternative` | [As in the table above](#choose-the-factur-x-release) |
| XMP conformance level | `XRECHNUNG` | The name of the profile |
| XMP `fx:Version` | `3.0` | `1.0` |

Raitung 1.x wrote `1.0` as the version of an XRechnung. The four XRechnung PDFs in the official ZUGFeRD 2.6 package
use `3.0`, and official samples for XRechnung 2.1 use `2.1`. Mustang 2.27.0 accepts both `1.0` and `3.0`, so existing
PDFs still pass it. It rejects `2p1`, which one example in the Factur-X 1.10 text shows. The invoice XML and its
validation are the same as before. If a recipient still expects `1.0`, set the profile to
`InvoiceProfiles.XRechnung with { FacturXVersion = "1.0" }`.

`InvoiceProfiles` doesn't know the identifiers of older XRechnung versions, so you set the profile for them. Set
`FacturXVersion` to the version in BT-24 as well, for example `"2.3"`, or the PDF says `3.0`.

These values only describe the PDF. They don't say that the XML is valid, and the version in the XML is the one in BT-24.
A PDF isn't an XRechnung itself: section 6.1 of the [XRechnung 3.0.2 specification][xr-302] says that invoices in hybrid
formats don't conform to it. If the recipient asks for an XRechnung, send the XML file on its own.

We found no published rule or official example that says how to label a PDF with the XRechnung extension or CVD. Raitung
doesn't choose for you: `Create` throws an `ArgumentException` until you set `HybridPdfOptions.Profile`. With
`InvoiceProfiles.XRechnung` you get the values above. Agree on them with the recipient.

[xr-302]: https://xeinkauf.de/app/uploads/2024/07/302-XRechnung-2024-06-20.pdf

### Embed an existing invoice XML file

Start with a PDF that already displays the invoice and its CII XML file (for example, Factur-X or
ZUGFeRD 2.x). Save the following .NET 10 file as `HybridInvoice.cs`. It embeds the XML, saves a
new PDF, then reopens that file to read the invoice number and issue date. It also checks that the
extracted XML matches the input byte for byte.

```csharp
#:package Raitung.Pdf@2.1.1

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

## Check the labels of a hybrid PDF

A PDF can say that it carries a MINIMUM invoice while the XML inside is EN 16931. The XML is still valid, so
`ValidatePdf` reports `Valid`. `HybridPdf.CheckMetadata` compares the labels of the PDF with the invoice it carries:

```csharp
PdfMetadataReport labels = HybridPdf.CheckMetadata(hybrid);
Console.WriteLine($"{labels.AttachmentName}: {labels.Status}");
foreach (PdfMetadataCheck finding in labels.Findings)
{
    Console.WriteLine($"{finding.Field} {finding.Outcome}: {finding.Message}");
}
```

| `labels.Status` | How to interpret it |
| --- | --- |
| `Consistent` | No label contradicts the invoice. `Findings` can still hold information. |
| `Contradictory` | A label says something else than the invoice or the attachment. |
| `Incomplete` | Nothing contradicts the invoice, but a label is missing or can't be judged, for example because BT-24 isn't a known profile. |
| `NotCheckable` | The PDF has no invoice, or several that can't be told apart. `CompetingFileNames` then lists them. |

| Field | Compared with |
| --- | --- |
| `ConformanceLevel` | The profile that BT-24 in the XML denotes |
| `DocumentFileName` | The names of the attachment |
| `DocumentType` | `INVOICE` |
| `Version` | `1.0`, or `3.0` for an XRechnung 3.0. A difference is only information. |
| `AttachmentName` | The file name of the profile |
| `AssociatedFile` | Whether the catalog lists the attachment under `/AF` |
| `Relationship` | `Data` for MINIMUM and BASIC WL, `Alternative` otherwise |

- **Countries:** Germany requires `Alternative` for BASIC, EN 16931 and EXTENDED. France also allows `Source` and `Data`.
  Raitung doesn't know which rules apply to you, so these two are `NotAssessed` and only information.
- **Releases:** Factur-X 1.09.2 and 1.10 use the same labels, so there is no release to select. For PDFs with a ZUGFeRD 1.0
  or 2.0 label the version and an unusual relationship aren't judged, unless PDF doesn't define the relationship at all.
- **`Unspecified`:** A relationship with this value makes no claim, so it is `NotAssessed` and the report `Incomplete`.
- **XRechnung:** If BT-24 of a CII invoice says that it is an XRechnung, `Notices` says that the PDF
  [isn't one itself](#embed-an-xrechnung).

This check, XML validation, the visible text and PDF/A conformance answer four different questions, and none of them
replaces another. A blank page with a valid invoice attached can have consistent labels.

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
| `NotCheckable` | Inspect `NotCheckableReason`. Possible causes include a missing attachment, unreadable CII, insufficient or unreliable text, a page the parser cannot read and a PDF that forbids copying its text. |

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
The same carrier, XML, options, timestamp and Blattkern version produce identical bytes.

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
MacRoman encoding. A `/Differences` array may name only known characters. Blattkern checks embedding permissions and the mapping
and advance of each character used with that font, including invisible ones.

On refusal, `HybridPdf.Check` and `HybridPdfException.Problems` identify the affected font
dictionary and give a typed reason.

| Problem kind | Reason |
| --- | --- |
| `FontUnavailable` | The resolver returned `null`, or font embedding was requested without a resolver. |
| `FontEmbeddingForbidden` | The font's permissions forbid full outline embedding. |
| `IncompatibleFontMetrics` | The width table is missing or malformed, or a used glyph's advance differs by more than 0.5 units on the PDF's 1000-unit scale. |
| `FontNameMismatch` | The name or style conflicts with the carrier or the metadata cannot establish the match. |
| `UnsupportedFontEncoding` | The encoding is missing, unsupported or has a `/Differences` array that cannot be verified. |
| `IncompatibleFontMapping` | A used code has no matching character or glyph. |
| `UnsupportedFont` | The font type or program is unsupported or malformed. |
