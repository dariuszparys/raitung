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
