# Rechnungswerk

Rechnungswerk is a working title for a C# library that creates, reads and validates German and
European e-invoices (EN 16931 in the ZUGFeRD / Factur-X hybrid PDF form and as XRechnung XML) on
.NET 10, without native or Java dependencies at run time.

## Status

**M1, the core package, is done.** `src/Rechnungswerk` holds:

- the EN 16931 semantic model as immutable records (parties, payment instructions, allowances and
  charges, lines, VAT breakdown, totals), for invoices (380) and credit notes (381);
- totals calculation with EN 16931 rounding, and a check of stored totals against BR-CO-10 to BR-CO-17;
- a CII (UN/CEFACT D22B, Factur-X 1.09.2) writer and reader;
- XSD validation against the bundled Factur-X EN16931 schemas, with line and position for each error;
- profiles (BT-24) and code lists as data.

The package is trimming- and Native AOT-compatible and has no dependencies.

Not done yet: PDF/A-3 embedding (M2), the EN 16931 and XRechnung business rules (M3), UBL (M4) and
the profiles other than EN 16931. The feasibility spikes for M2 and M3 are under `spike/`; they are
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

## License

MIT. See [LICENSE](LICENSE). The bundled Factur-X XSDs and the code list data are Apache-2.0; see
[THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES).
