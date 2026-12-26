# A4 invoice field map for lines, adjustments, VAT and totals

Paths are relative to the group named above each table. Indices follow the zero-based order of the model's lists.
The display rows preserve the supplied text and codes. Quantities, prices and percentages retain
their decimal scale. Monetary amounts have at least two decimal places and retain any additional places.
The German and English formats for the same amount are `1.346,90 EUR` and `1,346.90 EUR`. Both prices and
amounts carry the currency code from `Invoice.CurrencyCode` (BT-5) except where indicated. Date examples are
`03.12.2026` and `3 December 2026`. The same rules apply to credit notes, including positive values and zeroes.

## Lines and items

Each `Invoice.Lines[i]` (BG-25, *Position* / *Line*) owns its item, price details and adjustments. At least
one line is required. The item table prints familiar units beside the quantity, for example `10 Stück`
or `10 pcs` for `C62`. A unit without a display name uses its supplied UN/ECE code. An omitted price
basis stays absent.

| Term | Source within line | German | English | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-126 | `Id` | Positionsnummer | Line ID | Text | Required |
| BT-153 | `Item.Name` | Artikelname | Item name | Text | Required |
| BT-154 | `Item.Description` | Beschreibung | Description | Text | Optional |
| BT-155 | `Item.SellerIdentifier` | Artikelnummer des Verkäufers | Seller item ID | Text | Optional |
| BT-156 | `Item.BuyerIdentifier` | Artikelnummer des Käufers | Buyer item ID | Text | Optional |
| BT-157 | `Item.StandardIdentifier` | Standardartikelnummer | Standard item ID | Identifier with scheme | Optional, with scheme required when present |
| BT-159 | `Item.OriginCountryCode` | Ursprungsland | Country of origin | Code | Optional |
| BT-158 | `Item.Classifications[j].Code` | Klassifizierungscode | Classification code | Code | Required per classification |
| BT-158-1 | `Item.Classifications[j].ListId` | Kennung der Codeliste | List ID | Code | Required per classification |
| BT-158-2 | `Item.Classifications[j].ListVersionId` | Version der Codeliste | List version | Text | Optional |
| BT-160 | `Item.Properties[j].Name` | Merkmal | Name | Text | Required per attribute |
| BT-161 | `Item.Properties[j].Value` | Wert | Value | Text | Required per attribute |
| BT-127 | `Note` | Positionshinweis | Line note | Text | Optional |
| BT-128 | `ObjectIdentifier` | Positionsobjekt | Line object identifier | Identifier with supplied scheme | Optional |
| BT-128 | `ObjectTypeCode` | Dokumententypcode | Document type code | Code | Shown if it is not 130 |
| BT-128 | `AdditionalObjects[j].Identifier` | Positionsobjekt | Line object identifier | Identifier with supplied scheme | Optional |
| BT-128 | `AdditionalObjects[j].TypeCode` | Dokumententypcode | Document type code | Code | Shown if it is not 130 |
| BT-132 | `PurchaseOrderLineReference` | Bestellposition | Purchase order line | Text | Optional |
| BT-133 | `BuyerAccountingReference` | Buchungsreferenz | Buyer accounting reference | Text | Optional |
| BT-134 | `Period.Start` | Leistungsbeginn | Period start | Date | Required for a supplied period without an end |
| BT-135 | `Period.End` | Leistungsende | Period end | Date | Optional with a start |
| BT-129 | `Quantity` | Menge | Quantity | Number | Required |
| BT-130 | `UnitCode` | Einheit | Unit | Code | Required |
| BT-146 | `Price.NetPrice` | Einzelpreis (netto) | Net unit price | Price | Required |
| BT-148 | `Price.GrossPrice` | Einzelpreis vor Rabatt | Unit price before discount | Price | Required with a price discount, otherwise optional |
| BT-147 | `Price.PriceDiscount` | Preisrabatt | Unit price discount | Price | Optional |
| BT-149 | `Price.BaseQuantity` | Preisbasis | Price base quantity | Number | Required with a price base unit, otherwise optional |
| BT-150 | `Price.BaseQuantityUnitCode` | Einheit der Preisbasis | Price base unit | Code | Optional |
| BT-151 | `VatCategoryCode` | USt.-Kategorie | VAT category | Code | Required |
| BT-152 | `VatRate` | USt.-Satz | VAT rate | Percentage | Required except for category O |
| BT-131 | `NetAmount` | Positionsnettobetrag | Line net amount | Amount | Required, including zero |

