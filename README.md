# Rechnungswerk

Rechnungswerk is a working title for a C# library that creates, reads and validates German and
European e-invoices (EN 16931 in the ZUGFeRD / Factur-X hybrid PDF form and as XRechnung XML) on
.NET 10, without native or Java dependencies at run time.

## Status

**M1, the core package, and M2, the PDF package, are done.** `src/Rechnungswerk` holds:

- the EN 16931 semantic model as immutable records (parties, payment instructions, allowances and
  charges, lines, VAT breakdown, totals), for invoices (380) and credit notes (381);
- totals calculation with EN 16931 rounding, and a check of stored totals against BR-CO-10 to BR-CO-17;
- a CII (UN/CEFACT D22B, Factur-X 1.09.2) writer and reader;
- XSD validation against the bundled Factur-X EN16931 schemas, with line and position for each error;
- profiles (BT-24) and code lists as data.

The package is trimming- and Native AOT-compatible and has no dependencies.

`src/Rechnungswerk.Pdf` (a prerelease while its PdfPig dependency is a nightly) turns an existing PDF
into a PDF/A-3b hybrid invoice (Factur-X / ZUGFeRD 2.x / XRechnung in CII) and extracts the XML
again:

- the invoice XML is added by an appended incremental update, so the original PDF's bytes stay
  unchanged; the update adds XMP metadata (merged into existing XMP), an sRGB output intent when
  the PDF has none, and the XML as an embedded, associated file;
- the output is deterministic: with a fixed timestamp, the same input gives the same bytes;
- a pre-flight check rejects, with typed errors, PDFs that an update cannot make PDF/A-3b (for
  example encrypted PDFs, fonts that are not embedded, CMYK content without a CMYK output intent,
  JavaScript) and PDFs that already carry an invoice;
- extraction finds `factur-x.xml`, `zugferd-invoice.xml`, `ZUGFeRD-invoice.xml` and
  `xrechnung.xml`, in any case, in the embedded files or the associated files.

It is Native AOT-compatible and depends on the core package and PdfPig.

Not done yet: the EN 16931 and XRechnung business rules (M3), UBL (M4) and validation of the
profiles other than EN 16931. The feasibility spikes for M2 and M3 are under `spike/`; they are
throwaway code. Design decisions are in [docs/decisions.md](docs/decisions.md).

## Usage

```csharp
using Rechnungswerk;
using Rechnungswerk.Calculation;
using Rechnungswerk.Cii;
using Rechnungswerk.CodeLists;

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
`CiiWriter` writes the model as it is and does not recalculate. `TotalsVerifier.Verify` reports
totals that do not match the lines, with the rule ID (BR-CO-10 to BR-CO-17).

### Hybrid PDF

```csharp
using Rechnungswerk.Pdf;

byte[] carrier = File.ReadAllBytes("invoice.pdf");          // the PDF that shows the invoice
byte[] hybrid = HybridPdf.Create(carrier, invoice);          // PDF/A-3b with factur-x.xml embedded

EmbeddedInvoice? embedded = HybridPdf.Extract(hybrid);       // null when there is no invoice XML
Invoice fromPdf = embedded!.ReadInvoice();                    // fromPdf == invoice
```

`HybridPdf.Create` also takes the XML as bytes or streams. `HybridPdfOptions` sets the profile
(otherwise taken from BT-24 in the XML), the attachment's file name and `/AFRelationship` (per
profile by default: `factur-x.xml` or `xrechnung.xml`; `Alternative`, or `Data` for MINIMUM and
BASIC WL) and the timestamp. A carrier the pre-flight check rejects raises a `HybridPdfException`
whose `Problems` say why; `HybridPdf.Check` returns them without creating anything. The check is
not a PDF/A validator: run veraPDF on your own carriers once, as the conformance gate below does
for the test carriers.

A complete example that publishes with Native AOT is in
[samples/Rechnungswerk.Samples.Aot](samples/Rechnungswerk.Samples.Aot/Program.cs).

## Requirements

- .NET SDK 10
- Docker, for the external validators (Mustang, veraPDF, KoSIT). They are test tools only.
- [just](https://github.com/casey/just), optional, to run the recipes in `justfile`

## Build and test

```bash
just build
```

```bash
just test
```

To publish the sample with Native AOT and run it:

```bash
just publish-sample
```

To check the generated sample invoices with the Mustang validator in Docker:

```bash
just mustang
```

To run the conformance gate for hybrid PDFs: every hybrid invoice made from the generated test
carriers (and from the AOT sample, if published) must pass veraPDF (PDF/A-3b) and Mustang, and
every negative probe must fail. It runs both validators in Docker and downloads the Mustang jar on
the first run.

```bash
just conformance
```

## License

MIT. See [LICENSE](LICENSE). The bundled Factur-X XSDs and the code list data are Apache-2.0, the
bundled sRGB ICC profile is CC0; see [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES).
