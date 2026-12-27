using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Validation.Tests;

/// <summary>
/// <see cref="CiiReader"/> reads an issue date (BT-2) with a time, which EN 16931:2026 may use. The current rules allow
/// format 102 only and must still reject it.
/// </summary>
public sealed class IssueTimeTests
{
    public static TheoryData<string, string> Formats => new()
    {
        { "203", "202612031015" },
        { "204", "20261203101500" },
        { "205", "202612031015+0100" },
        { "205", "202612031015" },
        { "208", "20261203101500+0100" },
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public void Current_Factur_X_rules_reject_a_time_in_the_issue_date(string format, string text)
    {
        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
            Rejects(validator, InvoiceProfiles.En16931, format, text);
            Rejects(validator, InvoiceProfiles.Extended, format, text);
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Current_XRechnung_rules_reject_a_time_in_the_issue_date(string format, string text)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        Rejects(new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen }), InvoiceProfiles.XRechnung, format, text);
    }

    private static void Rejects(InvoiceValidator validator, InvoiceProfile profile, string format, string text)
    {
        var valid = CiiWriter.ToBytes(XRechnungInvoices.Simple() with { SpecificationIdentifier = profile.SpecificationIdentifier });
        var report = validator.Validate(valid);
        Assert.True(report.IsValid, InvoiceValidatorTests.Describe(report));

        const string date = "<udt:DateTimeString format=\"102\">20261203</udt:DateTimeString>";
        var xml = InvoiceValidatorTests.Replace(valid, date, $"<udt:DateTimeString format=\"{format}\">{text}</udt:DateTimeString>");
        Assert.Equal(CiiReader.Read(valid), CiiReader.Read(xml));
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(xml).Status);
    }
}
