using System.Xml.Linq;
using Raitung.Cii;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    [Theory]
    [InlineData("203", "202612032345")]
    [InlineData("204", "20261203234559")]
    [InlineData("205", "202612030015+0100")]
    [InlineData("205", "202612032345")]
    [InlineData("208", "20261203001500+0100")]
    public void A_time_in_the_CII_issue_date_is_reported_as_omitted(string format, string text)
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var expected = ReadBoth(Bytes(xml));
        var date = xml.Descendants(s_ram + "IssueDateTime").Single().Elements().Single();
        date.SetAttributeValue("format", format);
        date.Value = text;

        var report = ReadBoth(Bytes(xml));

        Assert.Equal(expected.Invoice, report.Invoice);
        Assert.Empty(expected.Findings);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(ImportEffect.Omitted, finding.Effect);
        Assert.Null(finding.Field);
        Assert.EndsWith("/ExchangedDocument[1]/IssueDateTime[1]/DateTimeString[1]", finding.SourcePath, StringComparison.Ordinal);
        Assert.True(finding.LineNumber > 0 && finding.LinePosition > 0);
        Assert.True(report.IsComplete);
    }

    [Fact]
    public void A_conversion_shows_the_lost_issue_time_as_a_change()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var date = xml.Descendants(s_ram + "IssueDateTime").Single().Elements().Single();
        date.SetAttributeValue("format", "205");
        date.Value = "202612031015+0100";

        var report = InvoiceReader.Open(Bytes(xml)).AssessConversion();

        Assert.True(report.HasChanges);
        Assert.Contains(report.Groups, g => g.Field is null && g.Imports.Any(f => f.Effect == ImportEffect.Omitted && f.SourcePath.Contains("/IssueDateTime[1]/", StringComparison.Ordinal)));
    }
}
