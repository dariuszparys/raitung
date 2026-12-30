using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Documents;
using Raitung.Pdf;
using Raitung.Pdf.Rendering;
using Raitung.Pdf.Rendering.Tests;
using Raitung.Validation;
using static Raitung.Pdf.AttachmentRelationship;

const string en = "urn:cen.eu:en16931:2017";
var profiles = new Dictionary<string, Profile>
{
    ["minimum"] = new("urn:factur-x.eu:1p0:minimum", "MINIMUM", Data),
    ["basic-wl"] = new("urn:factur-x.eu:1p0:basicwl", "BASIC WL", Data),
    ["basic"] = new(en + "#compliant#urn:factur-x.eu:1p0:basic", "BASIC", Alternative),
    ["en16931"] = new(en, "EN 16931", Alternative),
    ["extended"] = new(en + "#conformant#urn:factur-x.eu:1p0:extended", "EXTENDED", Alternative),
};
var current = new InvoiceValidator();
var previous = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 });
var options = new HybridPdfOptions { Timestamp = Carrier.Stamp };
string input = args[0], output = args[1];

foreach (var (name, profile) in profiles)
{
    var carrier = Supply(name);
    var xml = Read(name + ".xml");
    var pdf = Embed(name, profile, carrier, xml);
    Validate(current, pdf, xml, profile);
    Validate(previous, pdf, xml, profile, schemaError: true);

    // The existing model overload writes 1.09.2. Use the paired delivery fixtures.
    var controlName = name + "-1092";
    var invoice = CiiReader.Read(Read(controlName + ".xml"));
    var controlPage = Supply(controlName);
    var legacy = CiiWriter.ToBytes(invoice);
    Check(legacy.SequenceEqual(CiiWriter.ToBytes(invoice, FacturXRelease.V1092)), "default writer");
    var control = Embed(controlName, profile, controlPage, legacy);
    Check(control.SequenceEqual(HybridPdf.Create(controlPage, invoice, options)), "default embedding");
    Validate(previous, control, legacy, profile);
    Validate(current, control, legacy, profile);
    if (name == "basic")
    {
        // D22B requires the group even without dates. Preserve the warning about the empty element.
        var empty = CiiWriter.ToBytes(CiiReader.Read(xml));
        var report = previous.ValidatePdf(HybridPdf.Create(carrier, empty, options));
        Check(report == (previous.Validate(empty) with { AttachmentName = Profile.FileName }) && report.IsValid &&
            report.Findings is [{ RuleId: "PEPPOL-EN16931-R008", Severity: IssueSeverity.Warning }], "empty delivery");
    }
    if (name == "en16931")
    {
        NegativeControls(carrier, xml, profile);
    }
}

foreach (var name in new[] { "price-decrease", "price-adjustments", "price-rounding" })
{
    var carrier = Supply(name);
    var original = Read(name + ".xml");
    var invoice = CiiReader.Read(original);
    var line = invoice.Lines.Single();
    Check(FacturXPricing.VerifyPrices(line).Count == 0, name + " price");
    if (name != "price-decrease")
    {
        Check(FacturXPricing.VerifyVatInclusive(invoice).Count == 0, name + " VAT");
        Check(FacturXPricing.CalculateLineAmountIncludingVat(line) == (name == "price-adjustments" ? 585.48m : 9.99m),
            name + " VAT-inclusive amount");
    }
    else
    {
        Check(line.Price.NetPrice == -100m && line.NetAmount == -500m, "negative applied price");
    }

    var xml = CiiWriter.ToBytes(invoice, FacturXRelease.V110);
    Check(xml.SequenceEqual(original), name + " round trip");
    Reject<InvalidOperationException>(() => HybridPdf.Create(carrier, invoice, options), "FacturXRelease.V110");
    var pdf = Embed(name, profiles["extended"], carrier, xml);
    Validate(current, pdf, xml, profiles["extended"]);
    Validate(previous, pdf, xml, profiles["extended"], schemaError: true);
}

var duplicate = Read("duplicate.xml");
var invalid = Embed("duplicate", profiles["extended"], Supply("duplicate"), duplicate);
Validate(current, invalid, duplicate, profiles["extended"], duplicatePrice: true);
Validate(previous, invalid, duplicate, profiles["extended"], schemaError: true);
CheckSelection(duplicate, Read("price-adjustments.xml"));

var german = RendererFixtures.GermanInvoice();
Render("rendered-invoice-de", german, InvoicePdfLanguage.German, "380");
Render("rendered-credit-note-en-short", RendererFixtures.ShortEnglishCreditNote(), InvoicePdfLanguage.English, "381");
Reject<InvoicePdfRenderException>(() => InvoicePdfRenderer.Render(german with
{
    SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
}), "EN 16931");
Reject<InvoicePdfRenderException>(() => InvoicePdfRenderer.Render(german with { TypeCode = "384" }), "380 and 381");

byte[] Read(string name) => File.ReadAllBytes(Path.Combine(input, name));

