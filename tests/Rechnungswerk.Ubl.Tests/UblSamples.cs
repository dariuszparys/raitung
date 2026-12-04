using System.Text.RegularExpressions;
using Rechnungswerk.Tests;

namespace Rechnungswerk.Ubl.Tests;

/// <summary>
/// The samples written as UBL, and <see cref="Normalize"/>: the model as it comes back from UBL, where UBL has no place
/// for a distinction the model (shaped after CII) makes.
/// </summary>
internal static partial class UblSamples
{
    /// <summary>The EN 16931 samples of the core tests, the credit note twin of the full sample, and the XRechnung samples.</summary>
    public static IReadOnlyDictionary<string, Func<Invoice>> All { get; } = BuildAll();

    public static TheoryData<string> AllNames => new(All.Keys);

    public static TheoryData<string> XRechnungNames => new(XRechnungInvoices.Generated.Keys);

    /// <summary>
    /// The model a UBL round trip gives: the documented exceptions of the UBL binding.
    /// <list type="bullet">
    /// <item>A contact's department name has no UBL element: it becomes the contact point (BT-41, BT-56) when that is
    /// empty, as the CII contact point does, and is dropped otherwise.</item>
    /// <item>The project name exists only in CII: UBL keeps the project reference (BT-11), so the name is the default.</item>
    /// <item>BT-84 is one element in UBL: a value of IBAN form is read as IBAN, any other as proprietary identifier.</item>
    /// <item>A price discount (BT-147) of zero is written as the mandatory UBL amount and read as no discount.</item>
    /// <item>Delivery information or an invoicing period without any data is not written.</item>
    /// </list>
    /// </summary>
    public static Invoice Normalize(Invoice invoice) => invoice with
    {
        Project = invoice.Project is { } project ? project with { Name = ProjectReference.DefaultName } : null,
        Seller = Normalize(invoice.Seller),
        Buyer = Normalize(invoice.Buyer),
        Delivery = invoice.Delivery is { Name: null, LocationIdentifier: null, ActualDeliveryDate: null, Address: null } ? null : invoice.Delivery,
        InvoicingPeriod = invoice.InvoicingPeriod is { Start: null, End: null } ? null : invoice.InvoicingPeriod,
        PaymentInstructions = invoice.PaymentInstructions is { } payment
            ? payment with { CreditTransfers = payment.CreditTransfers.Select(Normalize).ToValueList() }
            : null,
        Lines = invoice.Lines.Select(line => line.Price.PriceDiscount == 0m
            ? line with { Price = line.Price with { PriceDiscount = null } }
            : line).ToValueList(),
    };

    private static Party Normalize(Party party) => party with
    {
        Contact = party.Contact is { } contact
            ? contact with { Name = contact.Name ?? contact.DepartmentName, DepartmentName = null }
            : null,
    };

    private static CreditTransfer Normalize(CreditTransfer transfer)
    {
        var account = transfer.Iban ?? transfer.ProprietaryId;
        if (account is null)
        {
            return transfer;
        }

        return IbanForm().IsMatch(account.Replace(" ", string.Empty, StringComparison.Ordinal))
            ? transfer with { Iban = account, ProprietaryId = null }
            : transfer with { Iban = null, ProprietaryId = account };
    }

    private static Dictionary<string, Func<Invoice>> BuildAll()
    {
        var all = new Dictionary<string, Func<Invoice>>(TestInvoices.Generated) { ["full-credit-note"] = TestInvoices.FullCreditNote };
        foreach (var (name, sample) in XRechnungInvoices.Generated)
        {
            all.Add(name, sample);
        }

        return all;
    }

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex IbanForm();
}