Item classifications (*Artikelklassifizierung* / *Item classification*) and item attributes
(*Artikelmerkmal* / *Item attribute*) each form a separate group per occurrence. Populated XRechnung
sublines (`Lines[i].SubLines`, BG-DEX-01) produce an unsupported-term diagnostic.

## Allowances and charges

Each adjustment has its own row, in the order of its list. Line adjustments belong to the line that
supplies them. A document adjustment has its own VAT category and rate. The allowance and charge amounts
keep their original signs. Their group headings identify the kind of adjustment.

| Terms | Source | German group | English group |
| --- | --- | --- | --- |
| BG-27 | `Invoice.Lines[i].Allowances[j]` | Positionsnachlass | Line allowance |
| BG-28 | `Invoice.Lines[i].Charges[j]` | Positionszuschlag | Line charge |
| BG-20 | `Invoice.Allowances[i]` | Nachlass | Allowance |
| BG-21 | `Invoice.Charges[i]` | Zuschlag | Charge |

The four term numbers in each row follow that same order. Both a supplied reason and a supplied reason
code appear in the row.

| Terms | Source within adjustment | German | English | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-136 / 141 / 92 / 99 | `Amount` | Betrag | Amount | Amount | Required |
| BT-137 / 142 / 93 / 100 | `BaseAmount` | Grundbetrag | Base amount | Amount | Optional |
| BT-138 / 143 / 94 / 101 | `Percentage` | Prozentsatz | Percentage | Percentage | Optional |
| BT-139 / 144 / 97 / 104 | `Reason` | Grund | Reason | Text | At least one of reason and code |
| BT-140 / 145 / 98 / 105 | `ReasonCode` | Begründungscode | Reason code | Code | At least one of reason and code |
| BT-95 / 102 | `VatCategoryCode` | USt.-Kategorie | VAT category | Code | Required on document adjustments |
| BT-96 / 103 | `VatRate` | USt.-Satz | VAT rate | Percentage | Required on document adjustments except for category O |

## VAT breakdown

Each `Invoice.VatBreakdown[i]` (BG-23, *Umsatzsteueraufschlüsselung* / *VAT breakdown*) creates one row.
The basis and tax come from that entry, so two entries with the same category and different rates remain distinct.
At least one VAT row is required. Exemptions use the supplied text, code or both.

| Term | Source within VAT row | German | English | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-118 | `CategoryCode` | USt.-Kategorie | VAT category | Code | Required |
| BT-119 | `Rate` | USt.-Satz | VAT rate | Percentage | Required except for category O |
| BT-116 | `TaxableAmount` | Bemessungsgrundlage | Taxable amount | Amount | Required |
| BT-117 | `TaxAmount` | Steuerbetrag | Tax amount | Amount | Required |
| BT-120 | `ExemptionReason` | Steuerbefreiungsgrund | Exemption reason | Text | Either text or code required for E, AE, K, G and O |
| BT-121 | `ExemptionReasonCode` | Steuerbefreiungscode | Exemption reason code | Code | Either text or code required for E, AE, K, G and O |

## Document totals

`Invoice.Totals` (BG-22, *Summen* / *Totals*) supplies every value below. An absent optional total is
omitted. A stored zero appears, including the amount due when the invoice has been paid in full.
When the line net total and net total have the same printed value and there are no document
adjustments, one net total covers both. Adjustments or different values require separate rows.

| Term | Source within totals | German | English | Format | Presence |
| --- | --- | --- | --- | --- | --- |
| BT-106 | `LineNetTotal` | Summe der Positionsnettobeträge | Sum of line net amounts | Amount | Required |
| BT-107 | `AllowanceTotal` | Summe der Nachlässe | Total allowances | Amount | Required with document allowances, otherwise optional |
| BT-108 | `ChargeTotal` | Summe der Zuschläge | Total charges | Amount | Required with document charges, otherwise optional |
| BT-109 | `TaxExclusiveTotal` | Nettobetrag | Net total | Amount | Required |
| BT-110 | `VatTotal` | Umsatzsteuer | VAT total | Amount | Required |
| BT-111 | `VatTotalInAccountingCurrency` | Umsatzsteuer in Abrechnungswährung | VAT total in accounting currency | Amount in `Invoice.VatAccountingCurrencyCode` (BT-6) | BT-6 and BT-111 must be supplied together |
| BT-112 | `TaxInclusiveTotal` | Bruttobetrag | Gross total | Amount | Required |
| BT-113 | `PrepaidAmount` | Bereits gezahlt | Prepaid amount | Amount | Optional |
| BT-114 | `RoundingAmount` | Rundungsbetrag | Rounding amount | Amount | Optional |
| BT-115 | `AmountDue` | Zahlbetrag | Amount due | Amount | Required |