byte[] Supply(string name)
{
    var carrier = Carrier.Create(input, name);
    Check(HybridPdf.Check(carrier).Count == 0, name + " preflight");
    File.WriteAllBytes(Path.Combine(output, name + ".carrier.pdf"), carrier);
    return carrier;
}

void Render(string name, Invoice invoice, InvoicePdfLanguage language, string type)
{
    var renderOptions = new InvoicePdfRenderOptions { Language = language, Timestamp = Carrier.Stamp };
    var pdf = InvoicePdfRenderer.Render(invoice, renderOptions);
    Check(pdf.SequenceEqual(InvoicePdfRenderer.Render(invoice, renderOptions)), name + " determinism");
    var xml = CiiWriter.ToBytes(invoice);
    Check(CiiReader.Read(xml).TypeCode == type, name + " BT-3");
    Inspect(name, profiles["en16931"], pdf, xml);
    Validate(previous, pdf, xml, profiles["en16931"]);
    Validate(current, pdf, xml, profiles["en16931"]);
}

byte[] Embed(string name, Profile profile, byte[] carrier, byte[] xml)
{
    var pdf = HybridPdf.Create(carrier, xml, options);
    var report = HybridPdf.CreateWithReport(carrier, xml, options);
    Check(pdf.AsSpan().StartsWith(carrier) && report.AppliedRepairs.Count == 0 && report.Pdf.SequenceEqual(pdf),
        name + " incremental update");
    using var destination = new MemoryStream();
    using var source = new MemoryStream(carrier, writable: false);
    using var payload = new MemoryStream(xml, writable: false);
    HybridPdf.Create(source, payload, destination, options);
    Check(destination.ToArray().SequenceEqual(pdf), name + " stream determinism");
    Inspect(name, profile, pdf, xml);
    return pdf;
}

void Inspect(string name, Profile profile, byte[] pdf, byte[] xml)
{
    Console.WriteLine(name);
    profile.CheckCatalog(pdf, xml, name is "en16931" or "en16931-1092");
    var selected = HybridPdf.ExtractWithXmp(pdf);
    Check(selected.CompetingFileNames.Count == 0, name + " ambiguous");
    foreach (var embedded in new[] { HybridPdf.Extract(pdf), selected.Invoice })
    {
        Check(embedded is { FileName: Profile.FileName, IsAssociatedFile: true } &&
            embedded.Relationship == profile.Relationship && embedded.Xml.Span.SequenceEqual(xml), name + " extraction");
    }
    var document = InvoiceReader.Open(pdf);
    Check(document is { AttachmentName: Profile.FileName, Syntax: InvoiceXmlSyntax.Cii } &&
        document.SpecificationIdentifier == profile.Id && document.Xml.Span.SequenceEqual(xml), name + " reader");
    if (name == "duplicate")
    {
        Reject<InvoiceReadException>(() => document.ReadInvoice(), "applied price for BT-146");
        Check(HybridPdf.CheckConsistency(pdf).NotCheckableReason == PdfConsistencyNotCheckableReason.InvoiceNotReadable,
            "ambiguous applied net price");
    }
    else
    {
        Check(document.ReadInvoice() == CiiReader.Read(xml), name + " model");
        var visible = HybridPdf.CheckConsistencyWithXmp(pdf);
        Check(visible.AttachmentName == Profile.FileName && visible.CompetingFileNames.Count == 0 &&
            visible.Report == HybridPdf.CheckConsistency(pdf) && visible.Report.IsConsistent &&
            visible.Report.Findings.Count == 0, name + " visible fields " + string.Join(", ", visible.Report.Findings));
    }
    File.WriteAllBytes(Path.Combine(output, name + ".xml"), xml);
    File.WriteAllBytes(Path.Combine(output, name + ".pdf"), pdf);
}

void Validate(InvoiceValidator validator, byte[] pdf, byte[] xml, Profile profile,
    bool schemaError = false, bool duplicatePrice = false)
{
    var direct = validator.Validate(xml);
    var selected = validator.ValidatePdfWithXmp(pdf);
    Check(direct.AttachmentName is null && selected.AttachmentName == Profile.FileName &&
        selected.CompetingFileNames.Count == 0 && selected.Report == (direct with { AttachmentName = Profile.FileName }) &&
        validator.ValidatePdf(pdf) == selected.Report, "direct and hybrid reports");
    var rules = direct.RuleSets.Single();
    var rulesProfile = profile.Level switch { "BASIC WL" => "BASIC-WL", "EN 16931" => "EN16931", _ => profile.Level };
    Check(direct.SpecificationIdentifier == profile.Id && direct.Scenario?.Name == "Factur-X " + profile.Level &&
        rules.Name == "Factur-X " + rulesProfile &&
        rules.Version == (validator == current ? "1.10.0" : "1.09.2") &&
        rules.State == (schemaError ? RuleSetState.Skipped : RuleSetState.Completed), rules.ToString());
    bool expected = (schemaError, duplicatePrice) switch
    {
        (true, _) => direct.Status == ValidationStatus.Invalid && direct.Errors.Count > 0 &&
            direct.Findings.All(f => f.Kind == IssueKind.Format && f.Outcome == FindingOutcome.Failed),
        (_, true) => direct.Status == ValidationStatus.Invalid && direct.Findings is
            [{ RuleId: "BR-FXEXT-14", Severity: IssueSeverity.Error, Outcome: FindingOutcome.Failed }],
        _ => direct.IsValid && direct.Findings.Count == 0,
    };
    Check(expected, $"{direct} {string.Join(", ", direct.Findings)}");
}

