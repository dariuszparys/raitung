using System.Text;
using Raitung.Validation.Internal;
using Raitung.XRechnung;

namespace Raitung.Validation.Tests;

/// <summary>The additional checks on the file names and the XML content of XRechnung attachments (BR-DE-22, BR-DEX-01).</summary>
public sealed class AttachmentCheckTests
{
    private const string Case = AdditionalChecks.AttachmentNameCase;
    private const string Malformed = AdditionalChecks.AttachmentXmlMalformed;
    private const string Nested = AdditionalChecks.AttachmentXmlNested;
    private const string WellFormed = AdditionalChecks.AttachmentXmlWellFormed;
    private const string NotChecked = AdditionalChecks.AttachmentXmlNotChecked;

    private static readonly InvoiceValidator KoSit = new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    [Theory]
    [InlineData(new[] { "bill.pdf", "bill.pdf" }, new[] { "BR-DE-22" })]
    [InlineData(new[] { "bill.pdf", "BILL.PDF" }, new[] { Case })]
    [InlineData(new[] { "bill.pdf", "plan.pdf" }, new string[0])]
    [InlineData(new[] { "bill.pdf", "BILL.PDF", "bill.pdf", "Bill.pdf" }, new[] { "BR-DE-22", Case, Case })]
    public void Names_are_compared_with_and_without_case(string[] names, string[] expected)
    {
        foreach (var report in Both(false, [.. names.Select(name => (name, "application/pdf", "x"u8.ToArray()))]))
        {
            Assert.Empty(report.FormatFindings);
            Assert.Equal(expected, Findings(report));
            Assert.All(report.Findings.Where(f => f.RuleId == Case), f => Assert.Equal(IssueSeverity.Warning, f.Severity));
            if (TestInputs.Cen is not null)
            {
                Assert.Equal(!expected.Contains("BR-DE-22"), report.IsValid);
            }
        }
    }

