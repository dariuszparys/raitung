using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly XNamespace s_xsi = "http://www.w3.org/2001/XMLSchema-instance";

    [Theory]
    [InlineData("cii/simple.xml", "xsi", "schemaLocation")]
    [InlineData("cii/simple.xml", "other", "noNamespaceSchemaLocation")]
    [InlineData("ubl/simple.xml", "xsi", "noNamespaceSchemaLocation")]
    [InlineData("ubl/simple.xml", "other", "schemaLocation")]
    [InlineData("ubl/credit-note.xml", "xsi", "schemaLocation")]
    [InlineData("ubl/credit-note.xml", "other", "schemaLocation")]
    public void A_schema_location_hint_alone_needs_no_review(string file, string prefix, string name)
    {
        var xml = Parse(Fixtures.Read(file));
        var control = ReadBoth(Bytes(xml));
        Assert.Empty(control.Findings);

        // The hint points to a listener that must not see a connection from the reader or the validator.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var location = FormattableString.Invariant($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/invoice.xsd");
        xml.SetAttributeValue(XNamespace.Xmlns + prefix, s_xsi.NamespaceName);
        xml.SetAttributeValue(s_xsi + name, name == "schemaLocation" ? xml.Name.NamespaceName + " " + location : location);
        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
        Assert.Equal(control.Invoice, report.Invoice);
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal(ConversionStatus.NoChangesWithinScope, conversion.Status);
        Assert.False(conversion.HasChanges);

        var validator = new InvoiceValidator();
        var original = validator.Validate(Fixtures.Read(file));
        var hinted = validator.Validate(bytes);
        Assert.Equal(original.Status, hinted.Status);
        Assert.Equal(original.Errors.Select(e => e.RuleId), hinted.Errors.Select(e => e.RuleId));
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData("cii/simple.xml")]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Lookalikes_and_real_losses_stay_visible_beside_a_schema_location_hint(string file)
    {
        XNamespace foreign = "urn:example:other";
        var cii = file.StartsWith("cii", StringComparison.Ordinal);
        var xml = Parse(Fixtures.Read(file));
        xml.SetAttributeValue(XNamespace.Xmlns + "xsi", s_xsi.NamespaceName);
        xml.SetAttributeValue(s_xsi + "schemaLocation", "urn:a a.xsd");
        xml.SetAttributeValue(foreign + "schemaLocation", "lookalike");
        xml.SetAttributeValue("schemaLocation", "unqualified");
        xml.SetAttributeValue(s_xsi + "nil", "false");
        xml.Add(new XText("group text"));
        xml.Add(new XElement(foreign + "Extension"));
        if (cii)
        {
            xml.Descendants(s_ram + "BilledQuantity").First().AddAfterSelf(new XElement(s_ram + "PackageQuantity", "3"));
        }
        else
        {
            xml.Element(s_cbc + "IssueDate")!.Value += "+02:00";
        }

        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        var root = "/" + xml.Name.LocalName + "[1]";
        Assert.False(report.IsComplete);
        Assert.Equal(2, report.Findings.Count(f => f.SourcePath == root + "/@schemaLocation" && f.Effect == ImportEffect.Unassessed));
        Assert.Single(report.Findings, f => f.SourcePath == root + "/@nil");
        Assert.Single(report.Findings, f => f.SourcePath == root && f.Effect == ImportEffect.Unassessed);
        Assert.Single(report.Findings, f => f.Effect == ImportEffect.UnsupportedExtension);
        Assert.Single(report.Findings, f => f.Effect is ImportEffect.Omitted or ImportEffect.Changed);
        Assert.Equal(6, report.Findings.Count);
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal(ConversionStatus.Incomplete, conversion.Status);
        Assert.True(conversion.HasChanges);
    }

    [Fact]
    public void Schema_location_hints_count_towards_the_inspection_limits()
    {
        // 110,000 elements stay below the limit of 200,000. With a hint on each of them the document exceeds it.
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.SetAttributeValue(XNamespace.Xmlns + "xsi", s_xsi.NamespaceName);
        xml.Add(Enumerable.Repeat(new XElement(s_cbc + "Unknown", new XAttribute(s_xsi + "schemaLocation", "a b")), 110_000));
        Assert.Equal("/", Assert.Single(ReadBoth(Compact(xml)).Findings).SourcePath);
        xml.Elements(s_cbc + "Unknown").Attributes().Remove();
        Assert.Equal(4097, ReadBoth(Compact(xml)).Findings.Count);

        // Whitespace between elements would count as well.
        static byte[] Compact(XElement xml) => Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
    }
}
