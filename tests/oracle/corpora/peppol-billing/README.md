# Peppol BIS Billing fixtures

Raitung authors created these fictitious UBL documents from the repository’s own invoice models. The writer test reproduces files 01 and 02 byte for byte from `XRechnungInvoices.Simple()` and `XRechnungInvoices.CreditNote()` with Peppol identifiers and synthetic GLNs. Files 03–22 make the following changes to those documents.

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
| 19 | A relative external-document URL on a domestic German invoice triggers DE-R-T02, a warning in 3.0.22 and fatal in 3.1.0. |
| 20 | The Slovak type-384 correction from file 12 supplies a preceding invoice reference, satisfying SK-R-001. |
| 21–22 | A Luxembourg supplier on a credit note has a VAT number whose six-digit base leaves a remainder of 3 modulo 89. The two-digit checksum 03 passes PEPPOL-COMMON-R058. Changing it to 04 triggers a warning in 3.1.0. |

Both Peppol releases run against the same documents. Refresh the per-layer Saxon expectations with `just oracle-refresh peppol-billing peppol-billing-3.1.0`.
