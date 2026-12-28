# Read an incoming invoice

Install `Raitung.Documents` to open a CII or UBL file or the invoice inside a hybrid PDF.
The package brings in `Raitung`, `Raitung.Ubl` and `Raitung.Pdf`. It supports Native AOT.
Opening invoices requires no validation rules. Start with the
[runnable example](../README.md#open-your-first-invoice).

## Open an incoming invoice

Use `Raitung.Documents` for opening and model reading. Add `Raitung.Validation` for the
validation step in this example. Validation uses the original bytes, so it can also report
problems in XML that cannot be read into an `Invoice`. Some scenarios need [CEN rules](validation.md#cen-rules).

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

Use `ReadWithReport()` to [inspect what was lost on import](invoice-fidelity.md#review-a-read-against-the-suppliers-xml)
or `AssessConversion()` to [compare a conversion with the original](invoice-fidelity.md#assess-a-conversion-against-the-original).

For PDFs, `Open` selects the attachment as `HybridPdf.ExtractWithXmp` does and reports the chosen name in
`AttachmentName`. The XML root determines the syntax even inside a PDF. Standalone XML
has no attachment name. Opening a PDF checks neither its visible text nor PDF/A conformance.

`Open` reads from the current stream position to EOF on success, including for a
`MemoryStream`. It never rewinds or closes the stream. A failure can leave it partway
through the input. The maximum PDF size is 512 MiB and the standalone or decoded XML
limit is 64 MiB. I/O exceptions propagate. Inspect `InvoiceDocumentException.Error`
for [XML errors](#identify-an-incoming-document), `UnreadablePdf`, `MissingInvoice` or `AmbiguousInvoice`.
For ambiguity, `CompetingFileNames` includes duplicate names from distinct file specifications.
Up to eight attachments with the same bytes don't compete.

## Identify an incoming document

Use `Detect` when you only need the outer format or XML syntax. Detection advances
the stream. For a non-seekable upload that you intend to open, call `Open` or
`OpenAsync` directly. Detection requires neither a filename nor validation rules.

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

## Limit an incoming upload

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

## Inspect supporting documents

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
file. Other entries remain available. `CiiReader` reads a CII attachment without filename or
MIME code and leaves the missing value empty.

The input and XML limits apply when opening. The optional positive `maximumBytes`
limits this file's decoded bytes inclusively (default 64 MiB). An overrun gives
`LimitExceeded`. The reader never fetches a URL or writes a file. Treat names, MIME
codes, locations and contents as untrusted input. Choose your own storage paths.