void NegativeControls(byte[] carrier, byte[] xml, Profile profile)
{
    // A valid XML report alone cannot detect an incorrect level, association or page.
    foreach (var (settings, field) in new[]
    {
        (options with { Profile = InvoiceProfiles.En16931 with { FacturXConformanceLevel = "EXTENDED" } }, "ConformanceLevel"),
        (options with { Relationship = Data }, "AFRelationship"),
        (options with { Profile = InvoiceProfiles.En16931 with { FacturXVersion = "1.1" } }, "Version"),
    })
    {
        var mismatch = HybridPdf.Create(carrier, xml, settings);
        Validate(current, mismatch, xml, profile);
        Reject<InvalidDataException>(() => profile.CheckCatalog(mismatch, xml, activity: true), field);
    }
    Reject<ArgumentException>(() => HybridPdf.Create(carrier, xml, options with { Profile = InvoiceProfiles.Extended }), "contradicts");
    var missing = HybridPdf.Create(carrier, xml, options with { FileName = "statement.xml" });
    Check(HybridPdf.ExtractWithXmp(missing).Invoice is null &&
        current.ValidatePdf(missing).FormatFindings is [{ Severity: IssueSeverity.Error }], "unknown attachment name");

    // Keep the PDF offsets and file specification intact. A unique candidate can still be read.
    var changed = HybridPdf.Create(carrier, xml, options);
    var offset = changed.AsSpan().LastIndexOf("factur-x.xml</fx:DocumentFileName>"u8);
    Check(offset >= 0, "missing XMP filename");
    "misnamed.xml"u8.CopyTo(changed.AsSpan(offset));
    Validate(current, changed, xml, profile);
    Reject<InvalidDataException>(() => profile.CheckCatalog(changed, xml, activity: true), "DocumentFileName");

    var page = HybridPdf.Create(Carrier.Create(input, "en16931", omitNumber: true), xml, options);
    Validate(current, page, xml, profile);
    Check(HybridPdf.CheckConsistency(page).Findings is [{ Id: "PDF-BT-1-NOTFOUND" }], "missing visible number");
}

void CheckSelection(byte[] first, byte[] second)
{
    const string other = "ZUGFeRD-invoice.xml";
    var pdf = Read("declared.pdf");
    Check(!first.AsSpan().SequenceEqual(second) && HybridPdf.Extract(pdf)!.Xml.Span.SequenceEqual(second) &&
        current.ValidatePdf(pdf) == (current.Validate(second) with { AttachmentName = other }), "declared selection by default");
    var selection = HybridPdf.ExtractWithXmp(pdf);
    var document = InvoiceReader.Open(pdf);
    var selected = current.ValidatePdfWithXmp(pdf);
    Check(selection.Invoice?.FileName == other && selection.Invoice.Xml.Span.SequenceEqual(second) &&
        selection.CompetingFileNames.Count == 0 && document.AttachmentName == other && document.Xml.Span.SequenceEqual(second) &&
        selected.AttachmentName == other && selected.CompetingFileNames.Count == 0 &&
        selected.Report == (current.Validate(second) with { AttachmentName = other }), "declared selection");

    var ambiguous = Read("ambiguous.pdf");
    var result = HybridPdf.ExtractWithXmp(ambiguous);
    var check = current.ValidatePdfWithXmp(ambiguous);
    Check(result.Invoice is null && result.CompetingFileNames is [Profile.FileName, other] &&
        check.AttachmentName is null && check.CompetingFileNames == result.CompetingFileNames &&
        check.Report.Status == ValidationStatus.Invalid && check.Report.FormatFindings.Count == 1, "ambiguity");
    try
    {
        InvoiceReader.Open(ambiguous);
        throw new InvalidDataException("Expected an ambiguous document");
    }
    catch (InvoiceDocumentException e) when (e.Error == InvoiceDocumentError.AmbiguousInvoice &&
        e.CompetingFileNames == result.CompetingFileNames) { }
}

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidDataException(message);
    }
}

static void Reject<T>(Action action, string reason) where T : Exception
{
    try
    {
        action();
    }
    catch (T e) when (e.Message.Contains(reason, StringComparison.Ordinal))
    {
        return;
    }
    throw new InvalidDataException("Expected rejection for " + reason);
}