    [Theory]
    [InlineData("<data><value>1 &lt; 2</value></data>", WellFormed)]
    [InlineData("<data><![CDATA[< no document]]></data>", WellFormed)]
    [InlineData("plain text", Malformed)]
    [InlineData("<data><value></data>", Malformed)]
    [InlineData("<data/><data/>", Malformed)]
    [InlineData("<data><![CDATA[<?xml version=\"1.0\" encoding=\"UTF-16\"?><inner/>]]></data>", Nested)]
    [InlineData("<data><![CDATA[ <inner><a/></inner> ]]></data>", Nested)]
    [InlineData("<data>&lt;inner/&gt;</data>", Nested)]
    [InlineData("<data><![CDATA[<inner]]><!-- split --><![CDATA[/>]]></data>", Nested)]
    [InlineData("<data><![CDATA[<!DOCTYPE inner><inner/>]]></data>", Nested)]
    [InlineData("<data><![CDATA[<inner/>]]>", Malformed)]
    [InlineData("<data><![CDATA[<inner]]> <![CDATA[a=\"1\"/>]]></data>", Nested)]
    [InlineData("<data><a><![CDATA[<!DOCTYPE i [<!ENTITY e \"x\">]><i>&e;</i>]]></a></data>", NotChecked)]
    [InlineData("<data><a><![CDATA[<!DOCTYPE i [<!ENTITY e \"x\">]><i>&e;</i>]]></a><b>&lt;inner/&gt;</b></data>", Nested)]
    [InlineData("<data><![CDATA[<?xml version=\"1.1\"?><inner/>]]></data>", NotChecked)]
    [InlineData("<?xml version=\"1.1\" encoding=\"UTF-8\"?><data/>", NotChecked)]
    [InlineData("<x:data/>", Malformed)]
    [InlineData("<!DOCTYPE data [<!ENTITY e \"boom\">]><data>&e;</data>", NotChecked)]
    [InlineData("<!DOCTYPE data SYSTEM \"https://example.org/data.dtd\"><data/>", NotChecked)]
    [InlineData("<?xml version=\"1.0\" encoding=\"x-unknown\"?><data/>", NotChecked)]
    public void The_extension_says_what_an_XML_attachment_holds(string content, string expected)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        foreach (var report in Both(true, ("data.xml", "application/xml", bytes)))
        {
            Assert.Empty(report.FormatFindings);
            Assert.Equal([expected], Findings(report));
            var finding = Assert.Single(report.Findings, f => f.RuleId == expected);
            Assert.Equal(expected is Malformed or Nested ? IssueSeverity.Warning : IssueSeverity.Information, finding.Severity);
            Assert.Contains("BinaryObject", finding.Location, StringComparison.Ordinal);
            if (TestInputs.Cen is not null)
            {
                Assert.True(report.IsValid, InvoiceValidatorTests.Describe(report));
            }
        }
    }

    [Fact]
    public void Findings_do_not_disclose_the_content()
    {
        foreach (var report in Both(true, ("a.xml", "application/xml", "secret-4711"u8.ToArray()), ("A.xml", "application/xml", "<secret-4711>"u8.ToArray())))
        {
            var own = report.Findings.Where(f => f.Source == AdditionalChecks.Source).ToList();
            Assert.Equal(3, own.Count);
            Assert.All(own, f => Assert.DoesNotContain("4711", f.ToString() + f.Location, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Only_the_extension_and_only_XML_attachments_are_read()
    {
        // The CIUS doesn't allow the MIME code at all, so the CEN rules reject it and the content doesn't matter.
        Assert.All(Both(false, ("data.xml", "application/xml", "plain"u8.ToArray())), report => Assert.Empty(Findings(report)));
        Assert.All(Both(true, ("data.csv", "text/csv", "plain"u8.ToArray())), report => Assert.Empty(Findings(report)));
        Assert.All(Both(true, ("data.xml", "text/xml", "plain"u8.ToArray())), report => Assert.Equal(["BR-DEX-01"], Findings(report)));
    }

    [Fact]
    public void UTF_16_and_broken_bytes_are_told_apart()
    {
        const string text = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><data>ü</data>";
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)];
        byte[] broken = [.. "<data>"u8, 0xFF, .. "</data>"u8];

        Assert.Equal(AttachedXmlState.WellFormed, Inspect(utf16));
        Assert.Equal(AttachedXmlState.Malformed, Inspect(broken));
        Assert.Equal(AttachedXmlState.Malformed, Inspect([]));
    }

    [Fact]
    public void A_large_attachment_is_not_read()
    {
        var content = new byte[AttachedXml.MaxBytes + 3];
        content.AsSpan().Fill((byte)' ');
        "<data/>"u8.CopyTo(content);

        Assert.Equal(AttachedXmlState.NotChecked, Inspect(content));
        var wrapped = Convert.ToBase64String(content.AsSpan(0, AttachedXml.MaxBytes), Base64FormattingOptions.InsertLineBreaks);
        Assert.Equal(AttachedXmlState.WellFormed, new AttachedXml().Inspect(wrapped));
    }

    [Fact]
    public void Texts_that_only_look_like_documents_are_limited_per_invoice()
    {
        static string Encode(int texts) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"<d>{string.Concat(Enumerable.Repeat("<a>&lt;x></a>", texts))}</d>"));

        var reader = new AttachedXml();
        Assert.Equal(AttachedXmlState.WellFormed, reader.Inspect(Encode(AttachedXml.MaxFailures)));
        Assert.Equal(AttachedXmlState.NotChecked, reader.Inspect(Encode(1)));
        Assert.Equal(AttachedXmlState.NotChecked, new AttachedXml().Inspect(Encode(1_000_000)));
    }

    [Fact]
    public void Malformed_attachments_are_limited_per_invoice()
    {
        var reader = new AttachedXml();
        for (var i = 0; i < AttachedXml.MaxFailures; i++)
        {
            Assert.Equal(AttachedXmlState.Malformed, reader.Inspect("eA=="));
        }

        Assert.Equal(AttachedXmlState.NotChecked, reader.Inspect("eA=="));
    }

    [Fact]
    public void Deep_levels_are_read()
    {
        var levels = string.Concat(Enumerable.Repeat("<a>", 100_000)) + string.Concat(Enumerable.Repeat("</a>", 100_000));

        Assert.Equal(AttachedXmlState.WellFormed, Inspect(Encoding.UTF8.GetBytes(levels)));
    }

    private static AttachedXmlState Inspect(ReadOnlySpan<byte> content) => new AttachedXml().Inspect(Convert.ToBase64String(content));

    private static List<string?> Findings(InvoiceValidationReport report) =>
        report.Findings.Where(f => f.RuleId is "BR-DE-22" or "BR-DEX-01" || f.Source == AdditionalChecks.Source).Select(f => f.RuleId).ToList();

    private static IEnumerable<InvoiceValidationReport> Both(bool extension, params (string Name, string Mime, byte[] Content)[] attachments)
    {
        var ubl = string.Concat(attachments.Select((a, i) =>
            $"<cac:AdditionalDocumentReference><cbc:ID>{i}</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject mimeCode=\"{a.Mime}\" filename=\"{a.Name}\">{Convert.ToBase64String(a.Content)}</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference>"));
        var cii = string.Concat(attachments.Select((a, i) =>
            $"<ram:AdditionalReferencedDocument><ram:IssuerAssignedID>{i}</ram:IssuerAssignedID><ram:TypeCode>916</ram:TypeCode><ram:AttachmentBinaryObject mimeCode=\"{a.Mime}\" filename=\"{a.Name}\">{Convert.ToBase64String(a.Content)}</ram:AttachmentBinaryObject></ram:AdditionalReferencedDocument>"));
        yield return Validate("ubl-generated", "<cac:AccountingSupplierParty>", ubl);
        yield return Validate("cii-generated", "</ram:ApplicableHeaderTradeAgreement>", cii);

        InvoiceValidationReport Validate(string corpus, string before, string text)
        {
            var xml = File.ReadAllBytes(Path.Combine(TestInputs.CorpusDirectory(corpus)!, "xrechnung-simple.xml"));
            xml = InvoiceValidatorTests.Inject(xml, before, text);
            return KoSit.Validate(extension
                ? InvoiceValidatorTests.Replace(xml, XRechnungInvoice.Profile.SpecificationIdentifier + "<", XRechnungInvoice.ExtensionSpecificationIdentifier + "<")
                : xml);
        }
    }
}
