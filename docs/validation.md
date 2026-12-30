# Validate an invoice

Install `Raitung.Validation` for CII and UBL XML. Add `Raitung.Validation.Pdf` to
check the invoice embedded in a PDF. Each report separates format findings from
business rule findings and includes rule identifiers, severity, location and messages.

The [standards compatibility table](standards-compatibility.md) lists versions,
rule sources and how the selection affects the verdict.

## Validate invoice XML

Use a byte array or a stream as `xml`. To validate an [opened invoice](reading-invoices.md#open-an-incoming-invoice),
pass `document.Xml.ToArray()`. You can validate the original XML even if model reading failed.

```csharp
using Raitung.Validation;

var validator = new InvoiceValidator();                         // the rules for Factur-X are embedded
InvoiceValidationReport result = validator.Validate(xml);       // a byte[] or a Stream
foreach (ValidationFinding finding in result.Findings)
{
    Console.WriteLine(finding);                                 // kind, severity, rule ID, message
}
```

| `result.Status` | How to interpret it |
| --- | --- |
| `Valid` | The required checks passed. Findings can include warnings and information. |
| `Invalid` | The XML is malformed, violates the schema (`FormatFindings`) or breaks a rule with effective error severity. |
| `NotCheckable` | No scenario matches the specification identifier, required rules are missing or a rule could not be evaluated. A dynamic error appears as a finding with outcome `Error`. |

`result.RuleSets` tells which rule sets ran, and `result.Notices` lists, among others, every place
where the Saxon-compatible evaluation changed a result (`InvoiceValidatorOptions.SaxonCompatible`
turns it off).

The validator checks well-formedness and the schema first. A format error ends the check.
The specification identifier (BT-24) selects the business rules. Raitung includes the FeRD
rules for the Factur-X / ZUGFeRD profiles MINIMUM through EXTENDED, in the releases 1.09.2 and 1.10;
[you select the release](#select-the-factur-x-release). XRechnung 3.0.2
uses the KoSIT configuration, its severity overrides, XRechnung 2.6.0 rules and
[separately supplied CEN rules](#cen-rules).

By default the identifier `urn:cen.eu:en16931:2017` in CII selects the Factur-X EN 16931 profile
with the FeRD rules, as Mustang checks it. To check exactly as the KoSIT validator does (D16B schema
and the CEN rules for that identifier too), pass `Scenarios = ValidationScenarios.KoSit`.

## Checks beyond the published rules

The published rule sets miss some requirements of the standards. Raitung checks these itself, after the rule sets,
and adds what it finds to `Findings`. Such a finding has the source `AdditionalChecks.Source` (`"Raitung"`) and a rule
identifier that starts with `RAITUNG-`. It is never an error, so `Status` stays the verdict of the published rules.

| Rule identifier | Severity | What it means |
| --- | --- | --- |
| `RAITUNG-PAYMENT-TERMS-MISSING` | Warning | The amount due (BT-115) is positive, but the invoice has neither a due date (BT-9) nor payment terms (BT-20). A blank value counts as missing. EN 16931 requires one of them in rule BR-CO-25. The CEN and XRechnung rules don't contain that rule, and Factur-X 1.09.2 has it only in EXTENDED. If a rule set reports BR-CO-25 itself, Raitung adds nothing. MINIMUM has neither field and isn't checked. |
| `RAITUNG-ATTACHMENT-NAME-CASE` | Warning | XRechnung: the file name of an attachment (BT-125) differs from an earlier one only in upper and lower case, such as `bill.pdf` and `BILL.PDF`. BR-DE-22 requires names that are unique regardless of case. The published rule rejects only exact duplicates. |
| `RAITUNG-ATTACHMENT-XML-MALFORMED` | Warning | XRechnung extension: an attachment is declared as `application/xml` but isn't well-formed XML or uses an undeclared namespace prefix. The published BR-DEX-01 checks only the declared type. |
| `RAITUNG-ATTACHMENT-XML-NESTED` | Warning | XRechnung extension: the text of an element in an XML attachment is an XML document of its own, in a CDATA section or escaped. The specification rules this out in its note on BR-DEX-01. A complete markup fragment such as `<b>text</b>` counts as a document too. |
| `RAITUNG-ATTACHMENT-XML-WELL-FORMED` | Information | XRechnung extension: an XML attachment is well-formed and neither of the two warnings above applies. Whether the recipient accepts this kind of XML, or whether encoded data such as Base64 hides a document, cannot be established. |
| `RAITUNG-ATTACHMENT-XML-NOT-CHECKED` | Information | XRechnung extension: an XML attachment wasn't fully checked. It has more than 16 MiB, a document type declaration, or an encoding or XML version that .NET doesn't support, or a nested document can't be read for such a reason. The same applies once 1,000 XML attachments and texts of the invoice that look like XML failed to parse. |
| `RAITUNG-DISCOUNT-WHITE-SPACE` | Warning | XRechnung: a cash discount line in the payment terms (BT-20) has white space before or after it. BR-DE-18 rules that out, but the published rule ignores it. If the published rule reports BR-DE-18, Raitung adds nothing. |
| `RAITUNG-DELIVERY-POSTCODE` | Warning | XRechnung: the delivery postcode (BT-78) can't be a postcode, as BR-DE-12 requires. [What is checked](#what-is-checked-for-the-delivery-postcode) |
| `RAITUNG-THIRD-PARTY-DESCRIPTION-REPEATED` | Warning | XRechnung extension: two third party payments have the same description (BT-DEX-003), which must be unique within the invoice. The published BR-DEX-12 reports a missing description. The amounts and BR-DEX-09 are not affected. |
| `RAITUNG-ENCODING-NOT-UTF-8` | Warning | XRechnung: the XML as received isn't encoded in UTF-8 or declares another encoding. Section 6.1 of the specification requires UTF-8. |

The checks run once the document passed the format check. They work offline, leave the document unchanged and don't
put the content of an attachment or its file name into a message. Outside the XRechnung extension the published rules
reject `application/xml`, so Raitung doesn't read such an attachment there. `RuleSets` doesn't list Raitung's own
checks. To show only what the published rules report, filter by source:

```csharp
var published = result.Findings.Where(finding => finding.Source != AdditionalChecks.Source);
```

### What is checked for the delivery postcode

- **Germany (BT-80 is `DE`):** the postcode must have exactly five digits. Whether the postcode exists isn't checked.
- **Other countries, or no country:** Raitung reports only a value without any letter or digit, such as `?`. It doesn't
  know the formats of other countries, so no finding doesn't mean that the postcode is right there.
- **Missing or blank:** the published rule BR-DE-11 reports it.

## Where the XRechnung specification and the KoSIT rules differ

Raitung reports some gaps in the published rules [itself](#checks-beyond-the-published-rules). It doesn't report the two
cases below. There the KoSIT rules differ from the XRechnung 3.0.2 text or from how XML works, and Raitung gives the
same verdict as the KoSIT validator. The results below come from the KoSIT validator 1.6.3 with the
configuration of 2026-08-31, which contains the XRechnung rules 2.6.0. A later release can change them.

### Sub-lines without a quantity or price

The [specification][xr-302] requires more of a sub-line (`SUB INVOICE LINE`, BG-DEX-01) than the rules check:

| Sub-line field | Specification | [UBL Extension binding][xr-302-ubl], table 1.1 | KoSIT rules | `UblReader` |
| --- | --- | --- | --- | --- |
| Quantity (BT-129) and its unit (BT-130) | Exactly one (section 16.1) | Not listed | Not checked | Optional, `null` when absent |
| Price details (BG-DEX-07) with the net price (BT-146) | Exactly one (sections 16.1 and 16.7) | Exactly one, but the UBL element is optional | Not checked | Optional, `null` when absent |
| VAT category code (BT-151) | Exactly one (section 16.8) | Not listed, only its group BG-DEX-06 | Not checked, only that there is one VAT group (BR-DEX-03) | Required, throws `InvoiceReadException` |
| Item name (BT-153) | Exactly one (section 16.5) | Not listed, only its group BG-DEX-02 | Not checked | Required, throws `InvoiceReadException` |

The official test suite of 2026-08-31 leaves these fields out itself. Of the 80 sub-lines in its examples 04.01 to 04.04,
11 lack a quantity or a price: ten in `04.03a-INVOICE_ubl.xml` and one in `04.04a-INVOICE_ubl.xml`. Both examples are
valid, and Raitung reads them. So `Valid` doesn't tell you that every sub-line has a quantity, a unit and a price. Check
`SubInvoiceLine.Quantity`, `UnitCode` and `Price` if you need them.

A sub-line without an item name or VAT category code is different. The validator still reports `Valid`, as KoSIT does,
but the model needs both and reading fails. That is a limit of the model, not a finding about the invoice. The original XML stays available
in `InvoiceDocument.Xml`.

### The prefix of an empty delivery group in CII

The CII schema requires `ApplicableHeaderTradeDelivery` even when there is nothing to put into it. Rule PEPPOL-EN16931-R008
forbids empty elements and makes an exception for this one, but it looks for the literal name
`ram:ApplicableHeaderTradeDelivery`. In XML a prefix is only an abbreviation for a namespace, so `agg:` can stand for the
same thing. The rule doesn't recognize that:

| Document | KoSIT and Raitung |
| --- | --- |
| Official example `01.01a-INVOICE_uncefact.xml`, prefix `ram` | Valid |
| The same example with the prefix `agg` | Invalid, PEPPOL-EN16931-R008 |
| The `agg` version after `CiiReader` and `CiiWriter`, which writes `ram` | Valid |

All three documents hold the same invoice. The second verdict follows from how the rule is written. It isn't a reading
error or a fault in the rule engine. If you send CII, use the usual prefixes `rsm`, `ram`, `udt` and `qdt`, as `CiiWriter` does.

### Validate the bytes you received

Validate and store the original bytes before you read the invoice into the model or write it again. A rewrite can turn an
invalid document into a valid one, as the table shows, and then the report no longer describes what the sender sent.
`InvoiceDocument.Xml` holds the [original XML](invoice-fidelity.md).

[xr-302]: https://xeinkauf.de/app/uploads/2024/07/302-XRechnung-2024-06-20.pdf
[xr-302-ubl]: https://xeinkauf.de/app/uploads/2024/06/XRechnung302-Syntaxbinding-UBL2.1-2024-06-20.pdf

## Explain a failed amount rule

Call `ValidateWithExplanations` with the original XML bytes. The validator runs once.
The returned `Report` is the full validation result. Each entry in `Findings` pairs
the original finding with its optional explanation. Keep the report for the verdict,
severity, rule text, XPath and location.

```csharp
var result = validator.ValidateWithExplanations(xml);
foreach (var entry in result.Findings)
{
    // Show amounts only to someone entitled to see the invoice.
    string message = entry.Explanation?.German ?? entry.Finding.Message;
    Console.WriteLine(message);
}
```

For example, the line net amounts €56.97, €52.50, €24.69 and €80.00 add up to €214.16.
If the sender recorded €214.17, BR-CO-10 identifies BT-106 at `Totals.LineNetTotal`.
The explanation gives `Actual = 214.17m`, `Expected = 214.16m` and both `English` and
`German` text. Check the original lines with the sender. If they are correct, correct
BT-106 in the source system, review the dependent totals and validate the new XML.
The explanation leaves the received document and all findings intact.

The supported assertions are BR-CO-10 through BR-CO-17 in the tested CEN rules
and the embedded Factur-X rules where those identifiers apply. The selected rules
compare supplied amounts, which can differ from a fresh calculation. For example,
CII BR-CO-15 can also accept BT-109 as BT-112. `Alternative` identifies this case.
BR-CO-17 can compare the absolute VAT amount in a specific group, such as
`VatBreakdown[1].TaxAmount` for the second group. Check `PermittedRange` for the
endpoints, their inclusivity and whether the comparison uses the magnitude. For
a nonzero rounded VAT rate CII includes the tolerance endpoints and UBL excludes
them. A missing VAT rate or one that rounds to zero uses the signed amount and
XPath rounding, which accepts −0.50 and excludes +0.50.

`IsMissing` distinguishes an absent target from a stored zero. Uncertain figures
remain null, including amounts outside the exact decimal range. In Saxon-compatible
mode CII can distinguish negative zero from positive zero. When `SignOfZeroDiffers`
is true, compare the signs with `decimal.IsNegative` or read the localized text.
Unknown rules, untested sources, dynamic errors and format errors retain their original
findings without a guessed explanation. A readable invoice model is unnecessary.

## Select the Factur-X release

Factur-X 1.10 (ZUGFeRD 2.6) applies from 4 January 2027. It uses the same specification identifiers as
Factur-X 1.09.2 (ZUGFeRD 2.5), so the invoice doesn't tell the validator which release the sender used.
`Raitung.Validation` embeds the schemas, rules and code lists of both releases for all five profiles.

A validator without a release applies 1.10. Raitung 1.x applied 1.09.2, so the same call can give another
verdict after the update to 2.0.0. `CiiWriter` still writes 1.09.2 by default. The test invoices it writes are
valid with both releases. Set `FacturXRelease` to apply 1.09.2:

```csharp
using Raitung.Cii;
using Raitung.Validation;

var validator1092 = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });
InvoiceValidationReport report1092 = validator1092.Validate(xml);
foreach (RuleSetResult rules in report1092.RuleSets)
{
    Console.WriteLine($"{rules.Name} {rules.Version} {rules.State}");   // Factur-X EN16931 1.09.2 Completed
}
```

- The release selects the schema, the rules and the code lists of the profile together.
- `RuleSets` names the release that was applied: version `1.09.2` or `1.10.0`. If a schema error ends the
  check, the rule set has the state `Skipped` and still names the release.
- The option applies to `Validate`, `ValidatePdf` and `ValidatePdfWithXmp`. It doesn't change the XRechnung,
  EN 16931 (KoSIT) and Peppol scenarios.
- To reproduce a verdict of Raitung 1.x, pass `FacturXRelease.V1092` unless you selected 1.10 there.
- To run the schema check of a release alone, call `CiiSchemaValidator.Validate(xml, release)`.
  Without a release it uses 1.10 too.
- For the additional EXTENDED price relationships in sections 7.6.1 and 7.6.3, use
  [the pricing checks](extended-pricing.md#calculate-or-verify) alongside the published XML rules.

[What changes between the two releases](standards-compatibility.md#what-changes-with-factur-x-110)

## Validate the XML in a PDF

Use `Raitung.Validation.Pdf` with the same validator and a hybrid PDF in `hybrid`.
The extension lives in the `Raitung.Validation` namespace. It checks the embedded XML.
[Checking the labels of the PDF](hybrid-pdf.md#check-the-labels-of-a-hybrid-pdf),
[comparing the visible text](hybrid-pdf.md#consistency-of-a-hybrid-pdf) and checking
PDF/A conformance are separate operations. A valid `xrechnung.xml` doesn't make the PDF an
[XRechnung](hybrid-pdf.md#embed-an-xrechnung).

```csharp
InvoiceValidationReport fromPdf = validator.ValidatePdf(hybrid);    // the embedded XML only
```

`fromPdf.AttachmentName` is the file name of the attachment. A PDF that cannot be read, has no
invoice attachment, or has several that XMP can't tell apart gives an invalid report with one format finding.

Opening, extracting, validating and comparing select the same attachment. To get the names of
competing attachments with a report, import `Raitung.Pdf` and use the `WithXmp` methods.

```csharp
var validation = validator.ValidatePdfWithXmp(hybrid);
var comparison = HybridPdf.CheckConsistencyWithXmp(hybrid);
if (validation.CompetingFileNames.Count > 0)
{
    Console.WriteLine(string.Join(", ", validation.CompetingFileNames));
}
else
{
    Console.WriteLine($"{validation.AttachmentName} {validation.Report.Status} {comparison.Report.Status}");
}
```

When XMP cannot choose between embedded invoices, neither check runs. Validation reports one
format error and comparison reports `NotCheckable` with reason `AmbiguousInvoice`. Both list
the competing names, including duplicates. A missing invoice leaves both lists empty and gives
`NoInvoice` for comparison. An unreadable PDF still gives a format error in validation and throws
`HybridPdfException` in comparison. `ValidatePdf` and `CheckConsistency` give the same reports without the names.

Applications upgrading from `1.0.0-alpha.1` need a reference to `Raitung.Validation.Pdf`
for `ValidatePdf`. The method and namespace are unchanged.

## CEN rules

The XRechnung and EN 16931 scenarios need the CEN EN 16931 validation rules.
Raitung excludes these EUPL-1.2 rules from its NuGet packages.
Download both archives from
[ConnectingEurope release 1.3.16](https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-1.3.16)
and verify their hashes before loading them.

| Archive | SHA-256 |
| --- | --- |
| `en16931-cii-1.3.16.zip` | `1cd53cb8a84d38aedc82c0caede217da983a7934dd663f793a092fd66443c561` |
| `en16931-ubl-1.3.16.zip` | `bafada015efbc5248bf5e05ad2191e1d9833ef96e9dd5f4bce420a747342da85` |

```csharp
CenRules cen = CenRules.FromArchives(File.OpenRead("en16931-cii-1.3.16.zip"), File.OpenRead("en16931-ubl-1.3.16.zip"));
// or CenRules.FromDirectory("rules/cen-1.3.16") with cii/ and ubl/ unpacked below it,
// or CenRules.FromSchematron(ciiStream, ublStream) with the preprocessed .sch files
var xrechnung = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = cen });
```

`eng/fetch-cen-rules.sh` (`just fetch-cen-rules`) downloads and verifies both archives and unpacks
them for `FromDirectory`. Other releases are accepted and the report flags the version difference.
Without CEN rules, an XRechnung document yields `Invalid` if the XRechnung rules find an
error. Otherwise it yields `NotCheckable` with `RulesNotSupplied`.

A complete example that publishes with Native AOT is in
[samples/Raitung.Samples.Aot](https://github.com/dariuszparys/raitung/blob/main/samples/Raitung.Samples.Aot/Program.cs).

## Validate a Peppol BIS Billing document

When an incoming UBL Invoice or CreditNote is intended for Peppol BIS Billing, choose
`ValidationScenarios.PeppolBilling`. It selects the UBL schema by the root element and checks
the specification identifier (BT-24) and business process identifier (BT-23) against the rules.
The scope is the invoice XML. Peppol transport and envelope validation are separate from this check.

From the repository root, run `just fetch-peppol-rules 3.1.0` to download and verify
`CEN-EN16931-UBL.sch` and `PEPPOL-EN16931-UBL.sch`. Deploy the files together and select
their release when loading them. Validation then runs offline.

```csharp
using Raitung.Validation;

var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    Scenarios = ValidationScenarios.PeppolBilling,
    PeppolBillingRules = PeppolBillingRules.FromDirectory(".tools/rules/peppol-3.1.0", PeppolBillingRelease.V310),
});
using var invoice = File.OpenRead("invoice.xml");
var report = validator.Validate(invoice);
Console.WriteLine(report.Status);
if (report.Status == ValidationStatus.NotCheckable)
{
    Console.WriteLine(report.NotCheckableReason);
}
foreach (var finding in report.Findings)
{
    Console.WriteLine($"{finding.Source} {finding.RuleId} {finding.Location}: {finding.Message}");
}
foreach (var rules in report.RuleSets)
{
    Console.WriteLine($"{rules.Name} {rules.Version} {rules.State}");
}
```

To reproduce a 3.0.22 verdict, run `just fetch-peppol-rules 3.0.22` and pass
`".tools/rules/peppol-3.0.22"` with `PeppolBillingRelease.V3022`. The loader overloads without
a release argument select 3.1.0. In Raitung 1.x they selected 3.0.22, and loading those files without the
release now throws `InvalidDataException`. The CEN layer is 1.3.16 for 3.0.22 and 1.3.17 for 3.1.0.

The loader checks the SHA-256 of each file and throws `InvalidDataException` if it differs from
the pinned release. The report lists each rule set's version and state. A format error stops
validation before either rule set runs. If only one file is supplied, validation runs that layer
and marks the other `NotSupplied`. If a rule cannot be evaluated, the report returns
`NotCheckable` with reason `RuleErrors`, even when another rule reports a fatal finding.
Otherwise, a fatal finding gives `Invalid`. If the available rules pass, a missing layer gives
`NotCheckable` with reason `RulesNotSupplied`.
Leave `PeppolBillingRules` unset to run the UBL schema check alone.

## Schematron engine

`Raitung.Schematron` is an ISO Schematron engine with an XPath 2.0 subset and
`xsl:function`, written in C# without dependencies. Rules are compiled once and can be used from
any number of threads. Where Saxon (which the KoSIT validator and Mustang run) departs from the
XPath specification, the engine follows Saxon and reports a notice whenever that changes a result.
Its findings match Saxon's on every document of the test corpora in the [oracle tests](../CONTRIBUTING.md#oracle).
`document()` reads only files supplied with the rules. Loading rules with an unsupported
construct raises an error.

With `ValidationScenarios.KoSit`, the validator matches the KoSIT verdict on every
document in the reference corpora.

## Limitations

Raitung checks technical conformance. Legal and tax assessment are outside its scope.
We test against the KoSIT validator and Mustang. The official KoSIT validator remains the
reference for XRechnung. New KoSIT, FeRD or CEN releases require updates to the packages
or the rules you supply.
