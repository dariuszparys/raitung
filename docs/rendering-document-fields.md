# A4 invoice field map — document, parties and payment

The A4 template takes a Factur-X EN 16931 `Invoice` in German (default) or English. It supports commercial invoices (380) and credit notes (381). See also the [field map for lines, adjustments, VAT and totals](rendering-financial-fields.md).

Paths start at `Invoice`. An index `i` selects a group in the order supplied by the caller. Each occurrence keeps its own fields, so a preceding invoice date belongs to its reference and a BIC belongs to its account. Layout can select the `Lines` rows and the `NetAmount` field on each row in either language.

On the first page the seller appears in the letterhead, and the buyer's name and address appear in the
postal window. The renderer moves a tall address up and uses smaller type when needed. If the address still
exceeds the window, the remaining lines continue below it so the full destination prints. The return
address appears when there is room above the recipient. The window omits the country on domestic German
mail. Buyer tax and contact details appear outside the window. The document type and number form the
subject below the address. A delivery with only a date appears alongside the issue date. Additional
delivery details have their own section.

The mapper checks the profile (BT-24) and document type before selecting a template. An unsupported profile diagnostic retains the caller's exact `SpecificationIdentifier`. On a supported invoice, the mapper collects missing display values and unsupported financial terms, including XRechnung third-party payments (BG-DEX-09) and sublines (BG-DEX-01), and Factur-X EXTENDED advance payments (BG-X-45), invoicee (BG-X-36), payer (BG-X-73), exchange rate (BG-X-41), quotation (BG-X-61, on a line BG-X-47), item components (BG-X-1), batches and serial numbers (BG-X-84), codes (BT-X-11) and measures (BT-X-12) of item attributes, values that a line leaves out (`OmittedValues`), issuer reference (BT-X-204) and the details of the payee and the delivery party. Set `AdvancePayments`, `Item.Components` and `Item.Instances` to `[]`, the code, code list, measure and unit of an `ItemProperty` to null (give it a `Name` and a `Value` if it had only these) and the others (`Invoicee`, `Payer`, `CurrencyExchange`, `Quotation`, `InvoiceIssuerReference`, `Payee.Details`, `Delivery.Details`) to null to render without them. Each diagnostic names its model path. Layout receives rows only after these checks succeed.

The format column uses **text** for the supplied text or code (including leading zeroes), **ID** for `Identifier.Value` followed by ` [SchemeId]` when a scheme is supplied, and **date** for `dd.MM.yyyy` in German or the day, English month name and four-digit year in English. A supplied ID needs a value. An optional field is omitted when absent. A field marked “required in group” is needed whenever its parent group is present.

## Document and references

| EN 16931 | Model property | German label | English label | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-3 | `TypeCode` | Rechnung / Gutschrift | Invoice / Credit note | Heading selected by code 380 / 381 | Required |
| BT-1 | `Number` | Belegnummer | Document number | Text | Required |
| BT-2 | `IssueDate` | Rechnungsdatum | Issue date | Date | Required |
| BT-5 | `CurrencyCode` | Rechnungswährung | Invoice currency | Text | Required |
| BT-7 | `VatPointDate` | Steuerdatum | VAT point date | Date | Optional |
| BT-8 | `VatPointDateCode` | Steuerdatumscode | VAT point date code | Text | Optional |
| BT-10 | `BuyerReference` | Käuferreferenz | Buyer reference | Text | Optional |
| BT-11 | `Project.Id` | Projektnummer | Project reference | Text | Required in group |
| CII project name alongside BT-11 | `Project.Name` | Projektname | Project name | Text | Shown when supplied |
| BT-12 | `ContractReference` | Vertragsnummer | Contract reference | Text | Optional |
| BT-13 | `PurchaseOrderReference` | Bestellnummer | Purchase order reference | Text | Optional |
| BT-14 | `SalesOrderReference` | Auftragsnummer | Sales order reference | Text | Optional |
| BT-15 | `ReceivingAdviceReference` | Wareneingangsreferenz | Receiving advice reference | Text | Optional |
| BT-16 | `DespatchAdviceReference` | Lieferscheinnummer | Despatch advice reference | Text | Optional |
| BT-17 | `TenderOrLotReference` | Ausschreibungs- oder Losnummer | Tender or lot reference | Text | Optional |
| BT-18 | `InvoicedObjectIdentifier` | Kennung des Abrechnungsobjekts | Invoiced object identifier | ID | Optional |
| BT-18 | `AdditionalInvoicedObjectIdentifiers[i]` | Kennung des Abrechnungsobjekts | Invoiced object identifier | ID | Optional |
| BT-19 | `BuyerAccountingReference` | Buchungsreferenz des Käufers | Buyer accounting reference | Text | Optional |
| BT-25 | `PrecedingInvoices[i].Number` | Rechnungsnummer | Invoice number | Text | Required in group |
| BT-26 | `PrecedingInvoices[i].IssueDate` | Rechnungsdatum | Issue date | Date | Optional |
| BT-21 | `Notes[i].SubjectCode` | Betreffcode | Subject code | Text | Optional |
| BT-22 | `Notes[i].Text` | Hinweis | Note | Text | Required in group |
| BT-122 | `SupportingDocuments[i].Reference` | Belegreferenz | Document reference | Text | Required in group |
| BT-123 | `SupportingDocuments[i].Description` | Beschreibung | Description | Text | Optional |
| BT-124 | `SupportingDocuments[i].ExternalLocation` | Dokumentenadresse | Document location | Text | Optional |
| BT-125 filename | `SupportingDocuments[i].Attachment.FileName` | Dateiname | File name | Text | Required for an attachment |

