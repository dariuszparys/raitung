using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.XRechnung;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

// Usage: Raitung.Samples.Aot [invoice.xml] [hybrid.pdf] [carrier.pdf]
// Writes the invoice as CII XML and, when a PDF path is given, as a PDF/A-3b hybrid invoice: embedded into the carrier
// PDF if one is given, otherwise into a generated one, extracted again, and its visible text compared with the XML
// (the result is printed, not part of the exit code). Writes the same invoice as an XRechnung in
// UBL next to the XML (invoice-xrechnung-ubl.xml); with RAITUNG_CEN_RULES set to the directory of the CEN rules
// (EUPL-1.2, not bundled) the XRechnung must be valid, without them the CEN part cannot be checked.
var path = args.Length > 0 ? args[0] : "invoice.xml";
var pdfPath = args.Length > 1 ? args[1] : null;
var carrierPath = args.Length > 2 ? args[2] : null;

var invoice = InvoiceCalculator.Calculate(new Invoice
{
    Number = "RE-2026-1000",
    IssueDate = new DateOnly(2026, 12, 3),
    CurrencyCode = "EUR",
    PaymentDueDate = new DateOnly(2027, 1, 2),
    Seller = new Party
    {
        Name = "Muster Software GmbH",
        VatIdentifier = "DE123456789",
        ElectronicAddress = new Identifier("rechnung@muster.example", "EM"),
        Address = new PostalAddress { Line1 = "Musterstraße 1", PostCode = "10115", City = "Berlin", CountryCode = "DE" },
        Contact = new Contact { Name = "Erika Mustermann", Telephone = "+49 30 1234567", Email = "erika@muster.example" },
    },
    Buyer = new Party
    {
        Name = "Beispiel AG",
        ElectronicAddress = new Identifier("einkauf@beispiel.example", "EM"),
        Address = new PostalAddress { Line1 = "Beispielweg 2", PostCode = "80331", City = "München", CountryCode = "DE" },
    },
    Delivery = new Delivery { ActualDeliveryDate = new DateOnly(2026, 11, 30) },
    PaymentInstructions = new PaymentInstructions
    {
        TypeCode = PaymentMeansCodes.SepaCreditTransfer,
        CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051" }],
    },
    Lines =
    [
        new InvoiceLine
        {
            Id = "1",
            Quantity = 12m,
            UnitCode = UnitCodes.Hour,
            Price = new PriceDetails { NetPrice = 95.00m },
            VatCategoryCode = VatCategoryCodes.StandardRate,
            VatRate = 19m,
            Item = new Item { Name = "Software architecture consulting" },
        },
        new InvoiceLine
        {
            Id = "2",
            Quantity = 1m,
            UnitCode = UnitCodes.One,
            Price = new PriceDetails { NetPrice = 39.90m },
            VatCategoryCode = VatCategoryCodes.StandardRate,
            VatRate = 7m,
            Item = new Item { Name = "Reference book" },
        },
    ],
});

var xml = CiiWriter.ToBytes(invoice);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
File.WriteAllBytes(path, xml);

var report = CiiSchemaValidator.Validate(xml);
var totals = TotalsVerifier.Verify(invoice);
var roundTrip = CiiReader.Read(xml) == invoice;

Console.WriteLine($"wrote {path} ({xml.Length} bytes), amount due {invoice.Totals.AmountDue} {invoice.CurrencyCode}");
Console.WriteLine($"XSD: {(report.IsValid ? "valid" : "INVALID")}, totals: {(totals.Count == 0 ? "consistent" : "INCONSISTENT")}, round trip: {(roundTrip ? "equal" : "DIFFERENT")}");
foreach (var issue in report.Issues.Concat(totals))
{
    Console.WriteLine($"  {issue}");
}

// XSD plus the Schematron rules of the profile (the FeRD rules of Factur-X EN 16931, embedded in the package).
var validator = new InvoiceValidator();
var validation = validator.Validate(xml);
Console.WriteLine($"validation: {validation}");
foreach (var finding in validation.Findings.Where(f => f.Severity != IssueSeverity.Information))
{
    Console.WriteLine($"  {finding}");
}

// The same invoice as an XRechnung in UBL: the Leitweg-ID as buyer reference, BT-24 and BT-23 set by Prepare, the
// BR-DE data checked before writing.
var xrechnung = XRechnungInvoice.Prepare(invoice with { BuyerReference = LeitwegId.Create("04011000", "12345") });
var xrechnungIssues = XRechnungInvoice.Check(xrechnung);
var ubl = UblWriter.ToBytes(xrechnung);
var ublPath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path) + "-xrechnung-ubl.xml");
File.WriteAllBytes(ublPath, ubl);
var ublRoundTrip = UblReader.Read(ubl) == xrechnung;
var cenDirectory = Environment.GetEnvironmentVariable("RAITUNG_CEN_RULES");
var cenValidator = string.IsNullOrEmpty(cenDirectory)
    ? validator
    : new InvoiceValidator(new InvoiceValidatorOptions { CenRules = CenRules.FromDirectory(cenDirectory) });
