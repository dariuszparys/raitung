using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Tests;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

/// <summary>
/// Incoming Factur-X 1.10 / ZUGFeRD 2.6 (CII D25A-1) invoices by profile. Opening, XML recovery, model reading and
/// validation are checked separately, because a document can pass one step and fail the next. The fixtures in
/// <c>Fixtures/factur-x-1.10</c> are synthetic. Each <c>-with-delivery</c> file is also a valid Factur-X 1.09.2
/// document and is the baseline; the other files use something only 1.10 allows. The oracle corpus
/// <c>cii-facturx-1.10-receipt</c> records what Saxon and Mustang say about the same files.
/// </summary>
public sealed class FacturX110Tests
{
    private const string Minimum = "urn:factur-x.eu:1p0:minimum";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string En16931 = "urn:cen.eu:en16931:2017";
    private const string Extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    private static readonly InvoiceValidator Validator = new();
    private static readonly InvoiceValidator Validator110 = new(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V110 });

    /// <summary>The profile, baseline verdict and any model limitation for each incoming invoice.</summary>
    private static readonly Dictionary<string, Case> Expected = new(StringComparer.Ordinal)
    {
        ["minimum-with-delivery.xml"] = new(Minimum, "MINIMUM", ValidWith1092: true),
        ["minimum-without-delivery.xml"] = new(Minimum, "MINIMUM", ValidWith1092: false),
        ["basic-wl-with-delivery.xml"] = new(BasicWl, "BASIC-WL", ValidWith1092: true),
        ["basic-wl-without-delivery.xml"] = new(BasicWl, "BASIC-WL", ValidWith1092: false),
        ["basic-with-delivery.xml"] = new(Basic, "BASIC", ValidWith1092: true),
        ["basic-without-delivery.xml"] = new(Basic, "BASIC", ValidWith1092: false),
        ["en16931-with-delivery.xml"] = new(En16931, "EN16931", ValidWith1092: true),
        ["en16931-without-delivery.xml"] = new(En16931, "EN16931", ValidWith1092: false),
        ["extended-with-delivery.xml"] = new(Extended, "EXTENDED", ValidWith1092: true),
        ["extended-without-delivery.xml"] = new(Extended, "EXTENDED", ValidWith1092: false),
        ["extended-negative-price.xml"] = new(Extended, "EXTENDED", ValidWith1092: true),
        ["extended-price-variations.xml"] = new(Extended, "EXTENDED", ValidWith1092: false),
        ["extended-vat-inclusive.xml"] = new(Extended, "EXTENDED", ValidWith1092: false),
        ["extended-effective-net-price.xml"] = new(Extended, "EXTENDED", ValidWith1092: false),
        ["extended-group-line.xml"] = new(Extended, "EXTENDED", ValidWith1092: false)
        {
            ReadError = "SpecifiedLineTradeSettlement/ApplicableTradeTax (BG-30) is missing.",
        },
    };

    public static TheoryData<string> Files => new(Expected.Keys);

    [Fact]
    public void Every_fixture_has_an_expectation()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "factur-x-1.10"), "*.xml").Select(Path.GetFileName);

        Assert.Equal(Expected.Keys.Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_profile_is_detected_and_the_XML_is_recovered_byte_for_byte(string file)
    {
        var xml = Read(file);

        var detected = InvoiceReader.Detect(xml);
        Assert.Equal(InvoiceContainer.Xml, detected.Container);
        Assert.Equal(InvoiceXmlSyntax.Cii, detected.Syntax);
        Assert.Equal(Expected[file].Identifier, detected.SpecificationIdentifier);

        var standalone = InvoiceReader.Open(xml);
        Assert.Equal(InvoiceContainer.Xml, standalone.Container);
        Assert.Null(standalone.AttachmentName);

        var pdf = Hybrid(xml);
        Assert.Equal(InvoiceContainer.Pdf, InvoiceReader.Detect(pdf).Container);
        var hybrid = InvoiceReader.Open(pdf);
        Assert.Equal(InvoiceContainer.Pdf, hybrid.Container);
        Assert.Equal("factur-x.xml", hybrid.AttachmentName);

        foreach (var document in new[] { standalone, hybrid })
        {
            Assert.Equal(InvoiceXmlSyntax.Cii, document.Syntax);
            Assert.Equal(Expected[file].Identifier, document.SpecificationIdentifier);
            Assert.Equal(xml, document.Xml.ToArray());
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_model_is_read_and_a_failure_leaves_the_XML_available(string file)
    {
        var xml = Read(file);
        foreach (var document in new[] { InvoiceReader.Open(xml), InvoiceReader.Open(Hybrid(xml)) })
        {
            if (Expected[file].ReadError is { } message)
            {
                var exception = Assert.Throws<InvoiceReadException>(document.ReadInvoice);
                Assert.EndsWith(message, exception.Message, StringComparison.Ordinal);
                Assert.Equal(xml, document.Xml.ToArray());
            }
            else
            {
                Assert.Equal(CiiReader.Read(xml), document.ReadInvoice());
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_1_10_writer_keeps_every_supplied_value_in_a_readable_fixture(string file)
    {
        var xml = Read(file);
        var document = InvoiceReader.Open(xml);
        if (Expected[file].ReadError is { } message)
        {
            var exception = Assert.Throws<InvoiceReadException>(document.ReadInvoice);
            Assert.EndsWith(message, exception.Message, StringComparison.Ordinal);
            Assert.Equal(xml, document.Xml.ToArray());
            return;
        }

        var invoice = document.ReadInvoice();
        var output = CiiWriter.ToBytes(invoice, FacturXRelease.V110);
        var written = XmlCanonical.Lines(output).ToList();
        var lost = XmlCanonical.Lines(xml).Where(line => line.Contains(" = ", StringComparison.Ordinal) && !written.Remove(line));

        // MINIMUM supplies an empty delivery group required by 1.09.2. D25A-1 lets us omit it.
        const string empty = "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeDelivery = ";
        if (file == "minimum-with-delivery.xml")
        {
            Assert.Equal([empty], lost);
            Assert.Contains(empty, XmlCanonical.Lines(CiiWriter.ToBytes(invoice)));
        }
        else
        {
            Assert.Empty(lost);
        }

        Assert.Equal(invoice, CiiReader.Read(output));
        Assert.Equal(ValidationStatus.Valid, Validator110.Validate(output).Status);
    }

    [Fact]
    public void A_price_variation_does_not_replace_the_applied_price()
    {
        var line = Assert.Single(InvoiceReader.Open(Read("extended-price-variations.xml")).ReadInvoice().Lines);

        Assert.Equal(100.00m, line.Price.NetPrice);
        Assert.Equal(110.00m, line.Price.GrossPrice);
    }

    [Fact]
    public void A_negative_unit_price_is_read_as_supplied()
    {
        var invoice = InvoiceReader.Open(Read("extended-negative-price.xml")).ReadInvoice();

        Assert.Equal([110.00m, -100.00m], invoice.Lines.Select(line => line.Price.NetPrice));
        Assert.Equal([1100.00m, -100.00m], invoice.Lines.Select(line => line.NetAmount));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_bundled_1_09_2_rules_accept_the_baseline_and_reject_what_only_1_10_allows(string file)
    {
        var expected = Expected[file];

        var report = Validator.Validate(Read(file));

        // The schema of the previous release rejects the new structure before its rules run.
        var ruleSet = Assert.Single(report.RuleSets);
        Assert.Equal(new RuleSetResult($"Factur-X {expected.Profile}", "1.09.2", expected.ValidWith1092 ? RuleSetState.Completed : RuleSetState.Skipped), ruleSet);
        Assert.Equal(expected.ValidWith1092 ? ValidationStatus.Valid : ValidationStatus.Invalid, report.Status);
        Assert.Equal(expected.Identifier, report.SpecificationIdentifier);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_bundled_1_10_rules_accept_every_fixture_as_standalone_XML_and_from_a_hybrid(string file)
    {
        var expected = Expected[file];
        var xml = Read(file);

        foreach (var document in new[] { InvoiceReader.Open(xml), InvoiceReader.Open(Hybrid(xml)) })
        {
            var report = Validator110.Validate(document.Xml.ToArray());

            Assert.Equal(ValidationStatus.Valid, report.Status);
            Assert.Equal([new RuleSetResult($"Factur-X {expected.Profile}", "1.10.0", RuleSetState.Completed)], report.RuleSets);
            Assert.Empty(report.Findings);
            Assert.Equal(expected.Identifier, report.SpecificationIdentifier);
        }
    }

    private static byte[] Read(string file) => Fixtures.Read(Path.Combine("factur-x-1.10", file));

    private static byte[] Hybrid(byte[] xml) => HybridPdf.Create(Fixtures.Read("carrier.pdf"), xml);

    private sealed record Case(string Identifier, string Profile, bool ValidWith1092)
    {
        public string? ReadError { get; init; }
    }
}