The optional groups are **Projekt / Project**, **Vorausgegangene Rechnung / Preceding invoice**, **Rechnungshinweis / Invoice note** and **Beleg / Supporting document**. The filename identifies the attachment on the page. Its content stays in the invoice.

## Parties, addresses and delivery

The **Verkäufer / Seller** and **Käufer / Buyer** groups are required. The seller needs at least one of BT-29, BT-30 or BT-31. When a line, document allowance or document charge uses VAT category K (intra-community supply), the invoice also needs the buyer’s VAT identifier (BT-48) and either the seller’s (BT-31) or its tax representative’s (BT-63). The buyer address window uses `Buyer.Name` and the `Buyer.Address` group in address-field order. The seller, tax representative and delivery location have their own address groups. Text such as a trading name, district or street name is preserved in both languages.

| EN 16931 | Model property | German label | English label | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-27 / 44 | `Seller.Name` / `Buyer.Name` | Name | Name | Text | Required |
| BT-28 / 45 | `Seller.TradingName` / `Buyer.TradingName` | Handelsname | Trading name | Text | Optional |
| BT-29 / 46 | `Seller.Identifiers[i]` / `Buyer.Identifiers[i]` | Kennung | Identifier | ID | Optional, repeated |
| BT-30 / 47 | `Seller.LegalRegistrationIdentifier` / `Buyer.LegalRegistrationIdentifier` | Registernummer | Legal registration identifier | ID | Optional |
| BT-31 / 48 | `Seller.VatIdentifier` / `Buyer.VatIdentifier` | USt-IdNr. | VAT identifier | Text | Required under the party identification rules above |
| BT-32 | `Seller.TaxRegistrationIdentifier` | Steuernummer | Tax registration identifier | Text | Shown when supplied |
| BT-32 | `Seller.TaxRegistrationSchemeId` | Art der Steuernummer | Tax registration scheme | Code | Shown when supplied |
| BT-33 | `Seller.AdditionalLegalInformation` | Rechtliche Angaben | Additional legal information | Text | Optional |
| BT-34 / 49 | `Seller.ElectronicAddress` / `Buyer.ElectronicAddress` | Elektronische Adresse | Electronic address | ID | Optional, requires scheme when present |
| BT-41 / 56 | `Seller.Contact.Name` / `Buyer.Contact.Name` | Ansprechpartner | Contact name | Text | Optional |
| CII contact department alongside BT-41 / 56 | `Seller.Contact.DepartmentName` / `Buyer.Contact.DepartmentName` | Abteilung | Department | Text | Optional |
| BT-42 / 57 | `Seller.Contact.Telephone` / `Buyer.Contact.Telephone` | Telefon | Phone | Text | Optional |
| BT-43 / 58 | `Seller.Contact.Email` / `Buyer.Contact.Email` | E-Mail | Email | Text | Optional |
| BT-62 | `TaxRepresentative.Name` | Name | Name | Text | Required in group |
| BT-63 | `TaxRepresentative.VatIdentifier` | USt-IdNr. | VAT identifier | Text | Required in group |
| BT-70 | `Delivery.Name` | Warenempfänger | Deliver to | Text | Optional |
| BT-71 | `Delivery.LocationIdentifier` | Lieferortkennung | Delivery location identifier | ID | Optional |
| BT-72 | `Delivery.ActualDeliveryDate` | Lieferdatum | Delivery date | Date | Required for VAT category K when the invoice has no service period |
| BT-73 | `InvoicingPeriod.Start` | Beginn | From | Date | Required in group when `End` absent |
| BT-74 | `InvoicingPeriod.End` | Ende | To | Date | Required in group when `Start` absent |

