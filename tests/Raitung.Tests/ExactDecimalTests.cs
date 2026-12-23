using System.Globalization;

namespace Raitung.Tests;

public sealed class ExactDecimalTests
{
    [Theory]
    [InlineData("0", "0")]
    [InlineData(" -1.50\n", "-1.50")]
    [InlineData("+.5", "0.5")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("1.50000000000000000000000000000000000000", "1.5")] // the zeros beyond the 28th digit change nothing
    public void A_number_that_fits_is_parsed(string text, string expected)
    {
        Assert.True(ExactDecimal.TryParse(text, out var value));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("0.00000000000000000000000000001")] // would become zero
    [InlineData("1234567890123456789012345678.95")] // would lose its last digit
    [InlineData("79228162514264337593543950336")]
    [InlineData("1,50")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData("NaN")]
    public void A_number_that_would_be_rounded_and_other_text_are_refused(string text)
    {
        Assert.False(ExactDecimal.TryParse(text, out _));
    }
}
