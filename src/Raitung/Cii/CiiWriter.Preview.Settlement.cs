namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private void Parties()
        {
            Party(invoice.Invoicee, "Invoicee", ExtendedPartyTerms.Invoicee);
            Party(invoice.Payer, "Payer", ExtendedPartyTerms.Payer);
            Extended(invoice.InvoiceIssuerReference, "InvoiceIssuerReference", "BT-X-204");
            Blank(invoice.InvoiceIssuerReference, "InvoiceIssuerReference", "BT-X-204");
            if (invoice.Payee is { Details: { } payee })
            {
                Extended(payee, "Payee.Details", "BG-10");
                Details(payee.ToExtendedParty(), "Payee", ".Identifier", invoice.Payee.Identifier, "BT-60", ExtendedPartyTerms.Payee);
            }

            if (invoice.Delivery is { Details: { } delivery })
            {
                Extended(delivery, "Delivery.Details", "BG-13");
                Details(delivery.ToExtendedParty(), "Delivery", ".LocationIdentifier", invoice.Delivery.LocationIdentifier, "BT-71", ExtendedPartyTerms.Delivery);
            }
        }

        private void Party(ExtendedParty? party, string path, ExtendedPartyTerms terms)
        {
            if (party is null)
            {
                return;
            }

            Extended(party, path, terms.Group);
            if (!Populated(party))
            {
                Omit(path, terms.Group, "An empty party is omitted.");
                return;
            }

            Identifiers(party.Identifiers, path + ".Identifiers", terms.Identifier);
            Blank(party.Name, path + ".Name", ExtendedPartyTerms.Term(terms.Name));
            Details(party, path, terms);
        }

        private void Details(ExtendedParty details, string path, string first, Identifier? identifier, string term, ExtendedPartyTerms terms)
        {
            if (!Populated(details))
            {
                Omit(path + ".Details", terms.Group, "Empty details are omitted.");
                return;
            }

            // The first identifier that is written is the one of EN 16931. CII writes those without a scheme first.
            var main = path + first;
            var additional = path + ".Details.AdditionalIdentifiers";
            var sources = new[] { (Id: identifier, Path: main) }.Concat(details.Identifiers.Select((id, i) => (Id: (Identifier?)id, Path: At(additional, i)))).ToArray();
            var written = sources.Where(s => Populated(s.Id)).OrderBy(s => s.Id!.SchemeId is not null).Select(s => s.Path).ToList();
            foreach (var (id, source) in sources)
            {
                var position = written.IndexOf(source);
                var target = position <= 0 ? main : At(additional, position - 1);
                if (source != main)
                {
                    Trimmed(id, source, target, term);
                }

                if (position >= 0 && target != source)
                {
                    Normalize(source, term, target, "CII writes local identifiers before global identifiers and leaves out empty ones.");
                }
            }

            Details(details, path + ".Details", terms);
        }

        private void Details(ExtendedParty party, string path, ExtendedPartyTerms terms)
        {
            Trimmed(party.LegalRegistrationIdentifier, path + ".LegalRegistrationIdentifier", path + ".LegalRegistrationIdentifier", ExtendedPartyTerms.Term(terms.LegalId));
            Address(party.Address, path + ".Address", terms.Group, terms.Address);
            Blank(party.TradingName, path + ".TradingName", ExtendedPartyTerms.Term(terms.TradingName));
            Trimmed(party.RoleCode, path, path, ".RoleCode", ExtendedPartyTerms.Term(terms.Role));
            Address(party.LegalAddress, path + ".LegalAddress", terms.Group, terms.LegalAddress);
            Trimmed(party.ElectronicAddress, path + ".ElectronicAddress", path + ".ElectronicAddress", ExtendedPartyTerms.Term(terms.ElectronicAddress));
            var written = 0;
            for (var i = 0; i < party.TaxRegistrations.Count; i++)
            {
                var registration = party.TaxRegistrations[i];
                var target = At(path + ".TaxRegistrations", written);
                Trimmed(registration, At(path + ".TaxRegistrations", i), target, ExtendedPartyTerms.Term(terms.TaxRegistration));
                written += Populated(registration) ? 1 : 0;
            }

            written = 0;
            for (var i = 0; i < party.Contacts.Count; i++)
            {
                var contact = party.Contacts[i];
                var prefix = At(path + ".Contacts", i);
                if (!Populated(contact))
                {
                    Omit(prefix, terms.Group, "An empty contact is omitted. The contacts after it move up.");
                    continue;
                }

                var target = At(path + ".Contacts", written++);
                Blank(contact.Name, prefix + ".Name", terms.Contact(0));
                Blank(contact.DepartmentName, prefix + ".DepartmentName", terms.Contact(1));
                Trimmed(contact.TypeCode, prefix, target, ".TypeCode", ExtendedPartyTerms.Term(terms.ContactType));
                Blank(contact.Telephone, prefix + ".Telephone", terms.Contact(2));
                Blank(contact.Fax, prefix + ".Fax", terms.Contact(3));
                Trimmed(contact.Email, prefix, target, ".Email", terms.Contact(4));
            }
        }

        private void Address(PostalAddress? address, string path, string group, int first)
        {
            if (address is not null && !Populated(address))
            {
                Omit(path, group, "An empty address is omitted.");
                return;
            }

            foreach (var (property, term, value) in ExtendedPartyTerms.AddressParts(address, first))
            {
                if (property is "PostCode" or "CountryCode")
                {
                    // Reading an address without a country gives an empty code.
                    Trimmed(value?.Length == 0 && property == "CountryCode" ? null : value, path, path, "." + property, term);
                }
                else
                {
                    Blank(value, path + "." + property, term);
                }
            }
        }

        private void Trimmed(Identifier? id, string path, string target, string term)
        {
            if (id is null)
            {
                return;
            }

            if (!Populated(id))
            {
                Omit(path, term, "An identifier without content is omitted with its scheme. Those after it in a list move up.");
                return;
            }

            Trimmed(id.Value, path, target, ".Value", term);
            Trimmed(id.SchemeId, path, target, ".SchemeId", term);
        }

        private void Exchange()
        {
            const string path = "CurrencyExchange";
            if (invoice.CurrencyExchange is not { } exchange)
            {
                return;
            }

            Extended(exchange, path, "BG-X-41");
            Currency(exchange.SourceCurrencyCode, ".SourceCurrencyCode", "BT-X-258");
            Currency(exchange.TargetCurrencyCode, ".TargetCurrencyCode", "BT-X-259");

            void Currency(string code, string property, string term)
            {
                if (Populated(code))
                {
                    Trimmed(code, path, path, property, term);
                }
                else
                {
                    Invalid(path + property, term, "The exchange record needs both currencies.");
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
