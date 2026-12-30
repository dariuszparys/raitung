# Invoice fidelity and conversion

## Compare an invoice with a correction

Read both documents into the common model. The comparison needs only the core package.
This example reads the correction with `Raitung.Ubl`.

```csharp
using Raitung;
using Raitung.Cii;
using Raitung.Ubl;

var original = CiiReader.Read(originalXml);
var correction = UblReader.Read(correctionXml);
foreach (var difference in InvoiceComparer.Compare(original, correction))
{
    var field = difference.Before ?? difference.After!;
    Console.WriteLine($"{difference.Kind} {field.Term} {difference.Before?.Path} -> {difference.After?.Path}");
}
```

For example, a changed account can appear at `PaymentInstructions.CreditTransfers[0].Iban`
(BT-84). Inspect that property in both models before accepting the new payment details.
The report leaves values in the models so diagnostics don't disclose account numbers or attachments.
Paths use the model's property names and zero-based indexes. The original and revised paths can differ.

- Lines match by nonblank ID within their parent. Moving a line alone produces no change.
  Hierarchies beyond 256 levels or available stack space throw `InvalidOperationException`.
  Replacing an ID removes the original line's terms and adds the new line's terms.
- VAT groups match by category and numeric rate. As in calculation, category O groups zero with
  an absent rate. If either invoice splits a group, normalized exemption text and code also identify
  the group. The terms themselves still compare exactly.
- A single transfer on each side compares in place. With multiple transfers, the account
  identifier is the key. If a transfer carries both forms of BT-84, both identifiers and their
  candidates are ambiguous. A change of key appears as removals and additions.
- For these keyed groups, `Ambiguous` marks each occurrence with a missing or duplicate key
  on either side. Review those groups in the originals. No fields inside them were paired.
- Other lists are ordered. For instance, the second allowance compares with the second allowance.
  A difference describes that slot and doesn't establish that the same allowance moved or changed.

Strings compare ordinally, attachment content byte for byte and decimals by numeric value.
Zero differs from absence, but `10.00` equals `10.000`. The comparison uses stored values, even
in an unbalanced invoice. Empty containers with no populated terms contribute no differences.
A change from an EXTENDED price discount to a charge removes and adds distinct business terms.

An empty list covers only the compared model values. It cannot reveal unmapped XML, a reader's
earlier normalization, XML spelling, visible PDF text or validation errors. Retain the original
documents for those checks.

## Review a read against the supplier's XML

Use `Raitung.Documents` when you need to keep the original. Open a byte array or a stream
as for [incoming invoices](reading-invoices.md). A PDF uses the selected attachment's XML.

```csharp
using Raitung.Documents;

var document = InvoiceReader.Open(input);
var read = document.ReadWithReport();
foreach (var finding in read.Findings)
{
    Console.WriteLine($"{finding.Effect} {finding.SourcePath} {finding.Field?.Path}");
}

if (!read.IsComplete || read.Findings.Count > 0)
{
    // Review document.Xml at the reported line and position before relying on read.Invoice.
    return;
}
```

`ReadWithReport` calls the ordinary reader first. If that fails, the same
`InvoiceReadException` reaches the caller and `document.Xml` remains available.
Validate those bytes independently. Rewriting the invoice can hide a loss.

A model number is a .NET `decimal`, with at most 28 decimal places and 28 to 29 significant
digits. The CII and UBL readers refuse a number that would have to be rounded to fit, even in
a valid document. Redundant trailing zeros don't count.

A source path uses local XML names and **one-based** sibling indexes, counting siblings
with that local name. The inspector binds by namespace URI. It ignores prefix spelling,
comments, indentation and differences in decimal spelling that preserve the number.
It also ignores `xml:space`, and `schemaLocation` and `noNamespaceSchemaLocation` of the XML Schema instance namespace
(`http://www.w3.org/2001/XMLSchema-instance`). They say where a schema may be found and hold no invoice data. Raitung
never opens those locations. `xsi:type`, `xsi:nil` and an attribute with the same name in another namespace stay unassessed.
A model path instead uses **zero-based** indexes. For a line-level CII `ShipToTradeParty`,
the field identifies its containing line because there is no corresponding delivery
property. Review the entire source group at that location. Two different shipping sites
can both disappear while the original and the rewritten XML both validate.

| Effect | What to review |
| --- | --- |
| Omitted | A value or group the model does not hold, such as a package quantity or delivery note. |
| Changed | A different value, such as a UBL date missing the supplied zone or a trimmed ID. |
| Collapsed | A single slot represents multiple occurrences. Check the discarded one even if its value was repeated. CII retains the last contact, note text, mandate reference (BT-89) and document description (BT-123), UBL the first populated line note. |
| UnsupportedExtension | A foreign element or UBL extension whose meaning the inspector cannot establish. |
| Unassessed | An element, attribute or section outside the checked bindings or resource limits. |

