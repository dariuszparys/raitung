using Raitung.CodeLists;
using Raitung.Tests;

namespace Raitung.Pdf.Rendering.Tests;

public sealed class InvoiceDisplayCardTests
{
    private const string CardNumberPath = "PaymentInstructions.Card.PrimaryAccountNumber";

    [Theory]
    [InlineData("5678")]
    [InlineData("0123456789")]
    [InlineData(" 01234\t \r\n6789 ")]
    public void Truncated_card_number_is_displayed_as_supplied(string number)
    {
        var display = InvoiceDisplayMapper.Map(InvoiceWithCard(number));
        var payment = Assert.Single(display.Children, row => row.Property == "PaymentInstructions");
        var card = Assert.Single(payment.Children, row => row.Property == "Card");
        Assert.Equal(number, Assert.Single(card.Fields, field => field.Source == CardNumberPath).Value);
    }

    [Theory]
    [InlineData("01234567890")]
    [InlineData("0000000000000000")]
    [InlineData("012345\t \r\n6789")]
    public void Overlong_card_number_is_rejected_without_disclosing_it(string number)
    {
        var error = Assert.Throws<InvoiceDisplayException>(() => InvoiceDisplayMapper.Map(InvoiceWithCard(number)));
        Assert.Equal(new(DisplayProblemKind.CardNumberTooLong, CardNumberPath), Assert.Single(error.Problems));
        Assert.Contains(CardNumberPath, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(number, error.Message, StringComparison.Ordinal);
    }

    private static Invoice InvoiceWithCard(string number) => TestInvoices.Simple() with
    {
        PaymentInstructions = new PaymentInstructions
        {
            TypeCode = PaymentMeansCodes.BankCard,
            Card = new PaymentCard { PrimaryAccountNumber = number },
        },
    };
}
