using System.Text;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class CiiSchemaValidatorTests
{
    [Fact]
    public void The_pdf_spike_sample_is_valid()
    {
        var report = CiiSchemaValidator.Validate(File.ReadAllBytes(TestInvoices.FixturePath("spike-factur-x.xml")));

        Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Issues));
    }

    [Fact]
    public void A_malformed_document_is_a_format_error_with_line_and_position()
    {
        var xml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Simple()))
            .Replace("</ram:Name>", "</ram:Nme>", StringComparison.Ordinal));

        var report = CiiSchemaValidator.Validate(xml, InvoiceProfiles.En16931);

        Assert.False(report.IsValid);
        var issue = Assert.Single(report.Issues);
        Assert.Equal(IssueKind.Format, issue.Kind);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.NotNull(issue.LineNumber);
        Assert.NotNull(issue.LinePosition);
        Assert.Empty(report.BusinessRuleIssues);
    }

    [Fact]
    public void A_schema_violation_is_a_format_error_with_line_and_position()
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Simple()))
            .Replace("<ram:TypeCode>380</ram:TypeCode>", "<ram:TypeCode>380</ram:TypeCode><ram:Unknown>x</ram:Unknown>", StringComparison.Ordinal);

        var report = CiiSchemaValidator.Validate(Encoding.UTF8.GetBytes(text));

        var issue = Assert.Single(report.FormatIssues);
        Assert.Contains("Unknown", issue.Message, StringComparison.Ordinal);
        Assert.Equal(text[..text.IndexOf("<ram:Unknown>", StringComparison.Ordinal)].Count(c => c == '\n') + 1, issue.LineNumber);
    }

    [Fact]
    public void An_invalid_amount_is_a_format_error()
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(TestInvoices.Simple()))
            .Replace("<ram:GrandTotalAmount>1190.00<", "<ram:GrandTotalAmount>1.190,00<", StringComparison.Ordinal);

        var report = CiiSchemaValidator.Validate(Encoding.UTF8.GetBytes(text));

        Assert.Contains(report.Issues, issue => issue.Message.Contains("GrandTotalAmount", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<foo/>")]
    [InlineData("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"><ID>1</ID></Invoice>")]
    public void A_root_that_is_not_a_cii_invoice_is_a_format_error(string xml)
    {
        var report = CiiSchemaValidator.Validate(Encoding.UTF8.GetBytes(xml), InvoiceProfiles.En16931);

        Assert.False(report.IsValid);
        Assert.Contains(report.Issues, issue => issue.Message.Contains("not a CII invoice", StringComparison.Ordinal));
        Assert.All(report.Issues, issue => Assert.Equal(IssueKind.Format, issue.Kind));
    }

    [Fact]
    public void Each_profile_selects_its_own_schema()
    {
        var invoice = TestInvoices.Simple();

        // XRechnung uses the UN/CEFACT D16B schema, a superset of the Factur-X EN 16931 schema.
        var xrechnung = CiiWriter.ToBytes(invoice with { SpecificationIdentifier = InvoiceProfiles.XRechnung.SpecificationIdentifier });
        Assert.True(CiiSchemaValidator.Validate(xrechnung).IsValid);

        // MINIMUM allows no invoice lines, so the same content violates the MINIMUM schema.
        var minimum = CiiWriter.ToBytes(invoice with { SpecificationIdentifier = InvoiceProfiles.Minimum.SpecificationIdentifier });
        Assert.False(CiiSchemaValidator.Validate(minimum).IsValid);
    }

    [Fact]
    public void An_unknown_specification_identifier_is_reported()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown" });

        var report = CiiSchemaValidator.Validate(xml);

        Assert.Contains("urn:example:unknown", Assert.Single(report.Issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_can_run_in_parallel()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Full());

        var results = Enumerable.Range(0, 32).AsParallel().Select(_ => CiiSchemaValidator.Validate(xml).IsValid).ToList();

        Assert.All(results, Assert.True);
    }

    [Fact]
    public void An_invoice_without_the_header_delivery_group_passes_the_1_10_schema_only()
    {
        var xml = WithoutHeaderDelivery(TestInvoices.Simple());

        Assert.False(CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).IsValid);
        Assert.False(CiiSchemaValidator.Validate(xml, InvoiceProfiles.En16931, FacturXRelease.V1092).IsValid);
        var report = CiiSchemaValidator.Validate(xml, FacturXRelease.V110);
        Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Issues));
        Assert.True(CiiSchemaValidator.Validate(xml, InvoiceProfiles.En16931, FacturXRelease.V110).IsValid);
        using var stream = new MemoryStream(xml);
        Assert.True(CiiSchemaValidator.Validate(stream, InvoiceProfiles.En16931, FacturXRelease.V110).IsValid);

        // Calls without a release use 1.10.
        Assert.True(CiiSchemaValidator.Validate(xml).IsValid);
        Assert.True(CiiSchemaValidator.Validate(xml, InvoiceProfiles.En16931).IsValid);
        stream.Position = 0;
        Assert.True(CiiSchemaValidator.Validate(stream, InvoiceProfiles.En16931).IsValid);
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Each_release_bundles_a_schema_for_every_Factur_X_profile(FacturXRelease release)
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());

        var accepting = InvoiceProfiles.All
            .Where(profile => profile != InvoiceProfiles.XRechnung && CiiSchemaValidator.Validate(xml, profile, release).IsValid)
            .Select(profile => profile.Name);

        // The EN 16931 sample holds elements that the three smaller profiles do not allow: each schema was applied.
        Assert.Equal(["EN 16931", "EXTENDED"], accepting);
    }

    [Fact]
    public void The_release_does_not_change_the_schema_of_XRechnung()
    {
        var xml = WithoutHeaderDelivery(XRechnungInvoices.Simple());

        // The CII D16B schema requires the group, whatever the Factur-X release.
        Assert.False(CiiSchemaValidator.Validate(xml, FacturXRelease.V110).IsValid);
        Assert.Equal(CiiSchemaValidator.Validate(xml), CiiSchemaValidator.Validate(xml, FacturXRelease.V110));
    }

    [Fact]
    public void An_unknown_release_is_rejected()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var release = (FacturXRelease)int.MaxValue;

        Assert.Throws<ArgumentOutOfRangeException>(() => CiiSchemaValidator.Validate(xml, release));
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiSchemaValidator.Validate(xml, InvoiceProfiles.En16931, release));
    }

    private static byte[] WithoutHeaderDelivery(Invoice invoice)
    {
        var text = Encoding.UTF8.GetString(CiiWriter.ToBytes(invoice));
        var start = text.IndexOf("<ram:ApplicableHeaderTradeDelivery", StringComparison.Ordinal);
        var end = text.IndexOf("<ram:ApplicableHeaderTradeSettlement>", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        return Encoding.UTF8.GetBytes(text[..start] + text[end..]);
    }
}
