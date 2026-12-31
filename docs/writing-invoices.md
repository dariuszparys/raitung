# Write CII, UBL and XRechnung invoices

Use `Raitung` for the EN 16931 invoice model, totals and CII. Add `Raitung.Ubl` to
write a UBL invoice or credit note from the same model. Both packages support Native AOT.

Starting with a checkout price? See [Calculate from VAT-inclusive prices](checkout.md).

## Calculate totals and write CII

[Preview CII export changes](invoice-fidelity.md#preview-a-cii-export) when choosing a profile and Factur-X release.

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

byte[] xml = CiiWriter.ToBytes(invoice);   // deterministic UTF-8 CII, Factur-X 1.09.2
ValidationReport report = CiiSchemaValidator.Validate(xml, FacturXRelease.V1092); // XSD; the profile comes from BT-24
Invoice read = CiiReader.Read(xml);        // read == invoice
```

`InvoiceCalculator.Calculate` fills in line net amounts, the VAT breakdown and the document totals.
Reordering lines cannot change a sum. The calculator accumulates signed amounts exactly, including
fractions of a cent, until each rounding step. For example, a €0.01 line survives two large charges
and their reversals even if the running total exceeds the range or precision of `decimal`.
VAT groups still appear in the order of their first contribution.

Give each allowance or charge an `Amount`, or both a `BaseAmount` and a `Percentage`. Without them its amount is
unknown, so `Calculate` and the writers refuse it, and `Preview` names it. For an amount of zero, set `Amount = 0m`.
On a heading, a remark or an XRechnung sub-line, `Calculate` fills in the percentage and leaves the check to the writers.
It keeps an amount that is already there. A BASIC WL invoice always needs the `Amount`, because `Calculate` leaves it unchanged.

Calculated fields must fit exactly in `decimal` after rounding. The calculator drops trailing zeros
if needed to fit a large amount and throws `OverflowException` if it would have to discard a nonzero
digit. A [trace](checkout.md#trace-the-calculation-to-the-amount-due) also needs to store each rounded
price product before line adjustments. `TotalsVerifier.Verify` compares the supplied amounts with
exact expectations and can report an expected total even when the model cannot store it.
XML rules that sum in floating point can give a different verdict on extreme inputs.
[What is proved, tested and assumed](totals-evidence.md) shows the evidence for each total.

For a Factur-X MINIMUM invoice, supply its header data and stored totals directly. `Calculate`
returns such an invoice unchanged. The profile excludes lines, their net total (BT-106) and the
allowance and charge totals (BT-107, BT-108). The reader returns `null` for the net total and the
writer omits all three. Setting BT-24 alone does not convert a detailed invoice to the MINIMUM profile.

For Factur-X BASIC WL, supply the line net total (BT-106), VAT breakdown and document totals.
`Calculate` preserves them because the profile omits individual lines. `TotalsVerifier.Verify`
skips the line sum (BR-CO-10) and checks BR-CO-11 through BR-CO-17 using the header.

`CiiWriter` writes the model as it is and does not recalculate. `TotalsVerifier.Verify` reports
inconsistent totals with the applicable rule ID (BR-CO-10 to BR-CO-17).
[Check decimal places](invoice-fidelity.md#check-decimal-places-before-sending) separately before
writing CII or UBL. A balanced amount can still have too many digits after the decimal point.

`CiiWriter.Write(invoice, output)` keeps the serialized UTF-8 XML in memory until the invoice is
complete. If serialization fails, the stream receives no writes or flushes and keeps its position
and contents. This works with non-seekable streams too. An invalid XML character raises
`ArgumentException` with the element or attribute path, even in otherwise blank text.
Once serialization succeeds, the writer writes at the current position and flushes the stream.
An I/O error at this point can leave partial output. The caller owns the stream throughout.

## Check the VAT on a received invoice

Call `VatConsistency.Check(invoice)` **before** recalculating. It checks relationships between
the supplier's stored amounts, independently of `TotalsVerifier` and XML validation.

```csharp
foreach (var finding in VatConsistency.Check(invoice))
{
    Console.WriteLine($"{finding.Kind} at {finding.Field.Path} ({finding.Field.Term})");
    if (finding.BreakdownIndex is int index)
    {
        VatBreakdown group = invoice.VatBreakdown[index];
        // Inspect group.TaxableAmount, group.TaxAmount and group.Rate together.
    }
}
```

- **OppositeTaxSign** identifies a nonzero tax and taxable amount with opposite signs in the
  same positive-rate group. For example, €314.86 at 7% and −€22.04 VAT can produce a
  balanced €292.82 invoice. Both XRechnung syntaxes can pass validation with those figures.
  A negative base and negative VAT on a credit are consistent.
- **VatOmittedFromGross** identifies a gross total equal to the net total despite a nonzero
  VAT total. For example, the same base with €22.04 VAT and €314.86 gross leaves the VAT out.
  That case can pass XRechnung CII while UBL fails BR-CO-15.

The findings identify model occurrences and their related terms. They do not assign rule
severities or change the verdict. Missing fields are insufficient evidence. Use the XML
validator for required fields and the calculator for a full comparison.

## Choose the Factur-X release

The default writer uses Factur-X 1.09.2 (D22B). For Factur-X 1.10 (D25A-1), pass
`FacturXRelease.V110` to `CiiWriter.ToBytes(invoice, release)` or `CiiWriter.Write(invoice, output, release)`.
Both releases use the same BT-24 values. Select the [matching validation release](validation.md#select-the-factur-x-release)
separately, because the checks use 1.10 by default. A recipient that still checks with 1.09.2 can reject an
invoice that is valid with 1.10, for example because of a new code. The reader uses the supplied structure and profile.

See [EXTENDED pricing](extended-pricing.md) to bill a price difference, preserve effective and VAT-inclusive
amounts, and check supplied totals without recalculating the invoice.

## UBL and XRechnung

[Preview UBL export changes](invoice-fidelity.md#preview-a-ubl-export) before sending an existing model.

This example continues with `invoice` from the [CII example](#calculate-totals-and-write-cii).
Add both `using` directives at the top of the file.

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

`XRechnungInvoice.Check` reports additional requirements such as the buyer reference,
seller contact, payment means that match the payment data, and cash discount lines.
It warns when a buyer reference resembles a Leitweg-ID but has incorrect check digits, and
when the file names of two attachments differ only in upper and lower case.
`LeitwegId.IsValid` and `LeitwegId.Check` test a Leitweg-ID on its own.
Use [the validator with CEN rules](validation.md#cen-rules) for the XRechnung verdict.

For services outside the scope of VAT (category O), select the XRechnung profile before
calling `InvoiceCalculator.Calculate`. Leave `InvoiceLine.VatRate` (BT-152) unset. The calculator
supplies zero for the VAT breakdown rate (BT-119) required by BR-DE-14.

To [embed an XRechnung in a PDF](hybrid-pdf.md#embed-an-existing-invoice-xml-file), pass the CII
to `HybridPdf.Create`. It takes the profile from BT-24 and names the attachment `xrechnung.xml`.

For an **XRechnung extension** invoice, call `XRechnungInvoice.PrepareExtension(invoice)` and
write it with `UblWriter.ToBytes`. Each invoice line can have ordered `SubLines`, and each
`SubInvoiceLine` can have children of its own. The reader preserves missing quantities and prices
on sub-lines, as found in the official test suite.
`Invoice.ThirdPartyPayments` holds payment type, amount and description. The invoice calculator
includes those amounts in the amount due and counts only top-level lines in document and VAT totals.
Reading and rewriting an extension invoice preserves these terms and embedded XML attachments.
The CII and UBL CreditNote writers reject a model with sub-lines or third party payments because
the XRechnung 3.0.2 binding for those groups is specific to UBL Invoice.

### Offer cash discounts (Skonto)

XRechnung 3.0 carries discounts for early payment as lines such as `#SKONTO#TAGE=14#PROZENT=2.00#` in the
payment terms (BT-20). `XRechnungSkonto` writes and reads these lines, for CII and UBL alike:

```csharp
var withSkonto = xrechnung with
{
    PaymentTerms = XRechnungSkonto.Format(
        [
            new() { Days = 7, Percentage = 3m },
            new() { Days = 14, Percentage = 2m, BaseAmount = 500.00m },   // only a part of the amount due
        ],
        "Zahlbar innerhalb von 30 Tagen ab Rechnungsdatum."),
};

XRechnungSkontoResult skonto = XRechnungSkonto.Parse(withSkonto.PaymentTerms);
foreach (XRechnungCashDiscount discount in skonto.Discounts)
{
    Console.WriteLine($"{discount.Percentage:0.##} % within {discount.Days} days");
}
```

- `Format` puts the text first and refuses what the form can't hold, such as a percentage with three decimal
  places or a `#` in the text. It never rounds.
- `Parse` returns the discounts, the remaining text and `Problems` with line numbers. A line that it can't read
  stays in the text. It doesn't guess discounts from prose.
- The specification doesn't say from which date the days count, so say it in the text.
- Both only work on the text. The amount due stays the same, and nothing is calculated.

This is the form of XRechnung 3.0. Factur-X EXTENDED has XML fields of its own for discounts, which Raitung doesn't
write. When it reads such an invoice, [the import report](invoice-fidelity.md#review-a-read-against-the-suppliers-xml) names them.

## Model and format details

`Raitung` represents EN 16931 invoices (380) and credit notes (381) with immutable records.
These cover parties, payment instructions, allowances and charges, lines, VAT breakdowns
and totals. Profiles (BT-24) and code lists are available as data. The core package has
no dependencies and supports trimming and Native AOT.

- `InvoiceCalculator` applies EN 16931 rounding. `TotalsVerifier` checks stored totals
  against BR-CO-10 through BR-CO-17.
- The CII reader and writer support Factur-X 1.09.2 and 1.10. XSD validation
  uses the bundled FeRD schemas for Factur-X and UN/CEFACT D16B for XRechnung.
  Schema errors include a line and position.
- `XRechnungInvoice.Prepare` sets the XRechnung 3.0 specification identifier and business
  process. `XRechnungInvoice.Check` reports missing data with BR-DE rule IDs and severities.
  `LeitwegId` creates and checks Leitweg-IDs, including MOD 97-10 check digits, following
  KoSIT format specification 2.0.2.

`Raitung.Ubl` writes and reads OASIS UBL 2.1 `Invoice` and `CreditNote` documents with the
CEN EN 16931 UBL binding. Credit note codes become a `CreditNote` and other codes an `Invoice`.
The writer is deterministic and the reader skips unknown elements. Since 1.1.0, Raitung preserves
XRechnung extension data and writes type code 81 as `Invoice` for this profile. The few terms UBL
cannot hold as the model does are listed in [the design decisions](decisions.md) (M4). It is
Native AOT-compatible and depends on the core package only.
