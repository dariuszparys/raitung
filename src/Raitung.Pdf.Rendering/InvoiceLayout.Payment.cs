using System.Globalization;
using Raitung.CodeLists;

namespace Raitung.Pdf.Rendering;

internal sealed partial class InvoiceLayout
{
    private void WritePayment(DisplayRow root)
    {
        var lines = new List<LayoutLine>();
        var instructions = root.Children.FirstOrDefault(row => row.Property == "PaymentInstructions");
        foreach (var field in root.Fields.Where(field => field.Property is "PaymentDueDate" or "PaymentTerms"))
        {
            lines.AddRange(FieldLines(field.Property == "PaymentDueDate"
                ? field with { Label = Label("Fällig am", "Due date") } : field));
        }
        if (instructions is not null)
        {
            foreach (var field in instructions.Fields)
            {
                var detail = field.Property switch
                {
                    "TypeCode" => field with { Label = Label("Zahlungsart", "Payment method"), Value = PaymentMethod(field.Value) },
                    "TypeText" => field with { Label = Label("Angabe zur Zahlungsart", "Payment method details") },
                    _ => field,
                };
                lines.AddRange(FieldLines(detail));
            }
        }

        if (root.Children.FirstOrDefault(row => row.Property == "Payee") is { } payee)
        {
            foreach (var field in payee.Fields)
            {
                var label = field.Property switch
                {
                    "Name" => payee.Label,
                    "Identifier" => Label("Kennung des Zahlungsempfängers", "Payee identifier"),
                    "LegalRegistrationIdentifier" => Label("Registernummer des Zahlungsempfängers", "Payee registration number"),
                    _ => field.Label,
                };
                lines.AddRange(FieldLines(field with { Label = label }));
            }
        }

        // One account belongs directly with the terms. Several accounts keep their supplied order
        // and each gets a heading that follows its details over a page break.
        var accounts = instructions?.Children.Where(row => row.Property == "CreditTransfers").ToList() ?? [];
        if (accounts.Count == 1)
        {
            lines.AddRange(AccountLines(accounts[0]));
        }
        WriteSection(Label("Zahlung", "Payment"), lines);
        if (accounts.Count > 1)
        {
            for (var index = 0; index < accounts.Count; index++)
            {
                var number = (index + 1).ToString(CultureInfo.InvariantCulture);
                WriteSection(Label("Bankverbindung ", "Bank account ") + number, AccountLines(accounts[index]));
            }
        }
        if (instructions is not null)
        {
            foreach (var group in instructions.Children.Where(row => row.Property != "CreditTransfers"))
            {
                WriteGroup(group);
            }
        }
    }

    private List<LayoutLine> AccountLines(DisplayRow account)
    {
        var lines = new List<LayoutLine>();
        foreach (var field in account.Fields)
        {
            lines.AddRange(FieldLines(field.Property == "Iban" ? field with { Value = PrintedIban(field.Value) } : field));
        }
        return lines;
    }

    private static string PrintedIban(string value)
    {
        // Only add grouping to a compact BT-84 IBAN. Keep supplied spaces, punctuation and case.
        if (value.Length is < 15 or > 34 || !char.IsAsciiLetter(value[0]) || !char.IsAsciiLetter(value[1])
            || !char.IsAsciiDigit(value[2]) || !char.IsAsciiDigit(value[3]) || !value.All(char.IsAsciiLetterOrDigit))
        {
            return value;
        }
        return string.Join(' ', value.Chunk(4).Select(group => new string(group)));
    }

    private string PaymentMethod(string code) => code switch
    {
        PaymentMeansCodes.NotDefined => Label("Nicht festgelegt", "Unspecified"),
        PaymentMeansCodes.Cash => Label("Barzahlung", "Cash"),
        PaymentMeansCodes.CreditTransfer => Label("Überweisung", "Bank transfer"),
        PaymentMeansCodes.BankCard => Label("Bankkarte", "Bank card"),
        PaymentMeansCodes.DirectDebit => Label("Lastschrift", "Direct debit"),
        PaymentMeansCodes.CreditCard => Label("Kreditkarte", "Credit card"),
        PaymentMeansCodes.DebitCard => Label("Debitkarte", "Debit card"),
        PaymentMeansCodes.StandingAgreement => Label("Zahlungsvereinbarung", "Standing agreement"),
        PaymentMeansCodes.SepaCreditTransfer => Label("SEPA-Überweisung", "SEPA credit transfer"),
        PaymentMeansCodes.SepaDirectDebit => Label("SEPA-Lastschrift", "SEPA direct debit"),
        PaymentMeansCodes.MutuallyDefined => Label("Nach Vereinbarung", "By agreement"),
        _ => code,
    };
}
