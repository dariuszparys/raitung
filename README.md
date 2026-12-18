# ![Raitung](https://raw.githubusercontent.com/dariuszparys/raitung/main/assets/raitung.svg)

Raitung is a C# library that creates, reads and validates German and European e-invoices
(EN 16931 in the ZUGFeRD / Factur-X hybrid PDF form and as XRechnung XML) on .NET 10, without
native or Java dependencies at run time.

## The name

*Raitung* is an old German word for rendering accounts: the statement of income and expenses
that anyone who managed someone else's money had to present at regular intervals
([Deutsches Rechtswörterbuch: Reitung](https://www.rzuser.uni-heidelberg.de/~cd2/drw/e/re/itun/reitung.htm)).
It comes from the verb *raiten*, "to calculate, to render an account, to pay"; in miners'
language it meant rendering the account of a mine's housekeeping
([Grimm, Deutsches Wörterbuch: rait](https://www.dwds.de/wb/dwb/rait)). The word survives in
Austrian administrative history ([Wien Geschichte Wiki: Rait…](https://www.geschichtewiki.wien.gv.at/Rait%E2%80%A6)).

Where *raiten* comes from is disputed. Grimm relates it to Old High German *reiti*, "ready": to
count is to set out, to make ready, perhaps first the price of a purchase. The Wien Geschichte
Wiki derives it from the Latin *ratiocinor*, "to calculate".

An invoice is a small *Raitung*: an account of what is owed, which this library writes, reads
and checks.

## Status

Raitung 1.6.0 adds the optional `Raitung.Documents` package.
[Open an incoming invoice](https://github.com/dariuszparys/raitung/blob/v1.6.0/README.md#open-an-incoming-invoice)
from CII, UBL or a hybrid PDF and keep the original XML byte for byte.
You can [inspect supporting documents](https://github.com/dariuszparys/raitung/blob/v1.6.0/README.md#inspect-supporting-documents)
even when the invoice is missing a field needed to read the model.

```sh
dotnet add package Raitung.Documents --version 1.6.0
```

For offline validation of UBL invoices and credit notes against Peppol BIS Billing 3.1.0 on .NET 10,
select `PeppolBillingRelease.V310`. Existing Peppol loader calls continue to select 3.0.22.
Install `Raitung` for the CII model, `Raitung.Ubl` for UBL, `Raitung.Pdf` for
hybrid PDFs, `Raitung.Validation` for invoice validation, or `Raitung.Validation.Pdf` to
validate the invoice inside a hybrid PDF. `Raitung.Pdf.Rendering` provides the optional A4 invoice
renderer. `Raitung.Schematron` can also be used independently. Opening an invoice with
`Raitung.Documents` does not require validation rules.

`Raitung.Pdf` and `Raitung.Pdf.Rendering` pin [Blattkern 0.8.1](https://github.com/dariuszparys/blattkern/releases/tag/v0.8.1).
If your app references Blattkern directly, use that exact version.
See [Changes for existing callers](https://github.com/dariuszparys/raitung/blob/v1.6.0/docs/blattkern-0.8.1.md#changes-for-existing-callers)
for how to interpret PDF consistency results when some visible text cannot be decoded.
If you are upgrading from `1.0.0-alpha.1` and call `ValidatePdf`, add a reference to
`Raitung.Validation.Pdf`. The method and its namespace are the same.

Before upgrading, check the [versioning and support policy](https://github.com/dariuszparys/raitung/blob/main/docs/versioning.md)
and [release notes](https://github.com/dariuszparys/raitung/releases).
See the [roadmap](https://github.com/dariuszparys/raitung/blob/main/ROADMAP.md) for planned library work.

The core package includes:

- the EN 16931 semantic model as immutable records (parties, payment instructions, allowances and
  charges, lines, VAT breakdown, totals), for invoices (380) and credit notes (381);
- totals calculation with EN 16931 rounding, and a check of stored totals against BR-CO-10 to BR-CO-17;
- a CII (UN/CEFACT D22B, Factur-X 1.09.2) writer and reader;
- XSD validation against the bundled schema of the profile (the FeRD schemas of the Factur-X
  profiles, UN/CEFACT D16B for XRechnung), with line and position for each error;
- profiles (BT-24) and code lists as data;
- XRechnung 3.0 support: `XRechnungInvoice.Prepare` sets the XRechnung specification identifier and
  business process, `XRechnungInvoice.Check` reports the data the BR-DE rules demand (with their
  rule IDs and severities) before anything is written, and `LeitwegId` checks and builds Leitweg-IDs
  (form and MOD 97-10 check digits, KoSIT format specification 2.0.2).

The package is trimming- and Native AOT-compatible and has no dependencies.

`src/Raitung.Ubl` writes and reads OASIS UBL 2.1 `Invoice` and `CreditNote` documents with the
CEN EN 16931 UBL binding. Credit note codes become a `CreditNote` and other codes an `Invoice`.
The writer is deterministic and the reader skips unknown elements. Since 1.1.0, Raitung preserves
XRechnung extension data and writes type code 81 as `Invoice` for this profile. The few terms UBL
cannot hold as the model does are listed in [docs/decisions.md](https://github.com/dariuszparys/raitung/blob/main/docs/decisions.md) (M4). It is
Native AOT-compatible and depends on the core package only.

`src/Raitung.Documents` opens standalone XML and hybrid invoices, preserves the original
XML and exposes supporting files independently of model reading. It depends on the core,
`Raitung.Ubl` and `Raitung.Pdf`. CI tests the packed reader under Native AOT.

`src/Raitung.Pdf` turns an existing PDF
into a PDF/A-3b hybrid invoice (Factur-X / ZUGFeRD 2.x / XRechnung in CII) and extracts the XML
again:

- the invoice XML is added by an appended incremental update, so the original PDF's bytes stay
  unchanged; the update adds XMP metadata (merged into existing XMP), an sRGB output intent when
  the PDF has none, and the XML as an embedded, associated file;
- the output is deterministic: with a fixed timestamp, the same input gives the same bytes;
- a pre-flight check reports typed errors for unsuitable carriers, including encrypted or signed PDFs,
  PDFs with missing fonts used for painting or clipping, incompatible device colours or an existing invoice.
  Callers can supply missing TrueType fonts and opt in to repairs for image interpolation, annotation print flags and actions;
- extraction finds `factur-x.xml`, `zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` and
  `xrechnung.xml`, in any case, in the embedded files or the associated files.
- a consistency check compares the visible text of a hybrid PDF with its embedded CII invoice
  (invoice number, dates, VAT identifiers, IBAN and totals) and reports values that are missing
  or different; it does not read scanned pages.

It is Native AOT-compatible and depends on the core package and Blattkern.

`src/Raitung.Schematron` is an ISO Schematron engine with an XPath 2.0 subset and
`xsl:function`, written in C# without dependencies. Rules are compiled once and can be used from
any number of threads. Where Saxon (which the KoSIT validator and Mustang run) departs from the
XPath specification, the engine follows Saxon and reports a notice whenever that changes a result.
Its findings match Saxon's on every document of the test corpora (see "Oracle" below).
`document()` reads only files supplied with the rules; a construct the engine does not implement
is an error when the rules are loaded, never a silent pass.

`src/Raitung.Validation` validates e-invoices in CII and UBL:

- the format first: well-formedness and the XSD of the scenario; a format error ends the
  validation;
- then the Schematron rule sets of the scenario that the specification identifier (BT-24) selects:
  the FeRD rules for the Factur-X / ZUGFeRD profiles MINIMUM to EXTENDED, and the scenarios of the
  KoSIT configuration for XRechnung 3.0.2 (CEN EN 16931 1.3.16 plus XRechnung 2.6.0 rules, with the
  KoSIT severity overrides);
- an opt-in Peppol BIS Billing check for UBL 2.1 Invoice and CreditNote using OpenPeppol's paired
  EN 16931 and Peppol billing rules from release 3.0.22 or 3.1.0;
- a report with a status (valid, invalid, or not checkable with the reason), format findings apart
  from business-rule findings, and per finding the rule ID, severity (from the rule's flag, as the
  KoSIT validator derives it), outcome, location, line and message.

With `ValidationScenarios.KoSit` it gives the KoSIT validator's verdict on every document of the
test corpora. The CEN EN 16931 rules are licensed under EUPL-1.2 and are not bundled; see
[CEN rules](#cen-rules).

`src/Raitung.Validation.Pdf` adds
`ValidatePdf` to the validator: it extracts the invoice from a hybrid PDF and validates the XML.
The PDF/A conformance of the container is not checked, nor whether the PDF shows what the XML
says; `HybridPdf.CheckConsistency` in the PDF package compares that. It is Native AOT-compatible and depends on
the validation package and the PDF package.

The feasibility spikes for M2 and M3 are under `spike/`; they
are throwaway code. Design decisions are in
[docs/decisions.md](https://github.com/dariuszparys/raitung/blob/main/docs/decisions.md).

## Usage

```csharp
using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

var invoice = InvoiceCalculator.Calculate(new Invoice
{
    Number = "RE-2026-1000",
    IssueDate = new DateOnly(2026, 12, 3),
    CurrencyCode = "EUR",
    PaymentDueDate = new DateOnly(2027, 1, 2),
    Seller = new Party
    {
        Name = "Muster Software GmbH",
        VatIdentifier = "DE123456789",
        Address = new PostalAddress { City = "Berlin", CountryCode = "DE" },
    },
    Buyer = new Party
    {
        Name = "Beispiel AG",
        Address = new PostalAddress { City = "München", CountryCode = "DE" },
    },
    Lines =
    [
        new InvoiceLine
        {
            Id = "1",
            Quantity = 12m,
            UnitCode = UnitCodes.Hour,
            Price = new PriceDetails { NetPrice = 95.00m },
            VatCategoryCode = VatCategoryCodes.StandardRate,
            VatRate = 19m,
            Item = new Item { Name = "Consulting" },
        },
    ],
});

byte[] xml = CiiWriter.ToBytes(invoice);                    // deterministic UTF-8 CII
ValidationReport report = CiiSchemaValidator.Validate(xml); // XSD; the profile comes from BT-24
Invoice read = CiiReader.Read(xml);                         // read == invoice
```

`InvoiceCalculator.Calculate` fills in line net amounts, the VAT breakdown and the document totals.
For a Factur-X MINIMUM invoice, supply its header data and stored totals directly; `Calculate`
returns such an invoice unchanged. The profile excludes lines, their net total (BT-106) and the
allowance and charge totals (BT-107, BT-108). The reader returns `null` for the net total and the
writer omits all three. Setting BT-24 alone does not convert a detailed invoice to the MINIMUM profile.

`CiiWriter` writes the model as it is and does not recalculate. `TotalsVerifier.Verify` reports
totals that do not match the lines, with the rule ID (BR-CO-10 to BR-CO-17).

### Identify an incoming document

The optional `Raitung.Documents` package identifies the outer format separately from the invoice
syntax. Detection needs neither a filename nor validation rules.

```csharp
using Raitung.Documents;

InvoiceDocumentInfo info = InvoiceReader.Detect(input);  // byte[] or Stream
Console.WriteLine($"{info.Container} {info.Syntax} {info.SpecificationIdentifier}");
```

A `%PDF-` signature gives `Pdf` with no syntax or identifier. A PDF may have no invoice.
For `Xml`, the root name and namespace identify `Cii`, `UblInvoice` or `UblCreditNote`.
The first BT-24 is returned as written, even if unfamiliar. A missing BT-24 gives `null`.
Detection checks the entire XML for well-formedness without building a model or validating it.

Streams may be non-seekable. Detection starts at the current position, reads five bytes for
a PDF or through the end of the XML (up to 64 MiB) and leaves the stream open. Inspect
`InvoiceDocumentException.Error` for `UnsupportedInput`, `MalformedXml` (including prohibited
DTDs) or `LimitExceeded`. Stream I/O exceptions propagate.

### Open an incoming invoice

Use `Raitung.Documents` for opening and model reading. Add `Raitung.Validation` for the
validation step in this example. Validation uses the original bytes, so it can also report
problems in XML that cannot be read into an `Invoice`. Some scenarios need [CEN rules](#cen-rules).

```csharp
using Raitung;
using Raitung.Documents;
using Raitung.Validation;

InvoiceDocument document = InvoiceReader.Open(input);  // byte[] or Stream
var report = new InvoiceValidator().Validate(document.Xml.ToArray());
Console.WriteLine($"{document.Container} {document.Syntax} {document.SpecificationIdentifier}");
Console.WriteLine($"{document.AttachmentName} {report.Status}");

try
{
    Invoice invoice = document.ReadInvoice();
    Console.WriteLine(invoice.Number);
}
catch (InvoiceReadException error)
{
    Console.WriteLine(error.Message);  // document.Xml and report are still available
}
```

Open once. There is no need to run `Detect` first. The reader keeps the standalone XML or
the decoded attachment byte for byte, including a byte order mark. The caller can reuse
the input array or dispose the stream. `ReadInvoice()` calls the CII or UBL reader on demand.

For PDFs, `Open` uses `HybridPdf.ExtractWithXmp` and reports the chosen name in
`AttachmentName`. The XML root determines the syntax even inside a PDF. Standalone XML
has no attachment name. Opening a PDF checks neither its visible text nor PDF/A conformance.

`Open` reads from the current stream position to EOF on success, including for a
`MemoryStream`. It never rewinds or closes the stream. A failure can leave it partway
through the input. The maximum PDF size is 512 MiB and the standalone or decoded XML
limit is 64 MiB. I/O exceptions propagate. Inspect `InvoiceDocumentException.Error`
for the XML diagnostics above, `UnreadablePdf`, `MissingInvoice` or `AmbiguousInvoice`.
For ambiguity, `CompetingFileNames` includes duplicate names from distinct file specifications.

### Limit an incoming upload

Pass `InvoiceReaderOptions` to either `Open` overload or use `OpenAsync` for a cancellable
stream read. This example uses a 20 MiB upload limit and a 2 MiB XML limit.

```csharp
using Raitung.Documents;

var limits = new InvoiceReaderOptions
{
    MaximumInputBytes = 20 * 1024 * 1024,
    MaximumXmlBytes = 2 * 1024 * 1024,
};
InvoiceDocument document = await InvoiceReader.OpenAsync(stream, limits, cancellationToken);
```

| Limit | Default and ceiling | What counts |
| --- | --- | --- |
| `MaximumInputBytes` | 512 MiB | The entire PDF or standalone XML, starting at the current position |
| `MaximumXmlBytes` | 64 MiB | Standalone XML or decoded bytes of each invoice candidate read from the PDF |

Both limits are inclusive and must be positive. Standalone XML must fit both. The reader
counts actual bytes, including any BOM. A forward-only stream may advance one byte beyond
a limit to distinguish EOF. With an XML budget under five bytes, it can read up to the
five-byte PDF signature while that signature remains possible. `Detect`, `Open` and
`OpenAsync` also limit XML nesting to 256 elements including the root. A limit failure
gives `InvoiceDocumentError.LimitExceeded`.

The PDF parser retains its own limits. During extraction the reader stops copying decoded
bytes at a lower XML budget. If the engine needs to resolve separate Unicode and standard
payloads, it may decode up to its own 64 MiB ceiling before the reader checks the result.
The options bound accepted input and XML sizes. Allow additional memory for parsing.

`OpenAsync` leaves the stream open and consumes it through EOF on success. It passes
the token to asynchronous reads and PDF operations and checks it between reads, during
XML scanning and before returning. A read that ignores the token must finish first.
Cancellation throws `OperationCanceledException` and can leave the stream partway through
the upload. The reader never returns partial XML. Model reading and validation are separate,
synchronous calls.

### Inspect supporting documents

`InvoiceDocument.SupportingDocuments` lists the BG-24 entries in XML order, even when
`ReadInvoice()` fails on a missing invoice field. For a PDF, only the selected invoice's
XML contributes entries. Each entry can contain a reference, a description, an external
location and an embedded file. Filenames can repeat.

```csharp
using System.Linq;
using Raitung;
using Raitung.Documents;

var document = InvoiceReader.Open(input);
var delivery = document.SupportingDocuments.FirstOrDefault(item => item.Reference == "Delivery");
Attachment? file = delivery?.ReadAttachment(maximumBytes: 2 * 1024 * 1024);
if (file is not null)
{
    Console.WriteLine(file.Content.Length);
}
```

Listing reads metadata once. `HasAttachment` indicates a BT-125 element. Each
`ReadAttachment` call scans the saved XML up to that entry and decodes only its file.
An absent element returns `null`, an empty one yields zero bytes. A missing filename or
MIME code, or invalid Base64, gives `InvoiceDocumentError.MalformedAttachment` for that
file. Other entries remain available.

The input and XML limits apply when opening. The optional positive `maximumBytes`
limits this file's decoded bytes inclusively (default 64 MiB). An overrun gives
`LimitExceeded`. The reader never fetches a URL or writes a file. Treat names, MIME
codes, locations and contents as untrusted input. Choose your own storage paths.

### Hybrid PDF

With the optional `Raitung.Pdf.Rendering` package, the calculated invoice above supplies both the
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

`HybridPdf.Create` also takes the XML as bytes or streams. `HybridPdfOptions` sets the profile
(otherwise taken from BT-24 in the XML), the attachment's file name and `/AFRelationship` (per
profile by default: `factur-x.xml` or `xrechnung.xml`; `Alternative`, or `Data` for MINIMUM and
BASIC WL) and the timestamp. A carrier the pre-flight check rejects raises a `HybridPdfException`
whose `Problems` say why; `HybridPdf.Check` returns them without creating anything. The check is
not a PDF/A validator: run veraPDF on your own carriers once, as the conformance gate below does
for the test carriers.

Pre-flight and writing each allow 250,000 parsed PDF values and operators by default. For a known
carrier with a long page content stream, pass a higher limit for that call. The byte and nesting
limits still apply.

```csharp
var options = new HybridPdfOptions { MaximumParsedValues = 2_000_000 };
byte[] hybrid = HybridPdf.Create(carrier, invoice, options);
```

Pass the same options to `HybridPdf.Check(carrier, options)` to run pre-flight on its own.

#### Repair a carrier before embedding the invoice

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

#### Supply a missing TrueType font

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
works. Since [Blattkern 0.7.0](https://github.com/dariuszparys/raitung/blob/main/docs/blattkern-0.7.0.md),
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

#### Embed an existing invoice XML file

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

### UBL and XRechnung

```csharp
using Raitung.Ubl;
using Raitung.XRechnung;

var xrechnung = XRechnungInvoice.Prepare(invoice with          // BT-24 and BT-23 of XRechnung 3.0
{
    BuyerReference = LeitwegId.Create("04011000", "12345"),    // the Leitweg-ID 04011000-12345-03
    Seller = invoice.Seller with
    {
        ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
        Address = new PostalAddress { City = "Berlin", PostCode = "10115", CountryCode = "DE" },
        Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
    },
    Buyer = invoice.Buyer with
    {
        ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
        Address = new PostalAddress { City = "München", PostCode = "80331", CountryCode = "DE" },
    },
    Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
    PaymentInstructions = new PaymentInstructions
    {
        TypeCode = PaymentMeansCodes.SepaCreditTransfer,
        CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
    },
});
ValueList<ValidationIssue> missing = XRechnungInvoice.Check(xrechnung); // BR-DE data; empty here

byte[] ubl = UblWriter.ToBytes(xrechnung);                     // UBL 2.1 Invoice
Invoice fromUbl = UblReader.Read(ubl);                          // fromUbl == xrechnung
byte[] cii = CiiWriter.ToBytes(xrechnung);                      // the same XRechnung in CII
```

`XRechnungInvoice.Check` is a check of the data, not a validation: it reports what XRechnung
requires beyond EN 16931 (buyer reference, seller contact, payment means that match the payment
data, cash discount lines, and so on), and warns when a buyer reference looks like a Leitweg-ID
but has wrong check digits. The verdict comes from the validator below, which needs the CEN rules
for XRechnung. `LeitwegId.IsValid` and `LeitwegId.Check` test a Leitweg-ID on its own.

An XRechnung in CII can also be embedded in a PDF: `HybridPdf.Create` takes the profile from BT-24
and names the attachment `xrechnung.xml`.

For an **XRechnung extension** invoice, call `XRechnungInvoice.PrepareExtension(invoice)` and
write it with `UblWriter.ToBytes`. Each invoice line can have ordered `SubLines`, and each
`SubInvoiceLine` can have children of its own. The reader preserves missing quantities and prices
on sub-lines, as found in the official test suite.
`Invoice.ThirdPartyPayments` holds payment type, amount and description. The invoice calculator
includes those amounts in the amount due and counts only top-level lines in document and VAT totals.
Reading and rewriting an extension invoice preserves these terms and embedded XML attachments.
The CII and UBL CreditNote writers reject a model with sub-lines or third party payments because
the XRechnung 3.0.2 binding for those groups is specific to UBL Invoice.

### Validation

To find the first Raitung version that supports a rule set, where to obtain the rules, and how the
choice affects an invoice verdict, see the [standards compatibility table](https://github.com/dariuszparys/raitung/blob/main/docs/standards-compatibility.md).

```csharp
using Raitung.Validation;

var validator = new InvoiceValidator();                         // the rules for Factur-X are embedded
InvoiceValidationReport result = validator.Validate(xml);       // a byte[] or a Stream
foreach (ValidationFinding finding in result.Findings)
{
    Console.WriteLine(finding);                                 // kind, severity, rule ID, message
}
```

`result.Status` is `Valid`, `Invalid` or `NotCheckable`. A document is invalid when it is not
well-formed, violates the schema (`FormatFindings`), or breaks a rule whose effective severity is
an error; warnings and information do not make it invalid. It is not checkable when no scenario
matches its specification identifier, when a rule could not be evaluated (a dynamic error, listed
as a finding with outcome `Error`), or when a rule set the scenario needs was not supplied.
`result.RuleSets` tells which rule sets ran, and `result.Notices` lists, among others, every place
where the Saxon-compatible evaluation changed a result (`InvoiceValidatorOptions.SaxonCompatible`
turns it off).

To validate the invoice inside a hybrid PDF, install `Raitung.Validation.Pdf`. It adds
`ValidatePdf` to the validator, in the same namespace:

```csharp
InvoiceValidationReport fromPdf = validator.ValidatePdf(hybrid);    // the embedded XML only
```

`fromPdf.AttachmentName` is the file name of the attachment. A PDF that cannot be read or has no
invoice attachment gives an invalid report with one format finding.

To follow the same selection as `HybridPdf.ExtractWithXmp`, opt in for each check.

```csharp
var validation = validator.ValidatePdfWithXmp(hybrid);
var comparison = HybridPdf.CheckConsistencyWithXmp(hybrid);
if (validation.CompetingFileNames.Count > 0)
{
    Console.WriteLine(string.Join(", ", validation.CompetingFileNames));
}
else
{
    Console.WriteLine($"{validation.AttachmentName} {validation.Report.Status} {comparison.Report.Status}");
}
```

When XMP cannot choose between embedded invoices, neither check runs. Validation reports one
format error and comparison reports `NotCheckable` with reason `AmbiguousInvoice`. Both list
the competing names, including duplicates. A missing invoice leaves both lists empty and gives
`NoInvoice` for comparison. An unreadable PDF still gives a format error in validation and throws
`HybridPdfException` in comparison. The original methods keep their filename priority.

By default the identifier `urn:cen.eu:en16931:2017` in CII selects the Factur-X EN 16931 profile
with the FeRD rules, as Mustang checks it. To check exactly as the KoSIT validator does (D16B schema
and the CEN rules for that identifier too), pass `Scenarios = ValidationScenarios.KoSit`.

### Validate a Peppol BIS Billing document

When an incoming UBL Invoice or CreditNote is intended for Peppol BIS Billing, choose
`ValidationScenarios.PeppolBilling`. It selects the UBL schema by the root element and checks
the specification identifier (BT-24) and business process identifier (BT-23) against the rules.
The scope is the invoice XML. Peppol transport and envelope validation are separate from this check.

From the repository root, run `just fetch-peppol-rules 3.1.0` to download and verify
`CEN-EN16931-UBL.sch` and `PEPPOL-EN16931-UBL.sch`. Deploy the files together and select
their release when loading them. Validation then runs offline.

```csharp
using Raitung.Validation;

var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    Scenarios = ValidationScenarios.PeppolBilling,
    PeppolBillingRules = PeppolBillingRules.FromDirectory(".tools/rules/peppol-3.1.0", PeppolBillingRelease.V310),
});
using var invoice = File.OpenRead("invoice.xml");
var report = validator.Validate(invoice);
Console.WriteLine(report.Status);
if (report.Status == ValidationStatus.NotCheckable)
{
    Console.WriteLine(report.NotCheckableReason);
}
foreach (var finding in report.Findings)
{
    Console.WriteLine($"{finding.Source} {finding.RuleId} {finding.Location}: {finding.Message}");
}
foreach (var rules in report.RuleSets)
{
    Console.WriteLine($"{rules.Name} {rules.Version} {rules.State}");
}
```

To reproduce a 3.0.22 verdict, run `just fetch-peppol-rules 3.0.22` and pass
`".tools/rules/peppol-3.0.22"` with `PeppolBillingRelease.V3022`. The loader overloads without
a release argument continue to select 3.0.22. The CEN layer is 1.3.16 for 3.0.22 and 1.3.17 for 3.1.0.

The loader checks the SHA-256 of each file and throws `InvalidDataException` if it differs from
the pinned release. The report lists each rule set's version and state. A format error stops
validation before either rule set runs. If only one file is supplied, validation runs that layer
and marks the other `NotSupplied`. If a rule cannot be evaluated, the report returns
`NotCheckable` with reason `RuleErrors`, even when another rule reports a fatal finding.
Otherwise, a fatal finding gives `Invalid`. If the available rules pass, a missing layer gives
`NotCheckable` with reason `RulesNotSupplied`.
Leave `PeppolBillingRules` unset to run the UBL schema check alone.

### Consistency of a hybrid PDF

`ValidatePdf` validates the XML only. Whether the PDF shows the same invoice is a separate check in
`Raitung.Pdf`; validation verdicts do not change because of it:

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
four, a VAT identifier with spaces). The invoice number, the seller's VAT identifier, the IBAN and,
for invoices in EUR, the total with VAT are warnings; the others are information. The status is
`Consistent`, `Inconsistent` (a warning-tier value is missing, or the PDF shows another IBAN or
seller VAT identifier, reported as a `Mismatch` with both values and the page) or `NotCheckable`
with the reason: no invoice attachment, an attachment that is not readable CII, too little or
untrustworthy text, or a page the parser fails on. Findings have identifiers such as
`PDF-BT-112-NOTFOUND` and `PDF-BT-84-MISMATCH`.

`Consistent` means that no warning-tier value is missing; it is not proof that the PDF and the XML
are equal. The check has these limits:

- A PDF whose text is all scanned, converted to outlines, or in fonts without a Unicode mapping is
  not checkable. When a warning-tier value is missing and a page shows images without text, the
  report is not checkable, because the value may stand there.
- `UnresolvedGlyphPages` lists the 1-based pages with visible glyphs that could not be decoded.
  Check it or read `Notices` even when the status is `Consistent`. For example, an unreadable
  telephone icon can leave all invoice values readable. Both consistency APIs use the same
  [rules for incomplete text](https://github.com/dariuszparys/raitung/blob/main/docs/blattkern-0.8.1.md).
- A gap inside a value or touching its boundary prevents that match. A fully readable repetition
  can establish the value. Otherwise a gap may hide it, so the check reports `Unresolved`
  (for example `PDF-BT-1-UNRESOLVED`). A different readable IBAN or seller VAT identifier
  still appears as a `Mismatch` with its page. In either case, an unconfirmed warning-tier value
  makes the status `NotCheckable` with `UnreliableText` unless another reason takes precedence.
- A page that shows neither text nor images does not count as such a page: a blank page, a page
  whose text is converted to outlines or not drawn, and a page whose damaged content the parser
  skips without failing are compared like any other page. A value printed only there is not found,
  and the report is `Inconsistent`.
- Text that is present but not readable by a person is still read: white text on white, text
  hidden behind an image, very small text. Text that is not drawn (the text layer of a scan) is
  ignored.
- An invoice number may wrap across consecutive visible lines on the same page. For example,
  `INV-123` can match `INV-` at the end of one line and `123` at the start of the next.
  The text runs containing the fragments must overlap horizontally, and their baselines must be at
  most two font sizes apart. Text in neighbouring table cells does not extend either run.
  A letter or digit immediately before or after the complete number makes it part of a longer
  identifier and prevents a match. Dates, VAT identifiers, IBANs and totals each need to appear on one line.
- Rotated text (including all text on a page turned by `/Rotate`) and amounts without decimals
  other than `1.190,-` are not found.
- A value is searched anywhere in the text, not next to its label: a total of 119,00 is found if
  any other field prints 119,00.
- Only CII attachments are compared; a UBL attachment is not checkable.

### CEN rules

The XRechnung and EN 16931 scenarios need the CEN EN 16931 validation rules, which are licensed
under EUPL-1.2 and therefore not part of the packages. Download release 1.3.16 from
[ConnectingEurope/eInvoicing-EN16931](https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-1.3.16)
(`en16931-cii-1.3.16.zip`, SHA-256 `1cd53cb8a84d38aedc82c0caede217da983a7934dd663f793a092fd66443c561`;
`en16931-ubl-1.3.16.zip`, SHA-256 `bafada015efbc5248bf5e05ad2191e1d9833ef96e9dd5f4bce420a747342da85`)
and pass them in:

```csharp
CenRules cen = CenRules.FromArchives(File.OpenRead("en16931-cii-1.3.16.zip"), File.OpenRead("en16931-ubl-1.3.16.zip"));
// or CenRules.FromDirectory("rules/cen-1.3.16") with cii/ and ubl/ unpacked below it,
// or CenRules.FromSchematron(ciiStream, ublStream) with the preprocessed .sch files
var xrechnung = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = cen });
```

`eng/fetch-cen-rules.sh` (`just fetch-cen-rules`) downloads and verifies both archives and unpacks
them for `FromDirectory`. Other releases are accepted; the report then notes that they are not the
tested release. Without the CEN rules, an XRechnung document is never reported valid: it is invalid
when the XRechnung rules find an error, and otherwise not checkable (`RulesNotSupplied`).

A complete example that publishes with Native AOT is in
[samples/Raitung.Samples.Aot](https://github.com/dariuszparys/raitung/blob/main/samples/Raitung.Samples.Aot/Program.cs).

## Thread safety and throughput

For a web service, load the rules once at startup and reuse the configured validator across requests.

| Type | What can run concurrently |
| --- | --- |
| `CiiWriter`, `UblWriter` | Call the static methods on the same immutable invoice. Give each write its own output stream. |
| `CiiReader`, `UblReader` | Call the static methods on the same read-only bytes. Each call creates its own reader. |
| `HybridPdf` | Call the static methods with shared read-only carrier and XML bytes. Shared options need a thread-safe `FontResolver` if supplied. Set `Timestamp` for repeatable output. |
| `InvoiceValidator` | Share one instance, including its options, for concurrent `Validate` and `ValidatePdf` calls. |
| `CenRules` | Share one loaded instance across threads and validators. Loading a new instance compiles the rules again. |
| `CiiSchemaValidator` | Call the static methods concurrently, including for the same profile. Each call keeps its own reader and findings. |

Keep streams private to a call, since even reading advances their position. Leave input buffers
unchanged while in use, including attachment and font bytes.

See the [benchmarks and raw samples](https://github.com/dariuszparys/raitung/tree/main/benchmarks)
for time and managed allocations per document. Run `just benchmark` on your target machine.
The parallel check runs in CI and locally with `just stress`.

## Requirements

- .NET SDK 10
- Docker for the external validators (Mustang, veraPDF, KoSIT), and Poppler's `pdftoppm` for the
  conformance gate's visual checks. These are test tools only.
- [just](https://github.com/casey/just), optional, to run the recipes in `justfile`

## Build and test

```bash
just build
```

```bash
just test
```

To publish the sample with Native AOT and run it, use the commands below. The sample writes a
Factur-X hybrid PDF, an XRechnung and a Peppol BIS Billing invoice. The two fetch steps provide
the rules for the UBL validations.

```bash
just fetch-cen-rules
just fetch-peppol-rules 3.1.0
just publish-sample 3.1.0
```

To check the generated sample invoices with the Mustang validator in Docker:

```bash
just mustang
```

The conformance gate checks single- and multipage German invoices and English credit notes and every hybrid
invoice made from the generated test carriers, including the opt-in repairs, Factur-X, XRechnung in
CII and the AOT sample's PDF if published. Each must pass veraPDF
(PDF/A-3b) and Mustang, and
every negative probe must fail. It runs both validators in Docker and downloads the Mustang jar on
the first run. CI runs the gate before every release and on pull requests unless they change only
unpackaged documentation or issue and pull request templates. This README ships in every package,
so editing it still runs CI.
For the TrueType fixtures, including the Regular and Bold aliases, Poppler renders the original
carrier with the supplied fonts and the hybrid with their embedded copies. The gate requires
identical grayscale pixels at 144 dpi.

```bash
just conformance
```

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
`just pack`.

### Oracle

The oracle runs Saxon-HE 12.8 on the CEN, FeRD, XRechnung and Peppol rules. The Peppol check compares
both rule sets separately, using the ISO Schematron compiler to produce the reference stylesheets.
The XRechnung tests also compare the KoSIT validator's verdicts. Tests use saved expectations under
`tests/oracle/expected/` and can run without Docker or Java. Download the CEN and Peppol rules and
examples, XRechnung test suite and hybrid PDF samples to run the tests that depend on these inputs.

```bash
just fetch-test-inputs    # pinned rule files, test suites and sample documents in .tools/
just test
```

The comparison with KoSIT's `scenarios.xml` needs `just fetch-oracles`. For the CEN and Peppol
upstream examples, generate expectations locally in `.tools/oracle/expected/` with the oracles
in Docker. Run `just oracle-refresh` to refresh all corpora, or pass their names to refresh a subset.
For example, the following commands refresh the authored and upstream Peppol corpora for both releases.

```bash
just fetch-oracles
just oracle-refresh peppol-billing peppol-billing-3.1.0 peppol-examples peppol-examples-3.1.0
```

The library's own output is one of the corpora: the sample invoices written as CII and as UBL,
EN 16931 and XRechnung (`tests/oracle/corpora/*-generated`), all of which the KoSIT validator
accepts. A test fails when the writers' output drifts from them; after a deliberate change to a
writer, rewrite them and refresh their expectations:

```bash
just update-generated-corpora
just oracle-refresh cii-generated ubl-generated
```

## Limitations

Raitung follows the published specifications and is tested against the KoSIT validator and Mustang, but its
validation result is not a legal or tax assessment of an invoice. The official KoSIT validator remains the reference
for XRechnung. The bundled rules are those of the releases named above; when KoSIT, FeRD or CEN publish new
releases, the packages must be updated to follow them.

## Contributing and security

See [CONTRIBUTING.md](https://github.com/dariuszparys/raitung/blob/main/CONTRIBUTING.md) for how to build,
test and submit changes. Report vulnerabilities privately as described in
[SECURITY.md](https://github.com/dariuszparys/raitung/blob/main/SECURITY.md).

## License

Apache-2.0. See [LICENSE](https://github.com/dariuszparys/raitung/blob/main/LICENSE) and [NOTICE](https://github.com/dariuszparys/raitung/blob/main/NOTICE). The bundled Factur-X XSDs, the FeRD and XRechnung Schematron rules
and the code list data are Apache-2.0; the UN/CEFACT and OASIS UBL schemas are redistributed under
their owners' notices. The bundled sRGB ICC profile is CC0 and the renderer's Lato font is SIL OFL 1.1. See
[THIRD-PARTY-NOTICES](https://github.com/dariuszparys/raitung/blob/main/THIRD-PARTY-NOTICES). The CEN EN 16931 rules (EUPL-1.2) are not included.
