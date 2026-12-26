using Raitung.CodeLists;

namespace Raitung.Pdf.Rendering;

internal sealed record DisplayField(string Property, string Source, string Label, string Value);

// Layout selects rows and columns by property. The full source path distinguishes occurrences in diagnostics.
internal sealed record DisplayRow(string Property, string Source, string Label, ValueList<DisplayField> Fields, ValueList<DisplayRow> Children);

internal enum DisplayProblemKind { UnsupportedProfile, UnsupportedDocumentType, UnsupportedFinancialTerm, MissingValue, CardNumberTooLong }

internal sealed record DisplayProblem(DisplayProblemKind Kind, string Source, string? SuppliedValue = null)
{
    public override string ToString() => Kind switch
    {
        DisplayProblemKind.UnsupportedProfile => $"{Source} '{SuppliedValue}' is outside the Factur-X EN 16931 profile supported by the template.",
        DisplayProblemKind.UnsupportedDocumentType => $"{Source} '{SuppliedValue}' is unsupported. The template accepts 380 and 381.",
        DisplayProblemKind.UnsupportedFinancialTerm => $"The template cannot display the financial term {Source}.",
        DisplayProblemKind.MissingValue => $"A required display value is missing at {Source}.",
        DisplayProblemKind.CardNumberTooLong => $"The card number at {Source} must contain at most 10 characters after whitespace normalization.",
        _ => throw new InvalidOperationException(),
    };
}

internal sealed class InvoiceDisplayException(IReadOnlyList<DisplayProblem> problems)
    : Exception(string.Join(Environment.NewLine, problems))
{
    public ValueList<DisplayProblem> Problems { get; } = [.. problems];
}

internal static partial class InvoiceDisplayMapper
{
    public static DisplayRow Map(Invoice invoice, InvoicePdfLanguage language = InvoicePdfLanguage.German)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (language is not (InvoicePdfLanguage.German or InvoicePdfLanguage.English))
        {
            throw new ArgumentOutOfRangeException(nameof(language));
        }

        var problems = new List<DisplayProblem>();
        if (!InvoiceProfiles.En16931.Matches(invoice.SpecificationIdentifier))
        {
            problems.Add(new(DisplayProblemKind.UnsupportedProfile, nameof(invoice.SpecificationIdentifier), invoice.SpecificationIdentifier));
        }

        var heading = invoice.TypeCode switch
        {
            InvoiceTypeCodes.CommercialInvoice => language == InvoicePdfLanguage.German ? "Rechnung" : "Invoice",
            InvoiceTypeCodes.CreditNote => language == InvoicePdfLanguage.German ? "Gutschrift" : "Credit note",
            _ => null,
        };
        if (heading is null)
        {
            problems.Add(new(DisplayProblemKind.UnsupportedDocumentType, nameof(invoice.TypeCode), invoice.TypeCode));
        }

        // Other profiles have different required values, so only check fields once the template applies.
        if (problems.Count != 0)
        {
            throw new InvoiceDisplayException(problems);
        }

        var root = new DisplayBuilder(nameof(Invoice), "", heading!, language, problems);
        root.Text(nameof(invoice.CurrencyCode), "Rechnungswährung", "Invoice currency", invoice.CurrencyCode, required: true);
        if (invoice.ThirdPartyPayments.Count != 0)
        {
            root.Unsupported(nameof(invoice.ThirdPartyPayments));
        }

        if (invoice.Invoicee is not null)
        {
            root.Unsupported(nameof(invoice.Invoicee));
        }

        if (invoice.Payer is not null)
        {
            root.Unsupported(nameof(invoice.Payer));
        }

        if (invoice.CurrencyExchange is not null)
        {
            root.Unsupported(nameof(invoice.CurrencyExchange));
        }

        if (invoice.Quotation is not null)
        {
            root.Unsupported(nameof(invoice.Quotation));
        }

        if (invoice.InvoiceIssuerReference is not null)
        {
            root.Unsupported(nameof(invoice.InvoiceIssuerReference));
        }

        if (invoice.Payee?.Details is not null)
        {
            root.Unsupported("Payee.Details");
        }

        if (invoice.Delivery?.Details is not null)
        {
            root.Unsupported("Delivery.Details");
        }

        if (invoice.AdvancePayments.Count != 0)
        {
            root.Unsupported(nameof(invoice.AdvancePayments));
        }

        if (invoice.Lines.Count == 0)
        {
            root.Missing(nameof(invoice.Lines));
        }

        if (invoice.VatBreakdown.Count == 0)
        {
            root.Missing(nameof(invoice.VatBreakdown));
        }

        AddDocumentRows(root, invoice);
        AddFinancialRows(root, invoice);
        AddPaymentRows(root, invoice);
        if (problems.Count != 0)
        {
            throw new InvoiceDisplayException(problems);
        }

        return root.Build();
    }
}
