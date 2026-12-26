namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private void Parties()
        {
            if (invoice.Invoicee is { } invoicee)
            {
                Extended(invoicee, "Invoicee", "BG-X-36");
                if (invoicee == new TradeParty())
                {
                    Omit("Invoicee", "BG-X-36", "An empty party is omitted.");
                }

                TradeParty(invoicee, "Invoicee", TradePartyTerms.Invoicee);
            }
        }

        private void TradeParty(TradeParty party, string path, TradePartyTerms terms)
        {
            Identifiers(party.Identifiers, path + ".Identifiers", terms.Identifier);
            Blank(party.Name, path + ".Name", TradePartyTerms.Term(terms.Name));
            Blank(party.LegalRegistrationIdentifier?.Value, path + ".LegalRegistrationIdentifier", TradePartyTerms.Term(terms.LegalId));
            Blank(party.Address, path + ".Address", terms.Address);
            Blank(party.TradingName, path + ".TradingName", TradePartyTerms.Term(terms.TradingName));
            Blank(party.RoleCode, path + ".RoleCode", TradePartyTerms.Term(terms.Role));
            Blank(party.LegalAddress, path + ".LegalAddress", terms.LegalAddress);
            Blank(party.ElectronicAddress?.Value, path + ".ElectronicAddress", TradePartyTerms.Term(terms.ElectronicAddress));
            for (var i = 0; i < party.TaxRegistrations.Count; i++)
            {
                Blank(party.TaxRegistrations[i].Value, At(path + ".TaxRegistrations", i), TradePartyTerms.Term(terms.TaxRegistration));
            }

            for (var i = 0; i < party.Contacts.Count; i++)
            {
                var contact = party.Contacts[i];
                var prefix = At(path + ".Contacts", i);
                if (!Populated(contact.Name) && !Populated(contact.DepartmentName) && !Populated(contact.TypeCode)
                    && !Populated(contact.Telephone) && !Populated(contact.Fax) && !Populated(contact.Email))
                {
                    Omit(prefix, terms.Group, "An empty contact is omitted. The contacts after it move up.");
                    continue;
                }

                Blank(contact.Name, prefix + ".Name", terms.Contact(0));
                Blank(contact.DepartmentName, prefix + ".DepartmentName", terms.Contact(1));
                Blank(contact.TypeCode, prefix + ".TypeCode", TradePartyTerms.Term(terms.ContactType));
                Blank(contact.Telephone, prefix + ".Telephone", terms.Contact(2));
                Blank(contact.Fax, prefix + ".Fax", terms.Contact(3));
                Blank(contact.Email, prefix + ".Email", terms.Contact(4));
            }
        }

        private void Blank(PostalAddress? address, string path, int first)
        {
            foreach (var (property, term, value) in TradePartyTerms.AddressParts(address, first))
            {
                // Reading an address without a country gives an empty code.
                if (property != "CountryCode")
                {
                    Blank(value, path + "." + property, term);
                }
            }
        }

        private void Advances()
        {
            for (var i = 0; i < invoice.AdvancePayments.Count; i++)
            {
                var advance = invoice.AdvancePayments[i];
                var path = At("AdvancePayments", i);
                Extended(advance, path, "BG-X-45");
                var written = 0;
                for (var j = 0; j < advance.Taxes.Count; j++)
                {
                    var tax = advance.Taxes[j];
                    var field = At(path + ".Taxes", j);
                    if (tax.TaxAmount is null && tax.Rate is null && !Populated(tax.TypeCode) && !Populated(tax.CategoryCode)
                        && !Populated(tax.ExemptionReason) && !Populated(tax.ExemptionReasonCode))
                    {
                        Omit(field, "BG-X-46", "An empty tax is omitted. The taxes after it move up.");
                        continue;
                    }

                    var target = At(path + ".Taxes", written++);
                    Trimmed(tax.TypeCode, field, target, ".TypeCode", "BT-X-294");
                    Blank(tax.ExemptionReason, field + ".ExemptionReason", "BT-X-295");
                    Trimmed(tax.CategoryCode, field, target, ".CategoryCode", "BT-X-296");
                    Trimmed(tax.ExemptionReasonCode, field, target, ".ExemptionReasonCode", "BT-X-297");
                }

                var reference = path + ".Invoice";
                if (advance.Invoice is { IssueDate: null, Number: null, TypeCode: null })
                {
                    Omit(reference, "BG-X-45", "An empty invoice reference is omitted.");
                }

                Trimmed(advance.Invoice?.Number, reference, reference, ".Number", "BT-X-558");
                Trimmed(advance.Invoice?.TypeCode, reference, reference, ".TypeCode", "BT-X-559");
            }
        }

        /// <summary>Reports a value that is written blank or read back without its outer spaces.</summary>
        private void Trimmed(string? value, string path, string target, string property, string term)
        {
            Blank(value, path + property, term);
            if (Populated(value) && value != value!.Trim())
            {
                Normalize(path + property, term, target + property, "Reading trims the value.");
            }
        }
    }
}