The optional headings here are **Kontakt / Contact**, **Steuervertreter / Tax representative**, **Lieferung / Delivery** and **Leistungszeitraum / Invoicing period**.

Each address group has the heading **Anschrift / Address**. Prefix the following properties with `Seller.Address`, `Buyer.Address`, `TaxRepresentative.Address` or `Delivery.Address`, in the same order as the four BT numbers. The seller, buyer and supplied tax representative each require an address. A VAT breakdown for an intra-community supply (category K) also requires the delivery address with its destination country.

| EN 16931 | Address property | German label | English label | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-35 / 50 / 64 / 75 | `Line1` | Adresszeile 1 | Address line 1 | Text | Optional |
| BT-36 / 51 / 65 / 76 | `Line2` | Adresszeile 2 | Address line 2 | Text | Optional |
| BT-162 / 163 / 164 / 165 | `Line3` | Adresszeile 3 | Address line 3 | Text | Optional |
| BT-38 / 53 / 67 / 78 | `PostCode` | Postleitzahl | Postal code | Text | Optional |
| BT-37 / 52 / 66 / 77 | `City` | Ort | City | Text | Optional |
| BT-39 / 54 / 68 / 79 | `CountrySubdivision` | Region | Region | Text | Optional |
| BT-40 / 55 / 69 / 80 | `CountryCode` | Land | Country | Text | Required in group |

## Payee and payment

`Payee` is the optional **Zahlungsempfänger / Payee**. The optional **Zahlungsanweisungen / Payment instructions** group contains each **Zahlungskonto / Payment account** and the supplied **Zahlungskarte / Payment card** and **Lastschrift / Direct debit** groups.

| EN 16931 | Model property | German label | English label | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-59 | `Payee.Name` | Name | Name | Text | Required in group |
| BT-60 | `Payee.Identifier` | Kennung | Identifier | ID | Optional |
| BT-61 | `Payee.LegalRegistrationIdentifier` | Registernummer | Legal registration identifier | ID | Optional |
| BT-9 | `PaymentDueDate` | Fälligkeitsdatum | Payment due date | Date | Optional |
| BT-20 | `PaymentTerms` | Zahlungsbedingungen | Payment terms | Text | Optional |
| BT-81 | `PaymentInstructions.TypeCode` | Zahlungsartcode | Payment means code | Text | Required with means text, transfer account, card or debited account |
| BT-82 | `PaymentInstructions.TypeText` | Zahlungsart | Payment means | Text | Optional |
| BT-83 | `PaymentInstructions.RemittanceInformation` | Verwendungszweck | Remittance reference | Text | Optional |
| BT-84 | `PaymentInstructions.CreditTransfers[i].Iban` | IBAN | IBAN | Text | IBAN or proprietary ID required per account |
| BT-84 | `PaymentInstructions.CreditTransfers[i].ProprietaryId` | Kontokennung | Account identifier | Text | IBAN or proprietary ID required per account |
| BT-85 | `PaymentInstructions.CreditTransfers[i].AccountName` | Kontobezeichnung | Account name | Text | Optional |
| BT-86 | `PaymentInstructions.CreditTransfers[i].ServiceProviderIdentifier` | BIC | BIC | Text | Optional |
| BT-87 | `PaymentInstructions.Card.PrimaryAccountNumber` | Kartennummer | Card number | Truncated card number, up to 10 characters after XML whitespace normalization (BR-51) | Required in group |
| BT-88 | `PaymentInstructions.Card.HolderName` | Karteninhaber | Cardholder | Text | Optional |
| BG-18 | `PaymentInstructions.Card.NetworkId` | Kartennetzwerk | Card network | Code | Optional |
| BT-89 | `PaymentInstructions.DirectDebit.MandateReference` | Mandatsreferenz | Mandate reference | Text | Shown when supplied |
| BT-90 | `PaymentInstructions.DirectDebit.CreditorIdentifier` | Gläubiger-ID | Creditor identifier | Text | Shown when supplied |
| BT-91 | `PaymentInstructions.DirectDebit.DebitedAccountIdentifier` | Belastetes Konto | Debited account | Text | Shown when supplied |

The printed payment details follow the amount due. A recognized payment means uses its name in the
selected language, for example **SEPA-Überweisung** or **SEPA credit transfer** for code 58.
Other codes appear as supplied. A compact IBAN is printed in groups of four for copying from paper.
The embedded CII carries the original payment means code and account identifier.

Transfer codes 30 and 58 require a payment account. CII can carry a remittance reference, mandate reference or creditor identifier independently of a payment means.
