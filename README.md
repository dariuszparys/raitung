# ![Raitung](https://raw.githubusercontent.com/dariuszparys/raitung/v2.1.1/assets/raitung.svg)

Read, write and validate German and European e-invoices in C# on .NET 10 and .NET 11.
Raitung supports CII and UBL XML, XRechnung, and ZUGFeRD / Factur-X PDFs.
It runs offline, supports Native AOT and needs no Java runtime.

[![Watch the Raitung film: a mole reads an invoice by headlamp](https://raw.githubusercontent.com/dariuszparys/raitung/main/assets/raitung-film.jpg)](https://www.youtube.com/watch?v=iXd2rqN41JE)

[Watch how Raitung reads, writes and validates e-invoices](https://www.youtube.com/watch?v=iXd2rqN41JE) (2:27, with English subtitles).

## Is Raitung right for you?

Raitung fits if your application runs on .NET 10 or .NET 11 and works with CII, UBL, XRechnung or ZUGFeRD / Factur-X
invoices. Everything runs inside your process, without a Java runtime or an online service. If a required rule
is missing or can't be evaluated, Raitung never reports the invoice as valid.

Choose something else, or plan for extra work, in these cases:

- **Your project can't use .NET 10 or later.** The packages target `net10.0`, which .NET 11 projects can use too.
  Projects on .NET Framework, .NET Standard or earlier .NET versions can't reference them.
- **You need XRechnung 4.0.** Raitung validates [XRechnung 3.0.2](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/standards-compatibility.md).
- **You need another national XML format.** Raitung reads and writes CII and UBL only.
- **You want to send invoices.** Raitung can validate Peppol BIS Billing documents, but it doesn't connect to
  Peppol or any other network.
- **You need every ZUGFeRD EXTENDED field in the object model.** The model covers
  [part of that profile](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/standards-compatibility.md#what-is-tested-and-what-isnt).
  You can still access the complete original XML.
- **You want to embed invoices in signed or encrypted PDFs.** Raitung [rejects them](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/hybrid-pdf.md#use-an-existing-pdf).
- **You need fixes for older versions.** Only the [latest version](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/versioning.md) receives them.
- **You want a tool, not a library.** Raitung has no command line tool or user interface.

## Choose a package

| I want to… | Install |
| --- | --- |
| Open an incoming XML invoice or hybrid PDF and inspect its attachments | [Raitung.Documents](https://www.nuget.org/packages/Raitung.Documents/2.1.1) |
| Create an invoice, calculate totals or read and write CII | [Raitung](https://www.nuget.org/packages/Raitung/2.1.1) |
| Read or write UBL invoices and credit notes | [Raitung.Ubl](https://www.nuget.org/packages/Raitung.Ubl/2.1.1) |
| Embed invoice XML in an existing PDF, extract it or compare it with the visible text | [Raitung.Pdf](https://www.nuget.org/packages/Raitung.Pdf/2.1.1) |
| Render an invoice or credit note as a German or English A4 PDF | [Raitung.Pdf.Rendering](https://www.nuget.org/packages/Raitung.Pdf.Rendering/2.1.1) |
| Validate CII or UBL XML | [Raitung.Validation](https://www.nuget.org/packages/Raitung.Validation/2.1.1) |
| Validate the XML inside a hybrid PDF | [Raitung.Validation.Pdf](https://www.nuget.org/packages/Raitung.Validation.Pdf/2.1.1) |
| Run Schematron rules independently | [Raitung.Schematron](https://www.nuget.org/packages/Raitung.Schematron/2.1.1) |

## Open your first invoice

In a .NET 10 or .NET 11 console project, install the reader.

```sh
dotnet add package Raitung.Documents --version 2.1.1
```

Save [this sample invoice](https://raw.githubusercontent.com/dariuszparys/raitung/v2.1.1/tests/oracle/corpora/cii-generated/full.xml)
as `full.xml` in the project directory. Replace `Program.cs` with the following code.

```csharp
using Raitung.Documents;

using var input = File.OpenRead(args[0]);
var document = await InvoiceReader.OpenAsync(input);

Console.WriteLine($"{document.Container} / {document.Syntax}");
Console.WriteLine(document.ReadInvoice().Number);
```

Run `dotnet run -- full.xml`. The sample prints its format and invoice number.

```text
Xml / Cii
RE-2026-0042
```

Pass a UBL invoice or a Factur-X PDF in place of `full.xml` to try another format. The reader
detects the format from the contents. It preserves the original invoice XML in `document.Xml`.
You can inspect `document.SupportingDocuments` even if `ReadInvoice()` fails.

## Guides

- **Receive invoices** · [Open XML and PDFs](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/reading-invoices.md#open-an-incoming-invoice) · [Limit uploads and cancel reads](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/reading-invoices.md#limit-an-incoming-upload) · [Read supporting files](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/reading-invoices.md#inspect-supporting-documents)
- **Check incoming amounts** · [Inspect original line prices](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/invoice-fidelity.md#check-the-suppliers-original-line-pricing) · [Check VAT](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/writing-invoices.md#check-the-vat-on-a-received-invoice) · [Explain failed amount rules in German or English](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#explain-a-failed-amount-rule)
- **Compare and convert** · [Compare corrections](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/invoice-fidelity.md#compare-an-invoice-with-a-correction) · [Review a CII or UBL conversion](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/invoice-fidelity.md#assess-a-conversion-against-the-original)
- **Write invoices** · [Calculate totals and write CII](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/writing-invoices.md#calculate-totals-and-write-cii) · [Write UBL and XRechnung](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/writing-invoices.md#ubl-and-xrechnung) · [Offer cash discounts (Skonto)](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/writing-invoices.md#offer-cash-discounts-skonto)
- **Reconcile checkout** · [Start with VAT-inclusive prices](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/checkout.md) · [Split discounts and charges](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/checkout.md#split-a-basket-discount-or-charge) · [Trace and compare the amount due](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/checkout.md#trace-the-calculation-to-the-amount-due)
- **Work with PDFs** · [Render a PDF](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/hybrid-pdf.md#render-an-invoice) · [Embed existing XML](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/hybrid-pdf.md#embed-an-existing-invoice-xml-file) · [Repair a carrier](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/hybrid-pdf.md#repair-a-carrier-before-embedding-the-invoice)
- **Validate invoices** · [Interpret findings](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#validate-invoice-xml) · [Select Peppol BIS Billing rules](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#validate-a-peppol-bis-billing-document) · [Compare PDF text with XML](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/hybrid-pdf.md#consistency-of-a-hybrid-pdf)
- **Switch libraries** · [Move from ZUGFeRD-csharp](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/migrate-from-zugferd-csharp.md)
- **Run a service** · [Share validators across requests](https://github.com/dariuszparys/raitung/blob/v2.1.1/benchmarks/README.md#thread-safety-and-throughput) · [Check throughput](https://github.com/dariuszparys/raitung/blob/v2.1.1/benchmarks/README.md#results)

## Checked against the reference validators

These are the results for Raitung 2.1.1. The test files include invalid invoices and PDFs, so the checks
also cover rejections.

| Reference | What was compared | Result |
| --- | --- | --- |
| KoSIT validator 1.6.3, XRechnung 3.0.2 configuration of 2026-08-31 | Verdicts on 461 CII and UBL invoices, 296 of which KoSIT rejects | [Same verdict](https://github.com/dariuszparys/raitung/blob/v2.1.1/tests/Raitung.Validation.Tests/KositVerdictTests.cs) on all 461 |
| Mustang 2.26.0, Factur-X 1.09.2 | Verdicts on 37 CII invoices, 26 of which Mustang rejects | [Same verdict](https://github.com/dariuszparys/raitung/blob/v2.1.1/tests/Raitung.Validation.Tests/FacturXReleaseTests.cs) on all 37 |
| Mustang 2.27.0, Factur-X 1.10 | Verdicts on the same 37 invoices, 7 of which Mustang rejects | [Same verdict](https://github.com/dariuszparys/raitung/blob/v2.1.1/tests/Raitung.Validation.Tests/FacturXReleaseTests.cs) on all 37 |
| veraPDF 1.30.4 (PDF/A-3b) and Mustang 2.26.0 | 46 hybrid PDFs that must pass, 23 faulty PDFs that must fail | [All 69 as expected](https://github.com/dariuszparys/raitung/blob/v2.1.1/CONTRIBUTING.md#check-pdfa-conformance) |

The KoSIT and Mustang verdicts on XML are [recorded in the repository](https://github.com/dariuszparys/raitung/blob/v2.1.1/tests/oracle/expected),
and the tests compare Raitung with them. The KoSIT comparison uses `ValidationScenarios.KoSit` and the separately
downloaded [CEN rules](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#cen-rules). veraPDF and Mustang check the PDFs again
[before each release](https://github.com/dariuszparys/raitung/actions/runs/53271864617).
Matching verdicts on these files doesn't guarantee the same verdict on every invoice.
The official KoSIT validator remains the reference for XRechnung.

## Validation and compatibility

The checks use ZUGFeRD 2.6 / Factur-X 1.10 by default, which applies from 4 January 2027. To check with 1.09.2,
[select the release](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#select-the-factur-x-release)
explicitly with `FacturXRelease.V1092`. Both releases use the same
profile identifiers. See [EXTENDED pricing](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/extended-pricing.md)
for price changes, effective prices and VAT-inclusive amounts.

Opening a document and validating it are separate operations. The XRechnung and
CEN EN 16931 scenarios require the [CEN rules](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/validation.md#cen-rules)
as a separate download. A missing rule set can produce `NotCheckable`. The
[standards table](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/standards-compatibility.md)
lists the supported rule versions.

`ValidatePdf` checks the embedded XML. Use `HybridPdf.CheckConsistency` to compare
invoice values with the visible text. PDF/A conformance requires a separate check.

The 2.1.1 PDF packages are tested with Blattkern `0.12.2` and accept its later patches. If you
reference Blattkern directly, use a version from `0.12.2` up to, but not including, `0.13.0`. See the [release notes](https://github.com/dariuszparys/raitung/releases/tag/v2.1.1)
and [support policy](https://github.com/dariuszparys/raitung/blob/v2.1.1/docs/versioning.md) before upgrading.

## The name

*Raitung* is an old German word for **rendering accounts**. Anyone who managed someone
else’s money had to give a regular account of income and expenses. The
[Deutsches Rechtswörterbuch](https://drw.hadw-bw.de/drw-cgi/zeige?darstellung=v&index=lemmata&term=reitung-1)
records the spelling *raitung* under *Reitung*.

The verb *raiten* meant to calculate, to give an account or to pay.
[Grimm’s dictionary](https://lautwandel.de/lemma/reiten/dwb?formid=R04288)
offers one explanation for its origin. It connects the word to Old High German *reiti*
(“ready”), perhaps from laying out the money for a purchase.

In [Upper Austrian salt mines](https://opac.geologie.ac.at/ais312/dokumente/JOM_83_0153-0242.pdf#page=81),
a *Raitung* was the regular settling of accounts and payment of miners’ wages.
That’s why our mole keeps the books by headlamp. An invoice is a small *Raitung*,
an account of what is owed.

## Project

[Roadmap](https://github.com/dariuszparys/raitung/blob/main/ROADMAP.md) · [Build and contribute](https://github.com/dariuszparys/raitung/blob/v2.1.1/CONTRIBUTING.md) · [Report a vulnerability](https://github.com/dariuszparys/raitung/blob/main/SECURITY.md)

Raitung is licensed under [Apache 2.0](https://github.com/dariuszparys/raitung/blob/v2.1.1/LICENSE).
For bundled schemas, rules, the sRGB profile and fonts, see [NOTICE](https://github.com/dariuszparys/raitung/blob/v2.1.1/NOTICE) and [third-party notices](https://github.com/dariuszparys/raitung/blob/v2.1.1/THIRD-PARTY-NOTICES).
