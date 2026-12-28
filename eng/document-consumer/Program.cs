using System.Globalization;
using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Documents;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.Validation;
using static ReaderCases;

var root = args[0];
var manifest = File.ReadAllLines(args[1]);
var rules = Path.Combine(root, ".tools/rules");
var defaultValidator = new InvoiceValidator(new InvoiceValidatorOptions
{
    CenRules = CenRules.FromDirectory(Path.Combine(rules, "cen-1.3.16")),
});
var peppol = Peppol("3.0.22", PeppolBillingRelease.V3022);
var peppol31 = Peppol("3.1.0", PeppolBillingRelease.V310);
var facturX110 = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V110 });
var facturX1092 = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });

await VerifyAsync(root, Path.GetDirectoryName(args[1])!, defaultValidator);
ConversionCases.VerifyExamples(root, defaultValidator);
CheckoutCases.Verify(root, defaultValidator);
var failed = false;
foreach (string relative in manifest)
{
    try
    {
        var validator = Path.GetFileName(Path.GetDirectoryName(relative)) switch
        {
            "peppol-billing" or "peppol-examples" => peppol,
            "peppol-examples-3.1.0" => peppol31,
            "cii-facturx-1.10" or "cii-facturx-1.10-pricing" or "factur-x-1.10" => facturX110,
            _ => defaultValidator,
        };
        var input = File.ReadAllBytes(Path.Combine(root, relative));
        bool pdf = relative.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        var selected = pdf ? HybridPdf.ExtractWithXmp(input).Invoice ?? throw new InvalidDataException("No invoice in PDF") : null;
        var xml = selected?.Xml.ToArray() ?? input.ToArray();
        var report = validator.Validate(xml);
        var explained = validator.ValidateWithExplanations(xml);
        Check(explained.Report == report && explained.Findings.Select(item => item.Finding).SequenceEqual(report.Findings),
            "Amount explanations changed a finding or the verdict");
        Check(report.Syntax.HasValue, "Unrecognized direct syntax");
        if (report.Scenario?.Name.StartsWith("Factur-X ", StringComparison.Ordinal) == true)
        {
            // The default is 1.10, and 1.09.2 applies when it is selected.
            Check(report.RuleSets.Single().Version == "1.10.0", "Factur-X release");
            Check(facturX1092.Validate(xml).RuleSets.Single().Version == "1.09.2", "Selected Factur-X release");
        }
        var expected = Read(() => report.Syntax == InvoiceSyntax.Cii ? CiiReader.Read(xml) : UblReader.Read(xml));
        if (Path.GetFileName(Path.GetDirectoryName(relative)) == "cii-facturx-1.10-pricing")
        {
            var pricing = expected.Invoice ?? throw new InvalidDataException("Pricing model unavailable");
            Check(report.Status == ValidationStatus.Valid, "Generated EXTENDED pricing validity");
            Check(CiiWriter.ToBytes(pricing, FacturXRelease.V110).AsSpan().SequenceEqual(xml), "Pricing round trip");
            Check(pricing.Lines.All(line => FacturXPricing.VerifyPrices(line).Count == 0), "Price consistency");
            if (pricing.Number is "FX-2" or "FX-3" or "FX-6")
            {
                Check(FacturXPricing.VerifyVatInclusive(pricing).Count == 0, "VAT-inclusive pricing");
            }
        }

        using var stream = new MemoryStream([0, .. input]) { Position = 1 };
        var detected = InvoiceReader.Detect(input);
        var opened = InvoiceReader.Open(input);
        Check(detected.Container == opened.Container && detected.Syntax == (pdf ? null : opened.Syntax)
            && detected.SpecificationIdentifier == (pdf ? null : opened.SpecificationIdentifier), "Detection");
        var exact = new InvoiceReaderOptions { MaximumInputBytes = input.Length, MaximumXmlBytes = xml.Length };
        var streamed = InvoiceReader.Open(stream, exact);
        Check(stream.CanRead && stream.Position == stream.Length, "Stream ownership or position");
        foreach (var document in new[] { opened, streamed })
        {
            Check(document.Container == (pdf ? InvoiceContainer.Pdf : InvoiceContainer.Xml), "Container");
            Check(document.AttachmentName == selected?.FileName, "Selected attachment name");
            Check(document.Syntax.ToString() == report.Syntax.ToString(), "XML syntax");
            Check(document.SpecificationIdentifier == report.SpecificationIdentifier, "BT-24");
            Check(document.Xml.Span.SequenceEqual(xml), "Original XML after opening");
            Check(Read(document.ReadInvoice) == expected, "Model or reader diagnostics");
            if (expected.Invoice is { } invoice)
            {
                var references = document.SupportingDocuments;
                Check(references.Count == invoice.SupportingDocuments.Count, "BG-24 count");
                for (int i = 0; i < references.Count; i++)
                {
                    var item = references[i];
                    var model = invoice.SupportingDocuments[i];
                    Check(item.Reference == model.Reference && item.Description == model.Description
                        && item.ExternalLocation == model.ExternalLocation, $"BG-24[{i}] reference, description or URI");
                    Check(item.HasAttachment == (model.Attachment is not null) && item.MimeCode == model.Attachment?.MimeCode
                        && item.FileName == model.Attachment?.FileName, $"BG-24[{i}] attachment metadata");
                    Check(item.ReadAttachment() == model.Attachment, $"BG-24[{i}] decoded file");
                }
            }

            Check(document.Xml.Span.SequenceEqual(xml), "Original XML after reading");
            Check(validator.Validate(document.Xml.ToArray()) == report, "Validation verdict or findings");
        }

        ConversionCases.Verify(opened, streamed, xml, expected.Invoice);
        if (selected is not null)
        {
            var validation = validator.ValidatePdfWithXmp(input);
            var consistency = HybridPdf.CheckConsistencyWithXmp(input);
            Check(validation.Report == (report with { AttachmentName = selected.FileName }), "Embedded XML validation");
            Check(validation.AttachmentName == selected.FileName && consistency.AttachmentName == selected.FileName,
                "Attachment selection across PDF checks");
        }

        // Only fixture identifiers and outcomes cross the process boundary.
        var supporting = expected.Invoice?.SupportingDocuments ?? [];
        var files = supporting.Count(r => r.Attachment is not null);
        var links = supporting.Count(r => r.ExternalLocation is not null);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{relative}\t{opened.Container}\t{opened.Syntax}\t{expected.Invoice?.TypeCode ?? "rejected"}\t{report.Status}" +
            $"\t{supporting.Count}\t{files}\t{links}"));
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"{relative}: {exception}");
        failed = true;
    }
}

return failed ? 1 : 0;

InvoiceValidator Peppol(string version, PeppolBillingRelease release) => new(new InvoiceValidatorOptions
{
    Scenarios = ValidationScenarios.PeppolBilling,
    PeppolBillingRules = PeppolBillingRules.FromDirectory(Path.Combine(rules, $"peppol-{version}"), release),
});

static (Invoice? Invoice, ValueList<ValidationIssue> Issues) Read(Func<Invoice> read)
{
    try
    {
        return (read(), []);
    }
    catch (InvoiceReadException exception)
    {
        return (null, exception.Issues);
    }
}
