using System.Xml.Linq;
using Raitung.Ubl;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly InvoiceField s_debit = new("PaymentInstructions.DirectDebit", "BG-19");
    private static readonly InvoiceField s_mandate = new("PaymentInstructions.DirectDebit.MandateReference", "BT-89");
    private static readonly InvoiceField s_creditor = new("PaymentInstructions.DirectDebit.CreditorIdentifier", "BT-90");
    private static readonly InvoiceField s_debited = new("PaymentInstructions.DirectDebit.DebitedAccountIdentifier", "BT-91");

    private static bool IsSepa(XElement id) =>
        string.Equals(id.Attribute("schemeID")?.Value.Trim(), "SEPA", StringComparison.OrdinalIgnoreCase);

    // Each method supplies its last debited account, and the first of these is kept.
    private void CiiDirectDebit(XElement? settlement, IEnumerable<XElement> methods)
    {
        var debit = invoice.PaymentInstructions?.DirectDebit;
        LastValue(settlement?.Elements(s_ram + "CreditorReferenceID") ?? [], debit?.CreditorIdentifier, s_creditor);
        var accounts = methods.Select(method => LastOf(method.Elements(s_ram + "PayerPartyDebtorFinancialAccount").Elements(s_ram + "IBANID"),
            NullIfBlank(debit?.DebitedAccountIdentifier), s_debited)).OfType<XElement>().ToArray();
        FirstOfMethods(accounts, debit?.DebitedAccountIdentifier, s_debited);
        foreach (var method in methods)
        {
            LostParts(method, ["PayerPartyDebtorFinancialAccount", "PayerSpecifiedDebtorFinancialInstitution"], s_debit);
        }
    }

    // A method with an account or a financial institution supplies one credit transfer. It has at most one of each in a
    // valid invoice. The reader merges repeated ones, so these stay unassessed.
    private void CiiCreditTransfers(IEnumerable<XElement> methods)
    {
        var transfers = invoice.PaymentInstructions?.CreditTransfers ?? [];
        var sources = methods.Where(m => m.Elements(s_ram + "PayeePartyCreditorFinancialAccount")
            .Concat(m.Elements(s_ram + "PayeeSpecifiedCreditorFinancialInstitution")).Any()).ToArray();
        if (sources.Length != transfers.Count)
        {
            return;
        }

        for (var i = 0; i < sources.Length; i++)
        {
            var path = At("PaymentInstructions.CreditTransfers", i);
            var field = new InvoiceField(path, "BG-17");
            if (Single("PayeePartyCreditorFinancialAccount") is { } account)
            {
                Value(account, s_ram + "IBANID", transfers[i].Iban, path + ".Iban", "BT-84");
                Value(account, s_ram + "ProprietaryID", transfers[i].ProprietaryId, path + ".ProprietaryId", "BT-84");
                Value(account, s_ram + "AccountName", transfers[i].AccountName, path + ".AccountName", "BT-85");
            }

            if (Single("PayeeSpecifiedCreditorFinancialInstitution") is { } institution)
            {
                Value(institution, s_ram + "BICID", transfers[i].ServiceProviderIdentifier, path + ".ServiceProviderIdentifier", "BT-86");
                LostParts(institution, s_institutionParts, field);
            }

            XElement? Single(string name)
            {
                XElement[] elements = [.. sources[i].Elements(s_ram + name)];
                if (elements.Length != 1)
                {
                    return null;
                }

                Group(elements[0], field);
                return elements[0];
            }
        }
    }

    // Each method supplies its last card, and the first of these is kept. The model has no property for the card network
    // of UBL. The writer puts the placeholder NA, which a supplier can also use.
    private void Card(IEnumerable<XElement> methods)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        var field = new InvoiceField("PaymentInstructions.Card", "BG-18");
        var name = cii ? s_ram + "ApplicableTradeSettlementFinancialCard" : s_cac + "CardAccount";
        var card = invoice.PaymentInstructions?.Card;
        // CII allows a card without a number. If the kept one is empty, it does not represent the others.
        var empty = string.IsNullOrWhiteSpace(card?.PrimaryAccountNumber) && string.IsNullOrWhiteSpace(card?.HolderName);
        var cards = methods.Select(method => LastOf(method.Elements(name), empty ? null : card, field)).OfType<XElement>().ToArray();
        Discarded(cards[Math.Min(1, cards.Length)..], empty ? null : card, field);
        if (cards.Length > 0)
        {
            Group(cards[0], field);
            Value(cards[0], cii ? s_ram + "ID" : s_cbc + "PrimaryAccountNumberID", card?.PrimaryAccountNumber, field.Path + ".PrimaryAccountNumber", "BT-87");
            Value(cards[0], cii ? s_ram + "CardholderName" : s_cbc + "HolderName", card?.HolderName, field.Path + ".HolderName", "BT-88");
            if (!cii)
            {
                Code(cards[0], s_cbc + "NetworkID", card?.NetworkId, UblWriter.UnknownCardNetwork, new(field.Path + ".NetworkId", "BG-18"));
            }
        }
    }

    // The reader keeps the first mandate even if it is empty, and reads the ID and the account from it alone.
    private void UblDirectDebit(XElement root, IEnumerable<XElement> methods)
    {
        var debit = invoice.PaymentInstructions?.DirectDebit;
        var mandates = methods.Select(method => Select(method.Elements(s_cac + "PaymentMandate"), s_debit, first: false)).OfType<XElement>().ToArray();
        foreach (var mandate in mandates)
        {
            Group(mandate, s_debit);
            var holders = Groups(mandate, "PayerFinancialAccount");
            var accounts = holders.Elements(s_cbc + "ID");
            var branches = holders.SelectMany(h => Groups(h, "FinancialInstitutionBranch")).ToArray();
            var banks = branches.SelectMany(b => Groups(b, "FinancialInstitution"));
            Discarded([.. holders.Concat(branches).Concat(banks).Elements(s_cbc + "Name"), .. branches.Concat(banks).Elements(s_cbc + "ID")], null, s_debit);
            if (mandate == mandates[0])
            {
                LastValue(mandate.Elements(s_cbc + "ID"), debit?.MandateReference, s_mandate);
                LastValue(accounts, debit?.DebitedAccountIdentifier, s_debited);
            }
            else
            {
                Discarded([.. mandate.Elements(s_cbc + "ID")], NullIfBlank(debit?.MandateReference), s_mandate);
                Discarded([.. accounts], NullIfBlank(debit?.DebitedAccountIdentifier), s_debited);
            }
        }

        // The creditor is the first SEPA identifier of the payee or else of the seller. The model keeps the
        // party, too, unless both have one. The reader drops a SEPA identifier of the buyer.
        IEnumerable<XElement> Sepa(XElement? party) => (party?.Elements(s_cac + "PartyIdentification") ?? []).Elements(s_cbc + "ID").Where(IsSepa);
        var seller = root.Elements(s_cac + "AccountingSupplierParty").LastOrDefault()?.Elements(s_cac + "Party").LastOrDefault();
        var buyer = root.Elements(s_cac + "AccountingCustomerParty").LastOrDefault()?.Elements(s_cac + "Party").LastOrDefault();
        XElement[] creditors = [.. Sepa(root.Elements(s_cac + "PayeeParty").LastOrDefault()), .. Sepa(seller)];
        Values(creditors, debit?.CreditorIdentifier, s_creditor, first: true);
        XElement[] dropped = [.. Sepa(buyer)];
        foreach (var id in creditors.Concat(dropped))
        {
            _assessed[id.Attribute("schemeID")!] = new(s_creditor);
        }

        foreach (var id in dropped)
        {
            _assessed[id] = new(new("Buyer.Identifiers", "BT-46"), string.IsNullOrWhiteSpace(id.Value) ? null : ImportEffect.Omitted);
        }
    }

    // Only the XRechnung extension reads third-party payments. In any other document the counts differ and they stay unassessed.
    private void UblThirdPartyPayments(XElement root) =>
        Repeated(root.Elements(s_cac + "PrepaidPayment"), invoice.ThirdPartyPayments, "ThirdPartyPayments", "BG-DEX-09", (element, payment, path) =>
        {
            Value(element, s_cbc + "ID", payment.Type, path + ".Type", "BT-DEX-001");
            var amount = Value(element, s_cbc + "PaidAmount", payment.Amount, path + ".Amount", "BT-DEX-002");
            Attribute(amount, "currencyID", payment.CurrencyCode ?? invoice.CurrencyCode, new(path + ".CurrencyCode", "BT-DEX-002"));
            Value(element, s_cbc + "InstructionID", payment.Description, path + ".Description", "BT-DEX-003");
        });

    // The CII reader keeps an empty value, which does not represent the ones that it displaced.
    private void FirstOfMethods(XElement[] elements, string? value, InvoiceField field)
    {
        Values(elements.Take(1), value, field);
        Discarded([.. elements.Skip(1)], NullIfBlank(value), field);
    }
}