var ublValidation = cenValidator.Validate(ubl);
Console.WriteLine($"wrote {ublPath} ({ubl.Length} bytes), Leitweg-ID {xrechnung.BuyerReference}, XRechnung check: {xrechnungIssues.Count} issues, round trip: {(ublRoundTrip ? "equal" : "DIFFERENT")}");
Console.WriteLine($"XRechnung UBL validation: {ublValidation}");
foreach (var issue in xrechnungIssues)
{
    Console.WriteLine($"  {issue}");
}

foreach (var finding in ublValidation.Findings.Where(f => f.Severity != IssueSeverity.Information))
{
    Console.WriteLine($"  {finding}");
}

// Without the CEN rules the verdict is "not checkable"; the XSD and the XRechnung rules must still find nothing.
var ublOk = xrechnungIssues.Count == 0 && ublRoundTrip && ublValidation.Findings.All(f => f.Severity == IssueSeverity.Information)
    && (ublValidation.IsValid || (string.IsNullOrEmpty(cenDirectory) && ublValidation.NotCheckableReason == NotCheckableReason.RulesNotSupplied));

var hybridOk = true;
if (pdfPath is not null)
{
    var carrier = carrierPath is null ? GenerateCarrier() : File.ReadAllBytes(carrierPath);
    var problems = HybridPdf.Check(carrier);
    foreach (var problem in problems)
    {
        Console.WriteLine($"  carrier: {problem.Kind}: {problem.Message}");
    }

    if (problems.Count > 0)
    {
        return 1;
    }

    // A fixed timestamp makes the output reproducible: the same carrier and invoice give the same bytes. (The
    // generated carrier itself is not reproducible: PdfPig gives every new document a random /ID.)
    var hybrid = HybridPdf.Create(carrier, xml, new HybridPdfOptions { Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero) });
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pdfPath))!);
    File.WriteAllBytes(pdfPath, hybrid);

    var extracted = HybridPdf.Extract(hybrid);
    hybridOk = extracted is not null && extracted.Xml.Span.SequenceEqual(xml) && extracted.ReadInvoice() == invoice;
    Console.WriteLine($"wrote {pdfPath} ({hybrid.Length} bytes, carrier {carrier.Length} bytes), extracted {extracted?.FileName}: {(hybridOk ? "equal" : "DIFFERENT")}");

    var hybridValidation = validator.ValidatePdf(hybrid);
    Console.WriteLine($"hybrid validation ({hybridValidation.AttachmentName}): {hybridValidation}");
    hybridOk &= hybridValidation.IsValid;

    // The generated carrier draws no text, so the check reports NotCheckable (NoText); a carrier from a report engine
    // is compared field by field. The result does not decide the exit code.
    var consistency = HybridPdf.CheckConsistency(hybrid);
    Console.WriteLine($"consistency check: {consistency.Status}{(consistency.NotCheckableReason is { } reason ? $" ({reason})" : string.Empty)}, {consistency.Findings.Count} findings");
    foreach (var notice in consistency.Notices)
    {
        Console.WriteLine($"  {notice}");
    }
}

// A warning-free sample: findings of any severity but information fail the run.
var validationOk = validation.IsValid && validation.Findings.All(f => f.Severity == IssueSeverity.Information);
return report.IsValid && totals.Count == 0 && roundTrip && validationOk && ublOk && hybridOk ? 0 : 1;

// A one-page carrier drawn with vector graphics only. Text needs an embedded font (PDF/A forbids relying on the
// standard 14 fonts), and this sample ships none; real carriers come from a report engine.
static byte[] GenerateCarrier()
{
    var builder = new PdfDocumentBuilder();
    var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
    page.SetStrokeColor(40, 70, 120);
    page.SetTextAndFillColor(40, 70, 120);
    page.DrawRectangle(new PdfPoint(50, 760), 495, 40, lineWidth: 1, fill: true);
    page.ResetColor();
    for (var row = 0; row < 3; row++)
    {
        page.DrawLine(new PdfPoint(50, 640 - (row * 24)), new PdfPoint(545, 640 - (row * 24)), lineWidth: 0.5);
    }

    page.DrawRectangle(new PdfPoint(395, 520), 150, 40, lineWidth: 1);
    return builder.Build();
}
