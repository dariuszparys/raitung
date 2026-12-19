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

A source path uses local XML names and **one-based** sibling indexes, counting siblings
with that local name. The inspector binds by namespace URI. It ignores prefix spelling,
comments, indentation and differences in decimal spelling that preserve the number.
A model path instead uses **zero-based** indexes. For a line-level CII `ShipToTradeParty`,
the field identifies its containing line because there is no corresponding delivery
property. Review the entire source group at that location. Two different shipping sites
can both disappear while the original and the rewritten XML both validate.

| Effect | What to review |
| --- | --- |
| Omitted | A value or group the model does not hold, such as a package quantity or delivery note. |
| Changed | A different value, such as a UBL date missing the supplied zone, a trimmed ID or a decimal rounded on read. |
| Collapsed | A single slot represents multiple occurrences. Check the discarded one even if its value was repeated. CII retains the last contact, UBL the first populated line note. |
| UnsupportedExtension | A foreign element or UBL extension whose meaning the inspector cannot establish. |
| Unassessed | An element, attribute or section outside the checked bindings or resource limits. |

**Scope.** The inspector checks common identifiers, dates, party and contact fields, delivery,
payment and preceding invoice references, line items and applied prices, allowances and charges,
VAT breakdowns and totals. Checks apply to CII, UBL Invoice and UBL CreditNote. It recognizes
specific omitted EXTENDED groups, including line deliveries, order details, advance payments
and discount terms. It reports one finding for a skipped group. It doesn't interpret that group's
children. A repeated XML value can be intentional, for example a payment code repeated for each
account. A collapsed occurrence describes the source cardinality.

Coverage is partial. For example, supporting documents, sub-lines, price variations, some party
roles and payment details can be unassessed. An unassessed group can contain significant data.
The inspector uses a second, bounded XML tree. Beyond 200,000 XML reader events plus attributes,
or an element name longer than 256 characters, it reports the whole document (`/`) as unassessed.
After 4,096 findings a final `/` marks an unassessed remainder. An empty complete report means
only that no differences were found in the checked source information.

Previously, some repeated UBL elements such as a second payment terms note could leave the
reader on the same element indefinitely. These occurrences are now consumed while the first
populated value remains selected.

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
| `InvalidInput` | A structural requirement of this writer is missing or inconsistent, such as a missing line net total or both forms of BT-84 on one transfer. |

The last two effects block writing. If blocked, other findings describe individual fields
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
