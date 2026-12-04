using Rechnungswerk.XRechnung;

namespace Rechnungswerk.Tests;

/// <summary>The Leitweg-ID check against the KoSIT format specification 2.0.2 and identifiers of the XRechnung test suite.</summary>
public sealed class LeitwegIdTests
{
    [Theory]
    [InlineData("04011000-1234512345-06")] // the example of the specification, section 2.4
    [InlineData("04011000-12345-03")]
    [InlineData("991-33333TEST-33")]
    [InlineData("991-33333test-33")] // letters are not case-sensitive (section 2.3)
    [InlineData("90000000-03083-72")]
    [InlineData("1234567890-54321-40")]
    [InlineData("04011000-45")] // without fine address
    public void Valid_leitweg_ids_are_accepted(string value)
    {
        Assert.Null(LeitwegId.Check(value));
        Assert.True(LeitwegId.IsValid(value));
    }

    [Theory]
    [InlineData("04011000-1234512345-07")]
    [InlineData("04011000-12345-34")]
    [InlineData("99000000-05676-98")]
    [InlineData("99000000-01944-98")]
    [InlineData("991-33333TEST-34")]
    public void Wrong_check_digits_are_rejected(string value)
    {
        var problem = LeitwegId.Check(value);

        Assert.NotNull(problem);
        Assert.Contains("check digits", problem, StringComparison.Ordinal);
        Assert.False(LeitwegId.IsValid(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1-2")] // too short
    [InlineData("0-12345-03")] // coarse address of one digit
    [InlineData("1234567890123-12345-03")] // coarse address of 13 digits
    [InlineData("04011000-1234567890123456789012345678901-03")] // fine address of 31 characters
    [InlineData("04011000-123_45-03")]
    [InlineData("04011000 12345 03")]
    [InlineData("04011000-12345-3")]
    [InlineData("A4011000-12345-03")]
    [InlineData("04011000-12345-03\n")] // nothing may follow the check digits, not even a line break
    public void Malformed_values_are_rejected(string? value)
    {
        Assert.NotNull(LeitwegId.Check(value));
        Assert.False(LeitwegId.IsValid(value));
    }

    [Theory]
    [InlineData("04011000", "1234512345", "06")]
    [InlineData("04011000", "12345", "03")]
    [InlineData("991", "33333TEST", "33")]
    [InlineData("991", "33333test", "33")]
    [InlineData("04011000", null, "45")]
    public void Check_digits_are_computed_by_mod_97_10(string coarse, string? fine, string expected)
    {
        Assert.Equal(expected, LeitwegId.ComputeCheckDigits(coarse, fine));
    }

    [Fact]
    public void Create_joins_the_addresses_and_the_check_digits()
    {
        Assert.Equal("04011000-1234512345-06", LeitwegId.Create("04011000", "1234512345"));
        Assert.Equal("04011000-45", LeitwegId.Create("04011000"));
        Assert.True(LeitwegId.IsValid(LeitwegId.Create("123456789012", new string('Z', 30))));
    }

    [Theory]
    [InlineData("0", null)]
    [InlineData("04011000", "12-34")]
    [InlineData("04011000", "1234567890123456789012345678901")]
    [InlineData("04011000\n", null)]
    [InlineData("04011000", "12345\n")]
    public void Create_rejects_malformed_addresses(string coarse, string? fine)
    {
        Assert.Throws<ArgumentException>(() => LeitwegId.Create(coarse, fine));
    }
}
