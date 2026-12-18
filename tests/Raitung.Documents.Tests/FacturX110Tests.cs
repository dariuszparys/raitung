using System.Xml;
using System.Xml.Schema;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Schematron;
using Raitung.Tests;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

/// <summary>
/// Incoming Factur-X 1.10 / ZUGFeRD 2.6 (CII D25A-1) invoices by profile. Opening, XML recovery, model reading and
/// validation are checked separately, because a document can pass one step and fail the next. The fixtures in
/// <c>Fixtures/factur-x-1.10</c> are synthetic. Each <c>-with-delivery</c> file is also a valid Factur-X 1.09.2
/// document and is the baseline; the other files use something only 1.10 allows.
/// </summary>
public sealed class FacturX110Tests
{
    private const string Minimum = "urn:factur-x.eu:1p0:minimum";
    private const string BasicWl = "urn:factur-x.eu:1p0:basicwl";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string En16931 = "urn:cen.eu:en16931:2017";
    private const string Extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private const string Agreement = "/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem/SpecifiedLineTradeAgreement";

    private static readonly InvoiceValidator Validator = new();
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    /// <summary>What each fixture gives today. <c>Lost</c> lists the elements that reading and writing the model does not keep.</summary>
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
        ["extended-price-variations.xml"] = new(Extended, "EXTENDED", ValidWith1092: false)
        {
            Lost =
            [
                $"{Agreement}/GrossPriceProductTradePrice/TypeCode = AAL",
                $"{Agreement}/GrossPriceProductTradePrice/ChargeAmount = 120.00",
                $"{Agreement}/NetPriceProductTradePrice/TypeCode = AAK",
                $"{Agreement}/NetPriceProductTradePrice/ChargeAmount = 95.00",
            ],
        },
        ["extended-vat-inclusive.xml"] = new(Extended, "EXTENDED", ValidWith1092: false)
        {
            Lost =
            [
                $"{Agreement}/NetPriceProductTradePrice/IncludedTradeTax/TypeCode = VAT",
                $"{Agreement}/NetPriceProductTradePrice/IncludedTradeTax/CategoryCode = S",
                $"{Agreement}/NetPriceProductTradePrice/IncludedTradeTax/RateApplicablePercent = 19",
                $"{Agreement}/NetPriceProductTradePrice/IncludedTradeTax/GrandTotalAmount = 119.00",
                "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/ApplicableTradeTax/GrandTotalAmount = 1190.00",
            ],
        },
        ["extended-effective-net-price.xml"] = new(Extended, "EXTENDED", ValidWith1092: false)
        {
            Lost = [$"{Agreement}/EffectiveNetProductTradePrice/ChargeAmount = 98.00"],
        },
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
    public void Reading_and_writing_the_model_loses_only_the_recorded_elements(string file)
    {
        var expected = Expected[file];
        Assert.SkipWhen(expected.ReadError is not null, "The model cannot be read.");
        var xml = Read(file);

        var written = XmlCanonical.Lines(CiiWriter.ToBytes(InvoiceReader.Open(xml).ReadInvoice())).ToList();
        var lost = XmlCanonical.Lines(xml).Where(line => line.Contains(" = ", StringComparison.Ordinal) && !written.Remove(line));

        Assert.Equal(expected.Lost, lost);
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
    public void Every_fixture_is_valid_against_the_pinned_1_10_schema_and_rules(string file)
    {
        var release = Path.Combine(RepositoryRoot, ".tools", "rules", "factur-x-1.10");
        Assert.SkipUnless(Directory.Exists(release), "Run just fetch-test-inputs for the Factur-X 1.10 schemas and rules.");
        var profile = Expected[file].Profile;
        var xml = Read(file);

        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(release, "schema", profile, $"Factur-X_{profile.Replace("-", string.Empty, StringComparison.Ordinal)}.xsd"));
        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
        settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);
        using (var stream = new MemoryStream(xml))
        using (var reader = XmlReader.Create(stream, settings))
        {
            while (reader.Read())
            {
            }
        }

        Assert.Empty(errors);

        var result = SchematronSchema.Load(Path.Combine(release, "schematron", $"FACTUR-X_{profile}.sch")).Validate(XdmDocument.Load(xml));
        Assert.True(result.FiredRules > 0);
        Assert.Empty(result.Findings.Where(finding => finding.Outcome == SchematronOutcome.Error).Select(finding => finding.Message));
    }

    private static byte[] Read(string file) => Fixtures.Read(Path.Combine("factur-x-1.10", file));

    private static byte[] Hybrid(byte[] xml) => HybridPdf.Create(Fixtures.Read("carrier.pdf"), xml);

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Raitung.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Raitung.slnx) was not found.");
    }

    private sealed record Case(string Identifier, string Profile, bool ValidWith1092)
    {
        public string[] Lost { get; init; } = [];

        public string? ReadError { get; init; }
    }
}
