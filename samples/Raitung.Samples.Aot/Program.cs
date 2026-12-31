using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.XRechnung;

// Usage: Raitung.Samples.Aot [invoice.xml] [hybrid.pdf] [carrier.pdf]
// Writes the invoice as CII XML and, when a PDF path is given, as a PDF/A-3b hybrid invoice: embedded into the carrier
// PDF if one is given, otherwise into the bundled blank page, extracted again, and its visible text compared with the XML
// (the result is printed, not part of the exit code). Also writes XRechnung and Peppol Billing invoices in UBL.
// RAITUNG_CEN_RULES points to CEN 1.3.16. RAITUNG_PEPPOL_RULES points to the selected Peppol release.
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

// The same check with Factur-X 1.09.2 / ZUGFeRD 2.5. Both releases use the same BT-24, so the caller selects the
// release; without a selection the validator applies 1.10. The report names the release it applied.
var validation1092 = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 }).Validate(xml);
Console.WriteLine($"validation with Factur-X 1.09.2: {validation1092} ({string.Join(", ", validation1092.RuleSets)})");
foreach (var finding in validation1092.Findings.Where(f => f.Severity != IssueSeverity.Information))
{
    Console.WriteLine($"  {finding}");
}

// The same invoice as an XRechnung in UBL: the Leitweg-ID as buyer reference, BT-24 and BT-23 set by Prepare, the
// BR-DE data checked before writing, and two cash discounts (Skonto) in the payment terms.
ValueList<XRechnungCashDiscount> discounts = [new() { Days = 7, Percentage = 3m }, new() { Days = 14, Percentage = 2m, BaseAmount = 500m }];
var xrechnung = XRechnungInvoice.Prepare(invoice with
{
    BuyerReference = LeitwegId.Create("04011000", "12345"),
    PaymentTerms = XRechnungSkonto.Format(discounts, "Payable within 30 days."),
});
var xrechnungIssues = XRechnungInvoice.Check(xrechnung);
var ubl = UblWriter.ToBytes(xrechnung);
var ublPath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path) + "-xrechnung-ubl.xml");
File.WriteAllBytes(ublPath, ubl);
var ublRead = UblReader.Read(ubl);
var ublRoundTrip = ublRead == xrechnung && XRechnungSkonto.Parse(ublRead.PaymentTerms).Discounts == discounts;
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

var peppolOk = ValidatePeppol(invoice, path);

var hybridOk = true;
if (pdfPath is not null)
{
    var carrier = carrierPath is null ? BundledCarrier() : File.ReadAllBytes(carrierPath);
    var problems = HybridPdf.Check(carrier);
    foreach (var problem in problems)
    {
        Console.WriteLine($"  carrier: {problem.Kind}: {problem.Message}");
    }

    if (problems.Count > 0)
    {
        return 1;
    }

    // A fixed timestamp makes the output reproducible: the same carrier and invoice give the same bytes.
    var hybrid = HybridPdf.Create(carrier, xml, new HybridPdfOptions { Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero) });
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pdfPath))!);
    File.WriteAllBytes(pdfPath, hybrid);

    var extracted = HybridPdf.Extract(hybrid);
    hybridOk = extracted is not null && extracted.Xml.Span.SequenceEqual(xml) && extracted.ReadInvoice() == invoice;
    Console.WriteLine($"wrote {pdfPath} ({hybrid.Length} bytes, carrier {carrier.Length} bytes), extracted {extracted?.FileName}: {(hybridOk ? "equal" : "DIFFERENT")}");

    var hybridValidation = validator.ValidatePdf(hybrid);
    Console.WriteLine($"hybrid validation ({hybridValidation.AttachmentName}): {hybridValidation}");
    hybridOk &= hybridValidation.IsValid;

    // The bundled carrier draws no text, so the check reports NotCheckable (NoText); a carrier from a report engine
    // is compared field by field. The result does not decide the exit code.
    var consistency = HybridPdf.CheckConsistency(hybrid);
    Console.WriteLine($"consistency check: {consistency.Status}{(consistency.NotCheckableReason is { } reason ? $" ({reason})" : string.Empty)}, {consistency.Findings.Count} findings");
    foreach (var notice in consistency.Notices)
    {
        Console.WriteLine($"  {notice}");
    }
}

// A warning-free sample: findings of any severity but information fail the run.
var validationOk = validation.IsValid && validation.Findings.All(f => f.Severity == IssueSeverity.Information)
    && validation1092.IsValid && validation1092.Findings.All(f => f.Severity == IssueSeverity.Information);
return report.IsValid && totals.Count == 0 && roundTrip && validationOk && ublOk && peppolOk && hybridOk ? 0 : 1;

static bool ValidatePeppol(Invoice invoice, string path)
{
    var billing = invoice with
    {
        SpecificationIdentifier = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0",
        BusinessProcessType = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0",
        BuyerReference = "IT-42",
        // Fictitious Global Location Numbers for the seller and buyer electronic addresses (scheme 0088).
        Seller = invoice.Seller with { ElectronicAddress = new Identifier("0400000000015", "0088") },
        Buyer = invoice.Buyer with { ElectronicAddress = new Identifier("0400000000022", "0088") },
    };
    var xml = UblWriter.ToBytes(billing);
    var ublPath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path) + "-peppol-ubl.xml");
    File.WriteAllBytes(ublPath, xml);

    var rules = Environment.GetEnvironmentVariable("RAITUNG_PEPPOL_RULES");
    var release = Environment.GetEnvironmentVariable("RAITUNG_PEPPOL_RELEASE") switch
    {
        "3.0.22" => PeppolBillingRelease.V3022,
        null or "3.1.0" => PeppolBillingRelease.V310,
        var value => throw new ArgumentException($"Unsupported Peppol BIS Billing release '{value}'."),
    };
    var validator = new InvoiceValidator(new InvoiceValidatorOptions
    {
        Scenarios = ValidationScenarios.PeppolBilling,
        PeppolBillingRules = string.IsNullOrEmpty(rules) ? null : PeppolBillingRules.FromDirectory(rules, release),
    });
    var result = validator.Validate(xml);
    Console.WriteLine($"wrote {ublPath} ({xml.Length} bytes), Peppol Billing validation: {result}");
    foreach (var source in result.RuleSets)
    {
        Console.WriteLine($"  {source.Name} {source.Version} {source.State}");
    }

    foreach (var finding in result.Findings)
    {
        Console.WriteLine($"  {finding}");
    }

    return string.IsNullOrEmpty(rules)
        ? result.NotCheckableReason == NotCheckableReason.RulesNotSupplied
        : result.IsValid && result.Findings.All(f => f.Severity == IssueSeverity.Information);
}

// A blank one-page carrier, embedded as a resource (carrier.pdf, from Blattkern's test fixtures). Text needs an
// embedded font (PDF/A forbids relying on the standard 14 fonts), and this sample ships none; real carriers come from
// a report engine.
static byte[] BundledCarrier()
{
    using var stream = typeof(Program).Assembly.GetManifestResourceStream("carrier.pdf")!;
    using var buffer = new MemoryStream();
    stream.CopyTo(buffer);
    return buffer.ToArray();
}