**Scope.** The inspector checks common identifiers, dates, party and contact fields, the payee, the seller tax representative, delivery,
payment, document and preceding invoice references, supporting documents, line items and applied prices, allowances and charges,
VAT breakdowns and totals. Checks apply to CII, UBL Invoice and UBL CreditNote. It recognizes
specific omitted EXTENDED groups, including line deliveries, order details
and discount terms, and checks the [advance payments](#keep-the-details-of-advance-payments), the [invoicee](#keep-the-party-that-receives-the-invoice) and the [other parties](#keep-the-payer-and-the-details-of-payee-and-delivery-party) that EXTENDED keeps. It reports one finding for a skipped group. It doesn't interpret that group's
children. For a document reference in the table below and for a skipped header party, item component, product instance,
exchange record, logistics charge, effective net price or tax group of a price or allowance it reports each supplied value instead, and a UBL attachment once with its file and location. A
repeated XML value can be intentional, for example a payment code repeated for each
account. A collapsed occurrence describes the source cardinality. In UBL the code (BT-81)
comes from the first payment method. Its description (BT-82) can come from a later method
with a populated `name` attribute. Check the two source locations separately. A root due date
(BT-9) takes precedence over a date in a payment method.

A CII issue date (BT-2) can include a time: UNTDID 2379 formats 203, 204, 205 and 208. EN 16931:2026 adds an issue time
(BT-166), and its CII format is not confirmed yet. Format 205 reads with or without the offset from UTC, because the
Factur-X EXTENDED rules define it without one. `IssueDate` is the date as written, without a time zone conversion. The
time must be valid but has no model property, so the report names the `DateTimeString` as `Omitted` without a field.
`CiiWriter` writes the date only. Validation against the current rules still rejects these formats. A time in a date that
the reader requires in format 102, such as a delivery, due or period date, still fails the read.

The D16B schema of XRechnung lets a CII file repeat values that EN 16931 allows only once, and the
official rules warn at most. `CiiReader` keeps the last one. The report names each dropped note text,
seller legal text (BT-33), mandate reference and document description. Ask the sender which one applies.

In CII the report covers every party of the invoice header except the unread parts of seller and buyer. A payee, a tax
representative or a ship-to party can keep its name and ID and still lose its role, address, electronic address or tax
registrations, so each lost value and each lost scheme has its own finding. The field names the group that the model
has (`Payee`, `TaxRepresentative` or `Delivery`), or the identifier when another ID of the party took its place. EXTENDED keeps these values for the payee and the ship-to party, but not for the tax representative, see
[the parties of the settlement and the delivery](#keep-the-payer-and-the-details-of-payee-and-delivery-party). An invoicer, sales agent or another party without a model
property has no field, and the source path shows the role. The issuer reference (`InvoiceIssuerReference`) is not the
remittance information (BT-83), and the payer is not the debited account (BT-91). A ship-to party of a line is still one
finding. Payment terms in Factur-X EXTENDED can name a payee of their own, for example a factoring company. It is not the
payee of the invoice (BG-10), so its values are `Omitted` without a field. Notes, logos, contact persons and the registers behind a legal or tax registration, which only D16B
allows, stay unassessed. In UBL a payee or tax representative element that the reader does not know stays unassessed.
A UBL tax representative ID without the tax scheme VAT is reported as changed, because the reader takes it as the VAT identifier (BT-63).

The finding for a lost value covers the attributes that belong to its kind of value, such as `listID` or `name` on a code
and `currencyID` on an amount, so look at the source element for them. The scheme of a lost party or component ID,
the unit of a lost component, price or allowance quantity and the format of a lost exchange or tax point date have their own
finding. An attribute that doesn't belong to that kind of value stays unassessed. An empty value in a lost group causes
no finding, but a name, scheme or unit that it carries is `Omitted`. In a document reference,
an empty repetition of a value is no loss either, even if it states a language, format or currency. For other values, such
as a seller legal text (BT-33), the earlier occurrence is `Collapsed` even if it is empty.

EXTENDED keeps the [components, batches and serial numbers](#keep-components-batches-and-serial-numbers) of an item. In any
other CII profile the report names each value of an included component
(`IncludedReferencedProduct`) and each batch or serial number of a product instance (`IndividualTradeProductInstance`),
with the scheme of an ID and the unit of a quantity. The field is the item of the line, such as `Lines[1].Item`, and the
source index tells equal components apart. The same holds in EXTENDED for the parts that only D16B defines, such as a
manufacturer ID. The line status (`LineStatusCode`) is reported on the line. It is not the line
subtype (BT-X-8), which EXTENDED keeps. Other product details that the reader skips, such as a brand name, stay unassessed.

`Invoice.CurrencyExchange` keeps the tax exchange record (`TaxApplicableTradeCurrencyExchange`, BG-X-41) of Factur-X EXTENDED: both
currencies, the rate with all its digits and its date. `CiiWriter` writes it back. It changes no total. Other CII profiles
and UBL have no place for it, so `Preview` names it and the writer refuses the invoice until the property is null.
A record without both currencies or a readable rate, or with a rate for more than one unit, is dropped as a whole.
In CII each value of a dropped record, and in every profile of the invoice and payment exchange records that D16B adds (`InvoiceApplicableTradeCurrencyExchange`,
`PaymentApplicableTradeCurrencyExchange`), is reported on its own,
including the rate, its date and the date's format. These findings have no field. Those of a kept record name `CurrencyExchange`. The invoice currency (BT-5), the VAT
accounting currency (BT-6) and a VAT total in that currency (BT-111) can all be kept while the record is lost, and the
report does not derive a rate from them. A UBL exchange rate (`TaxExchangeRate`) stays one unassessed group.

In UBL the model keeps the tax registration of a seller (BT-32) or a buyer with its tax scheme (`TaxRegistrationSchemeId`), and a
card number (BT-87) with its network (`PaymentCard.NetworkId`). The usual codes `FC` and `NA`, in upper or lower case, are
null there, as is a missing code, and `UblWriter` supplies them in upper case. `InvoiceComparer` compares the stored values,
so a model that states `FC` differs from one with null. If a registration is repeated, the first one is kept with its own scheme, and the
report names the others. `CiiWriter` has no place for either code. It writes the number, and `Preview` says that the code is omitted.
`InvoicePdfRenderer` shows neither code. `UblWriter` refuses the scheme `VAT` beside such a number, because it would be read as
the VAT identifier. For VAT identifiers (BT-31, BT-48 and BT-63) the scheme `VAT` is part of the meaning. The VAT point
date code (BT-8) has other codes in UBL than in the model. A mapped code is not a change, but a model code (5, 29 or 72)
that stands in UBL is, because it gets a meaning that the supplier did not state.

UBL requires an order number and, beside a gross price, a discount amount even if there is none. The order number `NA`
beside a sales order (BT-14) means that there is no purchase order (BT-13), and a discount of zero beside a gross price
(BT-148) means that there is no discount (BT-147). Neither value is a finding, although the model does not hold it. Their
attributes are still checked, so a zero in another currency is `Changed`. `NA` without a sales order is kept as the
order number, and any other filler counts as an order number too.

The model keeps one payment card (BG-18), one mandate (BT-89), one creditor ID (BT-90) and one debited account (BT-91).
The card and the CII debited account come from the first payment method that has one. CII takes the last mandate of the
payment terms and the creditor ID of the settlement. UBL takes the mandate and the account from the first mandate group,
even if a later one has more. The UBL creditor ID is an ID with the scheme `SEPA` at the payee or else at the seller. If
an invoice with a payee gives it at the seller only, `DirectDebit.CreditorIdentifierParty` says so and `UblWriter` puts it
back there. The CEN rules allow one such ID, so with one at both the payee's counts and the seller's is `Collapsed`. CII has one place for the ID and no party, so `CiiWriter.Preview` names the lost party. An ID with that scheme at
the buyer is not read and is `Omitted` (BT-46). The name of a debited account, the payer's bank and a national
routing code such as `GermanBankleitzahlID` have no place in the model and are reported as omitted. Several accounts within
one CII method can't be matched and stay unassessed. Third-party payments (BG-DEX-09) are read from an XRechnung
extension invoice only. `PrepaidPayment` in any other UBL document stays unassessed and is not the paid amount (BT-113).

The report covers the prices, allowances and charges of a CII invoice. The sequence number and the base quantity
of an allowance, charge or price adjustment have no place in the model and are `Omitted` in every profile. If a whole
price discount or charge is dropped, its one finding covers them. In EXTENDED it matches applied prices, typed
price variations, the effective net price, price adjustments, included VAT, non-VAT tax codes and logistics charges
with the model. Outside EXTENDED the reader keeps one discount of the applied price for each line, so its other
discounts are `Collapsed` and its charges are `Omitted`. Typed prices beside another one are matched as variations in
every profile, but a single typed price outside EXTENDED is the applied price and its type is `Omitted`. Values
that the reader keeps only in EXTENDED, such as logistics charges and VAT exemption reasons of allowances, are
`Omitted` in any other profile. A reason code that names a code list other than the one its term implies (UNTDID 5189
for allowances, 7161 for charges) loses that list, except for the fixed schema value `4465_AllowanceChargeReasonCode`. The report describes what the reader kept. It does not depend on
the Factur-X release that a validator applies.

In an XRechnung extension UBL Invoice the same line checks apply to sub-lines (BG-DEX-01) at every
depth, matched by position within their parent. Findings keep the terms of an invoice line, such as BT-131, and the
path names the sub-line. The model keeps the currency of a sub-line's net amount, the currency of its prices and its tax
scheme if they differ from the invoice currency (BT-5) and VAT, and a rewrite returns them. See
[below](#keep-the-currency-and-tax-scheme-of-a-sub-line) for the limits. Any other line or allowance that supplied `USD` or
`GST` is reported as `Changed` at `@currencyID` or `TaxScheme/ID`, because writing uses the invoice currency and VAT. A `SubInvoiceLine` in any other UBL document is unassessed.
Factur-X EXTENDED sub-lines are ordinary lines with a parent ID (BT-X-304) and are checked as such.

A CII line can carry its own VAT exemption reason. The model keeps the text (BT-X-96) and code (BT-X-97) in
EXTENDED and in XRechnung 3.0 (see [below](#keep-the-vat-exemption-reason-of-a-line)). In any other profile the report
names each one as `Omitted` on its line (BG-30). The rewritten invoice can validate without the explanation that the
supplier gave for that line.

Document references are checked in the role that the reader gives them.

| Reference | What the reader does with it |
| --- | --- |
| Invoiced object (type code 130, BT-18, on a line BT-128) | All of them, in order. `InvoicedObjectIdentifier` and `ObjectIdentifier` hold the single one of EN 16931: the last in CII, the first in UBL. The others are beside it, see [below](#keep-several-object-references-and-the-quotation). |
| Tender or lot (BT-17), project (BT-11) | One slot. CII keeps the last document with type code 50 as tender. UBL keeps the first `OriginatorDocumentReference`, and the first `ProjectReference` or document with type code 50 as project. |
| Any other type code, no type code, or 130 without an ID in the CII header | A supporting document (BG-24) with its ID, description, location and file. A code other than 916 is `Changed` in CII, because writing uses 916, and `Omitted` in UBL, which writes none. |
| A line reference with another type code or none | Kept with its type code. Without one it counts as an invoiced object and is `Changed`, because writing uses 130. A CII reference with a blank ID and no scheme, type code or other value causes no finding. |
| A CII line reference without an ID | Not in the model. Its other values are `Omitted`. |
| Quotation in CII | Kept in EXTENDED with its ID, date and, on a line, line number. In any other profile each supplied value is `Omitted`. |
| Demand forecast, promotional deal, requisitioner and ultimate customer order in CII. In a line agreement also the seller order, contract and additional documents | Not in the model. Each supplied ID, line number and date is `Omitted`. |
| Despatch and receiving advice in the header | The ID is kept, a CII issue date is `Omitted`. |

The order of references alone causes no finding. An empty file arrives in the model unchanged. That a writer leaves it
out is an export finding.

Coverage is partial. For example, some address details of a lost bank and
elements outside the supported profiles can be unassessed. An unassessed group can contain significant data.
The inspector uses a second, bounded XML tree. Beyond 200,000 XML reader events plus attributes,
or an element name longer than 256 characters, it reports the whole document (`/`) as unassessed.
Sub-lines also have a limit of 20,000,000 path characters, counting the model path of the parent line once for each
element and attribute. Sub-lines beyond it stay unassessed. Only a very large invoice with deep nesting reaches it.
After 4,096 findings a final `/` marks an unassessed remainder. An empty complete report means
only that no differences were found in the checked source information.

Previously, some repeated UBL elements such as a second payment terms note could leave the
reader on the same element indefinitely. These occurrences are now consumed while the first
populated value remains selected.

## Keep the currency and tax scheme of a sub-line

The XRechnung rules accept a sub-line in `USD` on a EUR invoice, or one with the tax scheme `GST`. `UblReader` stores such a
code on the `SubInvoiceLine` and `UblWriter` writes it back at the same place.

| Property | What it belongs to | `null` stands for |
| --- | --- | --- |
| `NetAmountCurrencyCode` | The net amount (BT-131) | The invoice currency (BT-5) |
| `PriceCurrencyCode` | The net price, gross price and price discount (BT-146 to BT-148) | The invoice currency (BT-5) |
| `TaxSchemeId` | The category and rate (BG-DEX-06) | `VAT` |

- Raitung converts no amount. Changing a code changes the unit of the number next to it and nothing else.
- Prices of one sub-line in different currencies have no common code. (The zero discount that UBL requires beside a gross
  price doesn't count.) `PriceCurrencyCode` stays `null` then, and the import
  report names each amount that a rewrite would relabel. The same goes for sub-line allowances and charges.
- The rules add up sub-lines without looking at the currency (BR-DEX-02), and so does `XRechnungInvoice`. A valid
  verdict doesn't say that mixed currencies add up.
- An ordinary invoice line has no such codes. EN 16931 has one invoice currency, and the rules reject another tax scheme
  there (BR-CO-04).
- CII has no sub-lines. `CiiWriter.Preview` reports each direct sub-line of an invoice line, and the writer refuses the
  invoice.

## Keep the VAT exemption reason of a line

A supplier can explain a VAT exemption on the invoice line itself. EN 16931 has no term for that, only for the reason of
a whole VAT breakdown entry (BT-120, BT-121). `CiiReader` stores the line's reason in `InvoiceLine.VatExemptionReason`
and `VatExemptionReasonCode`, and `CiiWriter` writes it back on the same line.

| Target | Line reason, code or both |
| --- | --- |
| Factur-X EXTENDED | Written. They also assign the line to a VAT breakdown entry. |
| XRechnung 3.0 CII (CIUS, extension, CVD) | Written. D16B and the KoSIT rules accept each combination. The code must be in the VATEX list. |
| Factur-X EN 16931 and BASIC | Refused. FeRD marks both elements as not used. |
| UBL | Refused. The CEN rules UBL-CR-600 and UBL-CR-601 ask to leave both out. |

- In XRechnung the line reason is only an explanation. `InvoiceCalculator` groups by category and rate and never copies a
  line reason to BT-120. Set the reason of the VAT breakdown yourself. This also applies if you change an EXTENDED
  invoice with several reasons for one category and rate to XRechnung: its entries become one, without a reason.
- `Preview` names each line reason that a target refuses. Before converting such an XRechnung to UBL, set both
  properties to `null` if the invoice may lose the explanation.

## Keep the details of advance payments

In Factur-X EXTENDED a supplier can list the payments received before the invoice (BG-X-45). `Invoice.AdvancePayments` keeps
each one in order: the amount, the date, its taxes and the invoice that requested it. `CiiWriter` writes them back for 1.09.2
and 1.10.

- They are evidence for the paid amount (BT-113) and change no total. Raitung doesn't check that they add up to it, and
  `InvoiceCalculator` leaves both as they are. They are not payment terms.
- Other CII profiles and UBL have no place for them. `Preview` names each one and the writer refuses the invoice. The
  import report names each `SpecifiedAdvancePayment` that another CII profile supplied as `Omitted`. To convert an invoice
  that may lose the details, set `AdvancePayments = []` first. The paid amount stays.
- A date with a time (format 205) is reported as `Omitted`, because the model holds the day only. A payment without a
  readable amount is `Omitted` as a whole.
- The writer doesn't check that a payment has a tax, although the Factur-X rules require one. Validate the output.

## Keep the party that receives the invoice

In Factur-X EXTENDED the invoice can go to somebody other than the buyer: the invoicee (BG-X-36). `Invoice.Invoicee` keeps
its name, trading name, identifiers, role, registrations, addresses and contacts. `CiiWriter` writes them back for 1.09.2 and
1.10.

- Raitung never fills one party from another. Without an invoicee in the XML, `Invoicee` is null, even if the buyer has the
  same name.
- Other CII profiles and UBL have no place for it. `Preview` names it, the writer refuses the invoice, and the import report
  names each value that another CII profile supplied as `Omitted`. Set `Invoicee = null` first to convert without it.
- The description of the party (`Description`), a scheme on its plain `ID` and a scheme on a contact's email address are
  `Omitted`. The Factur-X rules don't provide for them.
- `InvoicePdfRenderer` shows the EN 16931 profile only and refuses an invoice with an invoicee.
- An address without a country reads with an empty `CountryCode`. Validate the output, because Factur-X requires one.

## Keep the payer and the details of payee and delivery party

Factur-X EXTENDED tells more about the parties than EN 16931. `CiiReader` and `CiiWriter` keep it for 1.09.2 and 1.10:

| Property | Contents |
| --- | --- |
| `Invoice.Payer` | The party that pays (BG-X-73), if it isn't the buyer. The debited account (BT-91) stays in `PaymentInstructions`. |
| `Invoice.InvoiceIssuerReference` | The issuer's own reference (BT-X-204). The remittance information (BT-83) is another value. |
| `Payee.Details` | Role, trading name, further identifiers, registered and postal address, electronic address, tax registrations and contacts. |
| `Delivery.Details` | The same for the party that receives the delivery, whose address is `Delivery.Address`. |

- The properties of EN 16931 (`Payee.Name`, `Delivery.LocationIdentifier` and so on) work as before. If a party has several
  identifiers, the first one is there and the others are in `Details.AdditionalIdentifiers`.
- Other CII profiles and UBL have no place for these values. `Preview` names each one and the writer refuses the invoice.
  To convert without them, set the property to null, for example `Payee = invoice.Payee with { Details = null }`.
- A party of a line, the invoicer and the ship-from party still have no property and are reported when they are lost.

## Keep several object references and the quotation

An invoice can name several objects, such as meters or subscriptions. EN 16931 defines one for the invoice (BT-18) and one for
a line (BT-128). Factur-X EXTENDED permits more, and other files have them too. Raitung keeps all of them:

| Property | Contents |
| --- | --- |
| `Invoice.InvoicedObjectIdentifier`, `InvoiceLine.ObjectIdentifier` | The single object, as before |
| `Invoice.AdditionalInvoicedObjectIdentifiers`, `InvoiceLine.AdditionalObjects` | The others, in document order, repeated ones included |
| `InvoiceLine.ObjectTypeCode`, `LineObjectReference.TypeCode` | The role on a line (UNTDID 1001). 130 is the default and stands for an invoiced object |
| `Invoice.Quotation`, `InvoiceLine.Quotation` | The quotation in Factur-X EXTENDED (BG-X-61, BG-X-47) |

- A CII reader takes the last object as the single one, a UBL reader the first. The writers put it back in that place, so the
  properties stay the same when an invoice changes its syntax, although the order of the elements can differ.
- Setting the single property replaces that object only. To drop the others, clear the list. If the single property is null and
  the list is not, one of the others takes its place when the invoice is read again. `Preview` names it.
- Outside EXTENDED `Preview` reports the further objects, and line type codes other than 130, as `UnsupportedByProfile`. The
  writers still write them, because leaving them out would be a silent loss. UBL validation then fails (UBL-SR-04, UBL-SR-52),
  and CII validation warns or fails, depending on the profile.
- `CiiWriter` writes a quotation in EXTENDED only. The other profiles and UBL refuse it until `Quotation` is null.
- The tender (BT-17), the project (BT-11) and the supporting documents (BG-24) keep their own properties.
- `InvoicePdfRenderer` shows all objects and refuses a quotation.

## Keep components, batches and serial numbers

In Factur-X EXTENDED an item can list the products it consists of (BG-X-1) and the batches and serial numbers of the delivered
pieces (BG-X-84). `Item.Components` and `Item.Instances` keep them in document order, and `CiiWriter` writes them back for
1.09.2 and 1.10.

- A component describes the item. It is no invoice line, and it changes no quantity, price, VAT or total. The quantity of a
  component counts for one item, not for the line.
- Raitung doesn't compare the number of serial numbers with the invoiced quantity.
- Other CII profiles and UBL have no place for them. `Preview` names each one, and the writer refuses the invoice until both
  lists are empty. Raitung never moves them into the item description or into lines of their own.
- An incomplete component never stops the read. A missing name (BT-X-18) or unit stays empty. Validate the output, because
  Factur-X requires them.
- `InvoicePdfRenderer` refuses an invoice with either of them.

## Keep the code and measure of an item attribute

An item attribute (BG-32) has a name and a value in EN 16931. In Factur-X EXTENDED the supplier can give a code beside or instead
of the name, and a measure with a unit instead of the value. `ItemProperty` keeps both forms: `TypeCode` (BT-X-11),
`TypeCodeListId` (BT-X-11-1), `Measure` (BT-X-12) and `MeasureUnitCode` (BT-X-12-0).

- Without a name in the XML `Name` is empty, and without a text value `Value` is empty. Raitung never makes up a name for a code
  or writes a measure as text.
- **The code list needs Factur-X 1.10.** `CiiWriter` refuses it for 1.09.2, the default, and `Preview` names it. Pass
  `FacturXRelease.V110`, or set `TypeCodeListId` to null if the code is from UNTDID 6313 or the Factur-X list.
- Other CII profiles and UBL have only a name and a value. The writers refuse a code or a measure, and so does
  `InvoicePdfRenderer`. If you clear them, give the attribute a name and a value. `Preview` names one that lacks either.
- An attribute with neither a name nor a code, or with neither a text value nor a readable measure, still stops the read.

## Keep GROUP lines that leave out values

In Factur-X EXTENDED a line can be a heading for the lines below it (`GROUP`) or a remark (`INFORMATION`). Such a line can
leave out its quantity, net price, net amount and VAT category. `CiiReader` keeps the line in its place, and what the
supplier left out is null: `Quantity`, `Price.NetPrice`, `NetAmount` or `VatCategoryCode`. `CiiWriter` leaves out the same
values, for 1.09.2 and 1.10.

- **Null is absent, zero is a value.** A free item has a net price of 0, a heading has none. The comparison keeps them apart.
- **These lines are no sales.** `InvoiceCalculator` doesn't count them. It only fills in a missing allowance or charge amount
  that a base amount and a percentage give.
- **To supply a value, set it. To leave it out, set it to null.** A quantity unit needs a quantity, and the VAT of the net
  price needs the net price. The writer refuses one without the other, and `Preview` names the property.
- **A detail line still needs all four.** Without them the read fails, and `InvoiceDocument.Xml` stays available. The writers
  refuse a detail line with a null, or with the blank category that an empty XML element gives. `InvoiceCalculator` fills in
  the net amount and refuses a line without one of the others.
- UBL and other profiles have no such lines. `Preview` says so, and the writers refuse the invoice. So does `InvoicePdfRenderer`.

A line VAT group without a category code keeps its rate and exemption reason. If it holds only a tax type or a
`DueDateTypeCode`, the report lists these as omitted.

## Tell the net due date from a discount deadline

A Factur-X EXTENDED invoice can offer 2% off until 13 December and ask for the full amount by
2 January. Each deadline is a separate `SpecifiedTradePaymentTerms` group and the supplier can list
them in any order. `CiiReader` returns the net deadline and the text of that same group.

| Payment terms in the XML | `PaymentDueDate` | `PaymentTerms` |
| --- | --- | --- |
| Net 30 until 2 January, then a 2% discount until 13 December | 2027-01-02 | Net 30 |
| A 2% discount until 13 December, then Net 30 until 2 January | 2027-01-02 | Net 30 |
| Only a 2% discount until 13 December | `null` | The discount text |
| Two dates and no structured discount to tell them apart | `null` | `null` |
| Two installments, each with a `PartialPaymentAmount` | `null` | `null` |

The reader recognizes a discount by its `ApplicableTradePaymentDiscountTerms` group, never by the
wording. A `null` date on such an invoice means that no single net deadline could be identified.
Look at the original XML before you schedule the payment. `ReadWithReport` reports each date and
text it left out with its line and position. If both properties are `null`, supply one of them before
writing the invoice again, because a positive amount due needs a due date or payment terms (BR-CO-25).

Outside EXTENDED, an invoice has one payment terms group. Its date and text are returned as given.

## Check the supplier's original line pricing

Inspect `InvoiceDocument` before rewriting or recalculating it. A CII line can specify a gross
price per two units and a net price per one. An ordinary import can retain the net basis for
both. EXTENDED can refuse to read that same pair. In either case `CheckLinePricing` can
identify the conflict directly from the saved XML.

```csharp
var document = InvoiceReader.Open(bytes);
foreach (var finding in document.CheckLinePricing())
{
    Console.WriteLine($"{finding.Field.Path} at XML line {finding.LineNumber}. {finding.Reason}");
    // Treat StoredAmount and CalculatedAmount as invoice data.
}
```

The check compares each top-level detail line with its own inputs in CII, UBL Invoice
or UBL CreditNote. It uses the applied net price, quantity and positive price basis.
A missing basis means one. The calculator rounds the price product to cents, then adds
the supplied line charges and subtracts the supplied line allowances. It does not reapply
item discounts. At €9.90 per unit, €198.00 represents 20 units. Changing the quantity
to 21 gives €207.90. A second line that cancels the €9.90 difference leaves both findings visible.

Findings use a zero-based line index and one-based XML coordinates. A `OneSidedBasis`
identifies an explicit basis on only one of two applied prices, even when it is one unit.
A rewrite can copy it to the other price. Ordinary CII uses the net basis or, if absent,
the gross basis for the comparison, so the same line can also have a separate amount
difference. EXTENDED can refuse this input. Two conflicting bases, a nonpositive divisor
or incompatible units prevent a reliable amount comparison. Repeated inputs, unsupported
precision, a model read failure or an unresolved VAT-inclusive calculation can yield
`InsufficientEvidence`. The same
inspection limits as the import report apply. The original XML, stored amounts and
validation findings stay unchanged.

These are supplementary arithmetic observations. The amount comparison uses the exact
cent result of Raitung's calculator. A difference may still lie within a published
tolerance, for instance under XRechnung R120. Continue to run the selected XML rules
for their own tolerances and severities. Use [Factur-X pricing](extended-pricing.md) for
variations, effective prices and the complete VAT-inclusive method. Use `ReadWithReport`
to see other source data lost or changed during import.

## Preview a UBL export

Call `UblWriter.Preview` with the exact model you intend to write. It uses the same
invoice or credit note selection as the writer, including the XRechnung extension
exception for type code 81. It works offline without writing XML.

```csharp
using Raitung.Ubl;

var preview = UblWriter.Preview(invoice);
foreach (var finding in preview.Findings)
{
    Console.WriteLine($"{finding.Effect} {finding.Field.Path} {finding.Reason}");
}

if (preview.HasWriteBlocker)
{
    throw new InvalidOperationException("The selected UBL writer cannot export this invoice.");
}

if (preview.Findings.Count > 0)
{
    // Ask the sender to review the source field and any TargetField before accepting a loss.
    return;
}

var xml = UblWriter.ToBytes(invoice);
// Validate the bytes separately with the intended rule set.
```

For example, if the seller has both a contact name and a department, only the name
will reach the recipient. If the department is the only contact point, its value will
return in `Seller.Contact.Name`. Check with the sender before changing the contact point.

| Effect | Meaning in UBL |
| --- | --- |
| `Omitted` | A value disappears on the round trip, including an explicit zero discount beside a gross price. A zero without a gross price survives. |
| `Normalized` | A value returns in a different form or property. `TargetField` identifies where to look. A project name returns as the default. The reader trims and classifies BT-84 by IBAN form, without checking its validity. |
| `RejectedByWriter` | The writer cannot carry the supplied feature, such as EXTENDED pricing or an XRechnung sub-line in a credit note. |
| `InvalidInput` | A structural requirement of this writer is missing or inconsistent, such as a missing line net total, an allowance or charge without an amount, or both forms of BT-84 on one transfer. |
| `UnsupportedByProfile` | The writer writes the value, but the target doesn't allow it. That is a further invoiced object, a line type code other than 130, or a specification identifier (BT-24) of a Factur-X profile that exists only in CII: MINIMUM, BASIC WL, BASIC or EXTENDED. |

`RejectedByWriter` and `InvalidInput` block writing. If blocked, other findings describe individual fields
in isolation. Correct the input or choose a compatible target, then repeat the preview.

**Scope.** The preview checks the documented round-trip exceptions for both parties,
projects, payment accounts and prices. It also checks the purchase order placeholder,
empty attachments, selected blank contact, address, account and item fields, and implicit
third party payment currency. The structural checks cover required references, payment
means, VAT totals and groups, quantity and price units, XRechnung extension groups and
EXTENDED terms refused by the writer. Sub-lines use their own indexed paths and the
same depth limit as model comparison.

A clean preview covers these checks only. It doesn't check every empty string, XML
character, line ending, identifier, code or note convention. It cannot guarantee the
result will read back, satisfy a recipient's rules or balance. No check changes the
model, calls the calculator or replaces [validation](validation.md).

## Preview a CII export

Choose the target profile through its specification identifier (BT-24) on a copy of the
model. Choose the Factur-X release separately. The overload without a release uses
1.09.2. XRechnung keeps its D16B schema with either release argument.

```csharp
using Raitung.Cii;
using Raitung.CodeLists;

var candidate = invoice with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier };
var release = FacturXRelease.V110;
var preview = CiiWriter.Preview(candidate, release);
if (preview.Findings.Count > 0)
{
    foreach (var issue in preview.Findings)
    {
        Console.WriteLine($"{issue.Field.Path} {issue.Effect} {issue.Reason}");
    }

    return; // Hold the invoice for review, including any unsupported or unassessed fields.
}

var bytes = CiiWriter.ToBytes(candidate, release);
var schema = CiiSchemaValidator.Validate(bytes, release);
// Check the schema result and the applicable business rules before sending.
```

A detailed invoice targeting MINIMUM illustrates two separate questions. The writer
omits the stored totals BT-106 through BT-108. It still emits invoice lines, which the
MINIMUM schema excludes. The reader can recover the lines even when the XML fails the
schema. A sender should choose a compatible profile or resolve the mismatch explicitly.

The report uses the UBL preview's effects and one further classification.
For CII, `UnsupportedByProfile` means a populated field or occurrence lies outside a checked
binding. It can coexist with `RejectedByWriter` when a release-specific pricing feature
also stops the writer. `Unassessed` marks an unknown profile. A negative
`HasWriteBlocker` alone does not mean the target is appropriate.

**Scope.** The preview checks the following cases.

- MINIMUM and BASIC WL exclude invoice lines. MINIMUM also restricts parties, addresses,
  notes, delivery, payment, accounting, VAT, references, allowances, charges and totals.
  BASIC and BASIC WL restrict contacts, additional references, payment details, rounding
  and VAT point dates. BASIC limits item details and line references.
- XRechnung CII uses D16B, which permits only one preceding invoice. The writer refuses an
  XRechnung with several, and the preview reports each later occurrence of BG-3 as
  `RejectedByWriter`. This covers the CIUS, the extension and CVD. Write UBL to keep every
  reference, or select a Factur-X profile other than MINIMUM if the recipient accepts it.
- CII cannot write XRechnung sub-lines or third party payments. A discount, including
  zero, requires an applied gross price. The preview checks missing quantity bases, VAT
  and payment combinations, the writer's EXTENDED requirements, the number and type
  of price variations and the [1.10 pricing terms](extended-pricing.md).
- Local party identifiers precede global identifiers in CII. Check both the destination
  index and any trimmed identifier or scheme. A single simple EXTENDED adjustment can
  return as `PriceDiscount`. With no distinct accounting currency, BT-111 can disappear
  or return as BT-110 if there was no invoice VAT total. The preview also checks VAT point
  data without a breakdown, payment text without a type, empty files and selected blank
  identifiers, addresses, contact and item fields.

This is a check of populated fields and known writer requirements. It doesn't establish
that all mandatory fields are present or check every character, code list, cardinality,
business rule or amount. For example, an invalid unit code can round-trip unchanged and
fail the 1.10 schema. Validate the actual XML against the same target and release.

## Remove what the target can't hold

The writers refuse an invoice that holds a value without a place in the target, for example the payer of a Factur-X
EXTENDED invoice in UBL. `WithoutRejectedValues` returns a copy without these values. The original invoice stays as it is.

```csharp
// BT-24 names the rules that the recipient applies. The method doesn't change it.
var candidate = invoice with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier };
foreach (var finding in UblWriter.Preview(candidate).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter))
{
    Console.WriteLine($"{finding.Field.Path} {finding.Reason}"); // Payer UBL has no payer of its own. ...
}

var target = UblWriter.WithoutRejectedValues(candidate);
var ubl = UblWriter.ToBytes(target);
```

`CiiWriter.WithoutRejectedValues` does the same for the profile in BT-24 and the Factur-X release. Set the target profile
on the copy first.

- `GROUP` and `INFORMATION` lines go as a whole, with their text. UBL and the other profiles would bill them.
- Price adjustments take the gross price with them, because it would contradict the net price without them. The net price
  stays.
- XRechnung sub-lines (BG-DEX-01) go with all their content, except in an XRechnung extension UBL Invoice.
- CII has no place for a price discount, adjustments or a VAT-inclusive gross price without the gross price (BT-148). They go
  in every profile, and the net price stays.
- Factur-X 1.09.2 has no place for the code list of an item attribute. The code goes with it, because it could mean something
  else without its list. An attribute that has no name or value left goes as a whole.
- The method never recalculates an amount.
- What decides the amount due stays, and the writer still refuses the invoice: logistics service charges, third party
  payments (except in an XRechnung extension UBL Invoice), advance payments whose sum the paid amount (BT-113) doesn't cover and
  lines with an unknown subtype. Decide these cases yourself.
- The writer also still refuses several preceding invoices in an XRechnung CII, a creditor identifier of a missing payee in
  UBL and invalid input, such as a price with both a discount and adjustments (in CII only beside a gross price) or a billed line without a net price.
- EXTENDED permits several VAT breakdowns for one category with different exemption reasons. They stay as they are, although
  the EN 16931 rules reject them.
- A removed value can be one that a business rule asks for, such as the only reason of a charge. Validate the XML.

## Check decimal places before sending

Use `AmountPrecision` from the core package with the exact model you will give the writer.
The check reads stored amounts and leaves every decision about rounding to you.

```csharp
using Raitung;
using Raitung.Ubl;

var findings = AmountPrecision.CheckUbl(invoice); // Or AmountPrecision.CheckCii(invoice).
if (findings.Count > 0)
{
    foreach (var finding in findings)
    {
        Console.WriteLine($"{finding.Field.Path} {finding.Field.Term} " +
            $"{finding.EmittedDecimalPlaces} places, limit {finding.AllowedDecimalPlaces} {finding.RuleIds}");
        // Show finding.Value only to an authorized reviewer.
    }

    return;
}

var xml = UblWriter.ToBytes(invoice);
// Validate the actual XML before sending.
```

A prepayment of `10.000m` (BT-113) can balance and compare equal to `10.00m`. Both writers
preserve the third zero. The first amount fails BR-DEC-16 in CII and UBL, plus UBL-DT-01 in
UBL. There is no conversion loss. Each finding identifies the occurrence and retains the
original `decimal`, including its scale. Its `ToString()` omits the value.

| Checked amounts | Business terms | Decimal rules |
| --- | --- | --- |
| Document allowances and charges, including bases | BT-92, 93, 99, 100 | BR-DEC-01, 02, 05, 06 |
| Document totals | BT-106 through BT-115 | BR-DEC-09 through BR-DEC-18, with the VAT exception below |
| VAT breakdown | BT-116, 117 | BR-DEC-19, 20 |
| Line net amount | BT-131 | BR-DEC-23 |
| Line allowances and charges, including bases | BT-136, 137, 141, 142 | BR-DEC-24, 25, 27, 28 |

- **CII** uses the same precision checks for Factur-X 1.09.2 and 1.10. MINIMUM checks only
  BT-109, 110, 112 and 115. BASIC WL excludes line terms. BASIC, EN 16931, EXTENDED and
  XRechnung use the full table. Other identifiers receive the same EN 16931 checks without
  any assessment of their additional rules.
- **UBL Invoice and CreditNote** use EN 16931 and UBL-DT-01. The latter also covers
  XRechnung extension sub-line amounts and third party payments (BT-DEX-002).
- **VAT totals** are special. CII BR-DEC-13 and BR-DEC-15 compare BT-110 and BT-111
  numerically, so `190.000m` is allowed and `190.001m` is flagged. The check examines
  each currency independently. With a second currency the published BR-DEC-13 predicate
  can pass even when BT-110 has excess digits. UBL counts the written digits for both
  totals and reports UBL-DT-01 with CEN 1.3.16.
- Quantities, percentages, unit prices, price discounts and additional Factur-X terms
  are outside this check. A quantity of `0.00001m` and a unit price of `0.00005m` can
  both be valid. Check [export restrictions](#preview-a-cii-export) separately. If a
  writer would refuse the invoice, the precision results describe fields in isolation.
  The UBL check uses the same sub-line depth limit as model comparison.

## Assess a conversion against the original

A recipient can get valid CII from a UBL invoice and still lose the time zone on its
issue date. A CII project name can change in valid UBL. Use `Raitung.Documents` to
decide whether the result needs review. The operation reads the original, predicts
export effects, writes to memory and compares the read-back model with the imported one.
It never recalculates totals or validates either document.

```csharp
using Raitung.CodeLists;
using Raitung.Documents;

// For a hybrid PDF this uses the original XML selected by the document reader.
var document = InvoiceReader.Open(input);
var assessment = document.AssessConversion(InvoiceProfiles.En16931.SpecificationIdentifier);
Console.WriteLine($"{document.Syntax} -> {assessment.TargetSyntax} {assessment.Status}");

foreach (var group in assessment.Groups)
{
    foreach (var item in group.Imports)
    {
        Console.WriteLine($"Import {item.Effect} {item.SourcePath} {item.Field?.Path}");
    }

    foreach (var item in group.Predictions)
    {
        Console.WriteLine($"Export {item.Effect} {item.Field.Path} {item.TargetField?.Path}");
    }

    foreach (var item in group.Observations)
    {
        Console.WriteLine($"Observed {item.Kind} {item.Before?.Path} -> {item.After?.Path}");
    }
}

if (assessment.Status != ConversionStatus.NoChangesWithinScope || assessment.PrecisionFindings.Count != 0)
{
    // Keep document.Xml for review. Check assessment.Failure if a stage failed.
    return;
}

var converted = assessment.TargetXml.ToArray();
// Independently validate document.Xml and converted against the intended rules.
```

CII converts to UBL Invoice or CreditNote using the writer's type-code selection.
Both UBL roots convert to CII. Calling `AssessConversion()` preserves the imported
specification identifier (BT-24). The example selects EN 16931 explicitly. This changes
only BT-24 on a copy. The comparison includes a change of profile even when intentional.
Inspect `Source.SpecificationIdentifier` and `TargetSpecificationIdentifier` before
accepting the result. A new identifier alone cannot make data comply with another profile.

For a CII target, use `document.AssessConversion(targetRelease: FacturXRelease.V110)`
with `using Raitung.Cii;` to select Factur-X 1.10. The default is 1.09.2. XRechnung
keeps D16B. A source BT-24 cannot establish which Factur-X release the supplier used.
For UBL the assessment recognizes EN 16931 and XRechnung identifiers. It flags the
Factur-X profiles that exist only in CII as unsupported, and every other identifier as unassessed.

| Status | What to do |
| --- | --- |
| `Blocked` | There is no output. Check `Failure` for `SourceRead` or `Write`. A discount without a gross price can block CII. Inspect the original and the available predictions. |
| `Incomplete` | Review unassessed source content, target restrictions, unmatched occurrences or unconfirmed predictions. If `Failure` is `TargetRead`, the target XML is available but the reader could not build a model. |
| `ChangesDetected` | Review the known import and observed changes. Some changes, such as a selected profile, may be intentional. |
| `NoChangesWithinScope` | No difference was found by these checks. Check precision and validation separately. This status can accompany invalid XML. |

**Reading a group.** The model path and term identify an occurrence. When a department
becomes the only UBL contact name, one prediction can explain both a removed department
and an added name. The group retains both observations. A prediction for a composite term
such as an attachment covers its filename, MIME code and content at that index. A prediction
for an individual property takes precedence. When a whole group moves, its terms stay
together, such as a preceding invoice's number and date. Only an explicit, unique target
mapping links an addition to its source. Ambiguous source and target lines stay separate,
even with the same index. `TargetOnly` marks observations with no associated source.
An unmapped input without a field gets its own group with the original XML path.

**Coverage.** A blocked or incomplete result can still have `HasChanges` set. That flag
counts known import effects and observed changes. A prediction alone cannot set it.
Use `Import`, `Export` and `Differences` for the individual stage results. For example,
two line deliveries can be missing on import even when the compared models agree.
`PrecisionFindings` concern the target amounts and never affect this comparison.

The limits of the [import inspection](#review-a-read-against-the-suppliers-xml),
[UBL preview](#preview-a-ubl-export), [CII preview](#preview-a-cii-export) and
[model comparison](#compare-an-invoice-with-a-correction) still apply. The report holds
invoice data, including `Source.Xml`, `Import.Invoice`, the available `TargetXml` and
`ReadBack`. Protect it like the original invoice. Use the existing readers and writers
directly if you need detailed exceptions, which can include supplier data.
