# Move from ZUGFeRD-csharp to Raitung

The maintenance of ZUGFeRD-csharp [ended on 30 November 2026](https://github.com/stephanstapel/ZUGFeRD-csharp).
This guide shows what you gain and lose with Raitung, how each call translates, and how to check your new code
against the old output. It compares ZUGFeRD-csharp and ZUGFeRD.PDF-csharp 18.0.1 with Raitung 2.1.0.

You don't have to move in a hurry. Version 18.0.1 keeps working, and an ordinary EN 16931 invoice that it writes is
also valid under ZUGFeRD 2.6 / Factur-X 1.10, which applies from 4 January 2027.

## Check first whether you can move

| You need | Raitung |
| --- | --- |
| .NET 9 or earlier, .NET Framework or .NET Standard | Not supported. The packages need .NET 10 or later. |
| ZUGFeRD 1.0 | Can't be read or written. [Keep the old library for these files](#old-zugferd-10-files). |
| The EXTENDED profile | Only [part of its fields](#fields-without-a-counterpart). Test with your own invoices first. |
| Your existing code to compile | Every call changes. The model has other names and can't be modified in place. |
| To embed into an encrypted or signed PDF | Not supported, even if the PDF opens without a password. |

If one of the first three rules Raitung out, you can stay on 18.0.1 without further fixes. Its author also offers a
commercial successor, [FactoorSharp](https://www.factoorsharp.de/en/Home/Migration), which keeps a similar API.

## What you gain

- **Validation.** Raitung checks the XML against the schema and the published business rules, offline and without Java.
  `InvoiceValidator` in ZUGFeRD-csharp only recalculates the totals.
- **Calculated totals.** You supply lines, allowances and charges. Raitung computes the line amounts, the VAT breakdown
  and the totals.
- **Errors instead of silent gaps.** ZUGFeRD-csharp leaves out a value that the chosen profile can't hold. A logistics
  charge in an XRechnung disappears, for example, while the totals still include it. Raitung throws an exception that
  names the field.
- **UBL for more than XRechnung**, and Skonto in UBL too. The UBL writer of 18.0.1 drops the `#SKONTO#` lines.
- **A report of what a read lost.** [`ReadWithReport`](invoice-fidelity.md#review-a-read-against-the-suppliers-xml) lists
  supplied values that the model doesn't hold.
- **Received XRechnungen survive a rewrite.** We read the 86 CII and UBL invoices of the official XRechnung test suite of
  2026-08-31 and wrote them again. The KoSIT validator 1.6.3 accepts all 86 from Raitung and 33 from ZUGFeRD-csharp. This
  is harder than writing a new invoice, so it doesn't mean that most of your existing invoices are invalid.

## Replace the packages

| Old package | New package |
| --- | --- |
| `ZUGFeRD-csharp`, to write | `Raitung` for CII, `Raitung.Ubl` for UBL |
| `ZUGFeRD-csharp`, to read | `Raitung.Documents`, for XML and PDF |
| `ZUGFeRD.PDF-csharp` | `Raitung.Pdf` |
| None | `Raitung.Validation` to validate, `Raitung.Pdf.Rendering` to create the visible pages |

```sh
dotnet add package Raitung.Documents --version 2.1.1    # brings in Raitung, Raitung.Ubl and Raitung.Pdf
dotnet add package Raitung.Validation --version 2.1.1
```

Keep the old package in a test project until you have [compared the output](#compare-old-and-new-output).

## Write an invoice

This XRechnung has one line, a bank transfer and 2% Skonto. With ZUGFeRD-csharp:

```csharp
using s2industries.ZUGFeRD;

var desc = InvoiceDescriptor.CreateInvoice("RE-2026-1000", new DateTime(2026, 12, 3), CurrencyCodes.EUR);
desc.BusinessProcess = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
desc.ReferenceOrderNo = "04011000-12345-03";
desc.SetSeller("Muster Software GmbH", "10115", "Berlin", "Hauptstr. 1", CountryCodes.DE);
desc.AddSellerTaxRegistration("DE123456789", TaxRegistrationSchemeID.VA);
desc.SetSellerContact("Erika Mustermann", "", "erika@muster.example", "+49 30 1234567");
desc.SetSellerElectronicAddress("rechnung@muster.example", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
desc.SetBuyer("Beispiel AG", "80331", "München", "Marktplatz 2", CountryCodes.DE);
desc.SetBuyerElectronicAddress("einkauf@beispiel.example", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
desc.ActualDeliveryDate = new DateTime(2026, 11, 30);
desc.AddTradeLineItem(lineID: "1", name: "Beratung", netUnitPrice: 95m, unitCode: QuantityCodes.HUR,
    billedQuantity: 12m, lineTotalAmount: 1140m,
    taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);
desc.SetPaymentMeans(PaymentMeansTypeCodes.SEPACreditTransfer);
desc.AddCreditorFinancialAccount("DE02120300000000202051", "BYLADEM1001");
desc.AddTradePaymentTerms("Zahlbar innerhalb von 30 Tagen ab Rechnungsdatum.", new DateTime(2027, 1, 2));
desc.AddTradePaymentTerms("", null, PaymentTermsType.Skonto, 10, 2m);
desc.AddApplicableTradeTax(1140m, 19m, 216.60m, TaxTypes.VAT, TaxCategoryCodes.S);
desc.SetTotals(1140m, 0m, 0m, 1140m, 216.60m, 1356.60m, 0m, 1356.60m);

using var output = File.Create("invoice.xml");
desc.Save(output, ZUGFeRDVersion.Version23, Profile.XRechnung);
```

With Raitung:

```csharp
using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.XRechnung;

var invoice = InvoiceCalculator.Calculate(XRechnungInvoice.Prepare(new Invoice
{
    Number = "RE-2026-1000",
    IssueDate = new DateOnly(2026, 12, 3),
    CurrencyCode = "EUR",
    BuyerReference = "04011000-12345-03",
    Seller = new Party
    {
        Name = "Muster Software GmbH",
        VatIdentifier = "DE123456789",
        ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
        Address = new PostalAddress { Line1 = "Hauptstr. 1", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
        Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
    },
    Buyer = new Party
    {
        Name = "Beispiel AG",
        ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
        Address = new PostalAddress { Line1 = "Marktplatz 2", PostCode = "80331", City = "München", CountryCode = "DE" },
    },
    Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
    PaymentDueDate = new DateOnly(2027, 1, 2),
    PaymentTerms = XRechnungSkonto.Format(
        [new() { Days = 10, Percentage = 2m }],
        "Zahlbar innerhalb von 30 Tagen ab Rechnungsdatum."),
    PaymentInstructions = new PaymentInstructions
    {
        TypeCode = PaymentMeansCodes.SepaCreditTransfer,
        CreditTransfers =
        [
            new CreditTransfer { Iban = "DE02120300000000202051", ServiceProviderIdentifier = "BYLADEM1001" },
        ],
    },
    Lines =
    [
        new InvoiceLine
        {
            Id = "1",
            Quantity = 12m,
            UnitCode = UnitCodes.Hour,
            Price = new PriceDetails { NetPrice = 95m },
            VatCategoryCode = VatCategoryCodes.StandardRate,
            VatRate = 19m,
            Item = new Item { Name = "Beratung" },
        },
    ],
}));

File.WriteAllBytes("invoice.xml", CiiWriter.ToBytes(invoice));
```

What works differently:

- **The profile belongs to the invoice.** It is `SpecificationIdentifier` (BT-24), not an argument of the writer.
  `XRechnungInvoice.Prepare` sets it together with the business process. For another profile, set it from
  `InvoiceProfiles`, for example `InvoiceProfiles.Extended.SpecificationIdentifier`.
- **The defaults differ.** `Save` without a profile writes BASIC. An `Invoice` without an identifier is EN 16931.
- **Codes are strings.** Constants such as `UnitCodes.Hour` cover common codes. For others, write the code itself.
- **The invoice is immutable.** Change a copy with `invoice with { … }` and call `Calculate` again.
- **`Calculate` replaces your totals.** If the amounts come from your ERP system, don't call it. Set `NetAmount` on each
  line, `VatBreakdown` and `Totals` yourself, and let `TotalsVerifier.Verify(invoice)` report what doesn't add up. For
  EXTENDED invoices with logistics charges, use `FacturXPricing.VerifyLineAndChargeTotals`, which counts them.
- **You choose the Factur-X release.** `CiiWriter` writes 1.09.2 by default, and the validator checks with 1.10. An
  ordinary invoice is valid in both. Pass `FacturXRelease.V110` to the writer
  [if you need fields that only 1.10 has](writing-invoices.md#choose-the-factur-x-release).
- **Invalid XML characters throw an `ArgumentException`.** There is no counterpart to
  `AutomaticallyCleanInvalidCharacters`, so clean such text before you build the invoice.

To write UBL, pass the same invoice to `UblWriter.ToBytes` from `Raitung.Ubl`.

## Read an invoice

`InvoiceReader.Open` takes the place of both `InvoiceDescriptor.Load` and `InvoicePdfProcessor.LoadFromPdf`. It
recognizes CII, UBL and PDF from the contents.

```csharp
using Raitung;
using Raitung.Documents;

InvoiceDocument document = InvoiceReader.Open(File.ReadAllBytes("received.pdf"));
InvoiceImportReport read = document.ReadWithReport();

Console.WriteLine(read.Invoice.Number);
foreach (var finding in read.Findings)
{
    Console.WriteLine($"{finding.Effect} {finding.SourcePath}");   // what the model doesn't hold
}
```

Store the file as you received it. For a PDF that is the PDF itself, because `document.Xml` holds only the embedded
invoice. Don't replace a received invoice with one that you wrote again.

Raitung also opens the PDFs that you created with ZUGFeRD.PDF-csharp, tested with 17.4.0 and 18.0.1. It can't
[compare the visible text with the XML](hybrid-pdf.md#consistency-of-a-hybrid-pdf) in files from 17.4.0, because their
page content lacks a checksum.

### Old ZUGFeRD 1.0 files

`InvoiceReader.Open` refuses ZUGFeRD 1.0 with the error `UnsupportedInput`. Keep ZUGFeRD-csharp for these archives.

Converting the archive isn't a reliable way out. We loaded the 21 PDFs in the folder `ZUGFeRDv1/correct` of the
[ZUGFeRD corpus](https://github.com/ZUGFeRD/corpus) with version 18.0.1 and saved them as version 2.3. It loaded 17 of
them, and only 5 of the saved files are valid. Keep the original files in any case.

Support for reading ZUGFeRD 1.0 is an [open issue](https://github.com/dariuszparys/raitung/issues/290).

## Embed an invoice in a PDF

```csharp
// ZUGFeRD.PDF-csharp
InvoicePdfProcessor.SaveToPdf("hybrid.pdf", ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.CII, "page.pdf", desc);

// Raitung.Pdf
File.WriteAllBytes("hybrid.pdf", HybridPdf.Create(File.ReadAllBytes("page.pdf"), invoice));
```

The specification identifier of the invoice decides the profile and the file name in the PDF, here `xrechnung.xml`. For a
ZUGFeRD PDF with `factur-x.xml`, leave out `XRechnungInvoice.Prepare`.

Raitung refuses a source PDF if it finds something that PDF/A-3 doesn't allow, for example a font that isn't embedded.
`HybridPdfException.Problems` says what it is. ZUGFeRD.PDF-csharp writes the file anyway. So a PDF that worked
before can fail now. Run `HybridPdf.Check` on your templates before you switch. Some problems can be
[repaired while embedding](hybrid-pdf.md#repair-a-carrier-before-embedding-the-invoice).

If you don't have a PDF yet, [`InvoicePdfRenderer`](hybrid-pdf.md#render-an-invoice) creates the visible pages and embeds
the XML for EN 16931 invoices and credit notes.

## Validate before you send

```csharp
using Raitung.Cii;
using Raitung.Validation;

var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    CenRules = CenRules.FromDirectory("rules/cen-1.3.16"),   // needed for XRechnung, downloaded separately
});
InvoiceValidationReport report = validator.Validate(CiiWriter.ToBytes(invoice));
Console.WriteLine(report.Status);                            // Valid
```

The Factur-X rules are part of the package. For XRechnung, [download the CEN rules](validation.md#cen-rules) once.
Without them, a correct XRechnung gives `NotCheckable` instead of `Valid`.

## Compare old and new output

Let your old code write an invoice, read that XML with Raitung and compare it with the invoice from your new code. This
finds a forgotten or mixed-up field for your own data. Both libraries can be referenced in one test project.

```csharp
using Raitung;
using Raitung.Documents;

var before = InvoiceReader.Open(File.ReadAllBytes("old.xml")).ReadInvoice();
foreach (var difference in InvoiceComparer.Compare(before, invoice))
{
    var field = difference.After ?? difference.Before!;
    Console.WriteLine($"{difference.Kind} {field.Term} {field.Path}");
}
```

For the [XRechnung above](#write-an-invoice), it prints four differences. None of them changes the meaning:

```text
Changed BT-20 PaymentTerms
Removed BT-107 Totals.AllowanceTotal
Removed BT-108 Totals.ChargeTotal
Removed BT-113 Totals.PrepaidAmount
```

The old library indents the end of the payment terms with spaces. The three amounts were written as `0.00` and are left
out now, because the invoice has no allowances, charges or prepayments. Look into every other difference.

The comparison only covers what Raitung's model holds. Use `ReadWithReport` on the old XML to see the rest.

## Find the new property

This table comes from a test. We set each value with ZUGFeRD-csharp, wrote the XML and read it with Raitung. Values marked
*EXTENDED* need that profile in Raitung.

### Header

| ZUGFeRD-csharp | `Invoice` |
| --- | --- |
| `Type = InvoiceType.CreditNote` | `TypeCode = InvoiceTypeCodes.CreditNote` |
| `ReferenceOrderNo` | `BuyerReference`, the Leitweg-ID for public buyers |
| `OrderNo`, `SetBuyerOrderReferenceDocument` | `PurchaseOrderReference` |
| `SellerOrderReferencedDocument` | `SalesOrderReference` |
| `SetContractReferencedDocument` | `ContractReference` |
| `SetSpecifiedProcuringProject` | `Project` |
| `SetDespatchAdviceReferencedDocument` | `DespatchAdviceReference` |
| `SetReceivingAdviceReferencedDocument` | `ReceivingAdviceReference` |
| `AddInvoiceReferencedDocument` | `PrecedingInvoices` |
| `AddReceivableSpecifiedTradeAccountingAccount` | `BuyerAccountingReference` |
| `AddNote(text, SubjectCodes.REG)` | `Notes`, with `SubjectCode = "REG"` |
| `SetBillingPeriod` | `InvoicingPeriod` |
| `AddAdditionalReferencedDocument` with `ReferenceDocument` | `SupportingDocuments`, where you set the `MimeCode` of the attachment yourself |
| The same with `InvoiceDataSheet` | `InvoicedObjectIdentifier` |
| The same with `PriceSalesCatalogueResponse` | `TenderOrLotReference` |
| `SellerReferenceNo` (*EXTENDED*) | `InvoiceIssuerReference` |

### Parties and delivery

| ZUGFeRD-csharp | `Invoice` |
| --- | --- |
| `SetSeller`, `SetBuyer` | `Seller`, `Buyer` with `Address` |
| `id` and `globalID` of a party | `Identifiers`, with a scheme such as `"0088"` for a GLN |
| `legalOrganization` | `LegalRegistrationIdentifier` and `TradingName` |
| `description` of the seller | `Seller.AdditionalLegalInformation` |
| `receiver` of the buyer | `Buyer.Address.Line1`, and the street moves to `Line2` |
| `AddSellerTaxRegistration` with `VA` | `Seller.VatIdentifier` |
| `AddSellerTaxRegistration` with `FC` | `Seller.TaxRegistrationIdentifier` |
| `AddBuyerTaxRegistration` with `VA` | `Buyer.VatIdentifier`, needed for reverse charge |
| `SetSellerContact` with `orgunit` | `Seller.Contact.DepartmentName`. The seller and the buyer have no fax number. |
| `SellerTaxRepresentative` | `TaxRepresentative` |
| `Payee` | `Payee` |
| `ActualDeliveryDate`, `ShipTo` | `Delivery` |
| `Invoicee` (*EXTENDED*) | `Invoicee` |

### Payment, allowances and VAT

| ZUGFeRD-csharp | `Invoice` |
| --- | --- |
| `SetPaymentMeans(code, information)` | `PaymentInstructions.TypeCode` and `TypeText` |
| `PaymentReference` | `PaymentInstructions.RemittanceInformation` |
| `AddCreditorFinancialAccount(iban, bic, name: …)` | `PaymentInstructions.CreditTransfers` with `Iban`, `ServiceProviderIdentifier` and `AccountName` |
| `SetPaymentMeansSepaDirectDebit`, `AddDebitorFinancialAccount` | `PaymentInstructions.DirectDebit`, with `TypeCode` `"59"` |
| `SetPaymentMeansBankCard` | `PaymentInstructions.Card`, with `TypeCode` `"48"` |
| `AddTradePaymentTerms(text, dueDate)` | `PaymentTerms` and `PaymentDueDate` |
| The same with `PaymentTermsType.Skonto` | [`XRechnungSkonto.Format`](writing-invoices.md#offer-cash-discounts-skonto) for XRechnung |
| `AddTradeAllowance`, `AddTradeCharge` | `Allowances`, `Charges` |
| `AddLogisticsServiceCharge` (*EXTENDED*) | `LogisticsServiceCharges`. In other profiles, use a charge. |
| `AddAdvancePayment` (*EXTENDED*) | `AdvancePayments` |
| `AddApplicableTradeTax`, `SetTotals` | Calculated |
| `totalPrepaidAmount`, `roundingAmount` of `SetTotals` | `Totals.PrepaidAmount` and `Totals.RoundingAmount`, set before `Calculate` |
| `exemptionReason`, `exemptionReasonCode` | `VatBreakdown`, set before `Calculate` as shown below |
| `SetTaxTotalInAccountingCurrency` | `VatAccountingCurrencyCode` and `Totals.VatTotalInAccountingCurrency` |

`Calculate` keeps the exemption reason of an entry with the same VAT category and fills in the amounts:

```csharp
VatBreakdown =
[
    new VatBreakdown
    {
        CategoryCode = VatCategoryCodes.ReverseCharge,
        Rate = 0m,
        ExemptionReason = "Steuerschuldnerschaft des Leistungsempfängers",
        ExemptionReasonCode = "VATEX-EU-AE",
    },
],
```

### Lines

| `TradeLineItem` | `InvoiceLine` |
| --- | --- |
| `comment` | `Note` |
| `Name`, `Description` | `Item.Name`, `Item.Description` |
| `SellerAssignedID`, `BuyerAssignedID` | `Item.SellerIdentifier`, `Item.BuyerIdentifier` |
| `GlobalID` | `Item.StandardIdentifier`, with the scheme `"0160"` for a GTIN (EAN) |
| `AddApplicableProductCharacteristic` | `Item.Properties` |
| `AddDesignatedProductClassification` | `Item.Classifications` |
| `OriginTradeCountry` | `Item.OriginCountryCode` |
| `NetUnitPrice`, `GrossUnitPrice` | `Price.NetPrice`, `Price.GrossPrice` |
| `NetQuantity`, or `unitQuantity` of `AddTradeLineItem` | `Price.BaseQuantity` |
| `AddTradeAllowance`, a discount on the **unit price** | `Price.PriceDiscount` |
| `AddSpecifiedTradeAllowance`, `AddSpecifiedTradeCharge`, on the **line total** | `Allowances`, `Charges` of the line |
| `SetOrderReferencedDocument` | `PurchaseOrderLineReference`, the line number only |
| `AddReceivableSpecifiedTradeAccountingAccount` | `BuyerAccountingReference` |
| `AddAdditionalReferencedDocument` with `InvoiceDataSheet` | `ObjectIdentifier` |
| `SetBillingPeriod` | `Period` |
| `SetParentLineId`, `SetLineStatus` (*EXTENDED*) | `ParentLineId` and `SubtypeCode`. The line status code has no counterpart. |
| `AddIncludedReferencedProduct` (*EXTENDED*) | `Item.Components` |
| `AddTradeLineCommentItem` | `Notes` of the invoice or `Note` of a line |

### Fields without a counterpart

ZUGFeRD-csharp writes these values in the EXTENDED profile. Raitung can't write them, and reading and rewriting an invoice
drops them. `ReadWithReport` names them on import.

- **Document:** the name (`Name`), the test flag (`IsTest`), and the dates of order, contract, despatch advice and
  receiving advice.
- **Delivery:** delivery notes, ship-from party, ultimate recipient, Incoterms and transport mode.
- **Parties:** the issuing party (`Invoicer`) and the fax numbers of seller and buyer.
- **Payment:** Skonto in the XML fields of EXTENDED ([open issue](https://github.com/dariuszparys/raitung/issues/112)).
- **Lines:** package and free quantities, brand, model, and the delivery date, delivery address, delivery note and contract of a
  single line. `BatchID` has no direct counterpart either. Raitung writes batches as `Item.Instances` with a `BatchId`,
  which is another EXTENDED field.

Tell us in the [issue on EXTENDED](https://github.com/dariuszparys/raitung/issues/291) which of them you need.

## Move step by step

1. Add Raitung to a test project next to the old library and [compare the output](#compare-old-and-new-output) for a few
   typical invoices. Include a credit note, an allowance and Skonto if you use them.
2. Run `HybridPdf.Check` on the PDFs that your application creates.
3. Switch the writing code, and [validate](#validate-before-you-send) each invoice before you send it.
4. Switch the reading code. Store the files as you received them.
5. Remove the old packages, unless you still need them for ZUGFeRD 1.0.

Is a call missing here, or does the comparison show a difference that you can't explain?
[Open an issue](https://github.com/dariuszparys/raitung/issues) with an invented invoice, not a real one.
