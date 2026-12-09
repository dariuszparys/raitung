# Peppol BIS Billing fixtures

Raitung authors created these fictitious UBL documents from the repository’s own invoice models. The writer test reproduces files 01 and 02 byte for byte from `XRechnungInvoices.Simple()` and `XRechnungInvoices.CreditNote()` with Peppol identifiers and synthetic GLNs. Files 03–18 make the following changes to those documents.

| Files | Behavior exercised |
| --- | --- |
| 01–02 | An Invoice in Profile 01 and a CreditNote in Profile 02. |
| 03–05 | Incorrect specification identifier, missing process identifier and unsupported process identifier. |
| 06–08 | Incorrect payable amount, missing buyer and order reference, and a credit note with both an incorrect payable amount and an unsupported process. |
| 09–11 | German seller and buyer with missing contact telephone, the same contact with an Austrian buyer, and a German domestic invoice with a two-digit telephone number. |
| 12–13 | Type 384 correction with Slovak supplier and buyer, followed by the same correction with an Austrian buyer. |
| 14 | Seller and buyer both have GLNs with incorrect check digits. Both occurrences must be reported at their respective endpoints. |
| 15 | Two supplier VAT identifiers exercise a CEN cardinality finding and the evaluation of country predicates in the Peppol rules. |
| 16 | A Greek supplier’s invoice identifier contains a fractional branch number. The national rule attempts to cast it to an integer. The payable amount also breaks CEN rule BR-CO-16. |
| 17–18 | Profile 02 credit notes with a missing specification identifier, then with a downstream CIUS identifier that starts with the accepted base identifier. |

The expected TSV records the two Saxon runs for every document. Refresh it with `just oracle-refresh peppol-billing`.
