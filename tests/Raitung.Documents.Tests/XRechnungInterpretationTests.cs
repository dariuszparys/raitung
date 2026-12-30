using System.Text;
using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;

namespace Raitung.Documents.Tests;

/// <summary>
/// Where the XRechnung 3.0.2 specification and the KoSIT rules differ, as docs/validation.md explains it. The official
/// examples are used as published.
/// </summary>
public sealed class XRechnungInterpretationTests
{
    private const string EmptyElement = "PEPPOL-EN16931-R008";
    private static readonly XNamespace s_cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace s_cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    [Theory]
    [InlineData("04.03a-INVOICE_ubl.xml", 56, 10, 9)]
    [InlineData("04.04a-INVOICE_ubl.xml", 9, 0, 1)]
    public void Published_sub_lines_without_a_quantity_or_price_are_valid_and_readable(
        string file, int subLines, int withoutQuantity, int withoutPrice)
    {
        var xml = Official("ubl-xr-testsuite", file);

        var elements = XDocument.Load(new MemoryStream(xml)).Descendants(s_cac + "SubInvoiceLine").ToList();
        Assert.Equal(subLines, elements.Count);
        Assert.Equal(withoutQuantity, elements.Count(x => x.Element(s_cbc + "InvoicedQuantity") is null));
        Assert.Equal(withoutPrice, elements.Count(x => x.Element(s_cac + "Price") is null));

        Assert.Equal(ValidationStatus.Valid, Validator().Validate(xml).Status);
        var read = Flatten(UblReader.Read(xml).Lines.SelectMany(line => line.SubLines)).ToList();
        Assert.Equal(withoutQuantity, read.Count(x => x.Quantity is null));
        Assert.Equal(withoutPrice, read.Count(x => x.Price is null));
    }

    [Fact]
    public void A_sub_line_without_an_item_name_validates_but_cannot_be_read()
    {
        var document = XDocument.Load(new MemoryStream(Official("ubl-xr-testsuite", "04.04a-INVOICE_ubl.xml")));
        document.Descendants(s_cac + "SubInvoiceLine").First().Element(s_cac + "Item")!.Element(s_cbc + "Name")!.Remove();
        var xml = Encoding.UTF8.GetBytes(document.ToString());

        var report = Validator().Validate(xml);
        Assert.True(report.Status == ValidationStatus.Valid, string.Join("\n", report.Findings));
        Assert.Contains("Name", Assert.Throws<InvoiceReadException>(() => UblReader.Read(xml)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_equivalent_prefix_changes_the_verdict_on_the_empty_delivery_group()
    {
        var original = Official("cii-xr-testsuite", "01.01a-INVOICE_uncefact.xml");
        var text = Encoding.UTF8.GetString(original);
        Assert.Contains("<ram:ApplicableHeaderTradeDelivery/>", text, StringComparison.Ordinal);
        var renamed = Encoding.UTF8.GetBytes(text.Replace("xmlns:ram=", "xmlns:agg=", StringComparison.Ordinal)
            .Replace("<ram:", "<agg:", StringComparison.Ordinal).Replace("</ram:", "</agg:", StringComparison.Ordinal));
        Assert.Equal(CiiReader.Read(original), CiiReader.Read(renamed));
        var validator = Validator();

        Assert.Equal(ValidationStatus.Valid, validator.Validate(original).Status);

        var report = validator.Validate(renamed);
        Assert.Equal(ValidationStatus.Invalid, report.Status);
        Assert.Equal(EmptyElement, Assert.Single(report.Errors).RuleId);

        Assert.Equal(ValidationStatus.Valid, validator.Validate(CiiWriter.ToBytes(CiiReader.Read(renamed))).Status);
    }

    private static InvoiceValidator Validator()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        return new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen });
    }

    private static byte[] Official(string corpus, string file)
    {
        var directory = TestInputs.CorpusDirectory(corpus);
        Assert.SkipWhen(directory is null, $"The corpus {corpus} is missing; run just fetch-test-inputs.");
        return File.ReadAllBytes(Path.Combine(directory, file));
    }

    private static IEnumerable<SubInvoiceLine> Flatten(IEnumerable<SubInvoiceLine> lines) =>
        lines.SelectMany(line => Flatten(line.SubLines).Prepend(line));
}
