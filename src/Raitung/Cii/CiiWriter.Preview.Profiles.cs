using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        // These are populated fields excluded by the profile schemas. The writer deliberately
        // does not enforce the schemas, so a restriction need not prevent output or change a value.
        private void Unsupported(object? value, string path, string? term, bool writesTypeCode = false)
        {
            // A typed document reference still emits TypeCode when the identifier is blank.
            if (value is not null && (writesTypeCode || Populated(value)))
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, term), "The selected CII profile does not include this field or group."));
            }
        }

        // The writer delays optional start tags until a child has content. Empty containers
        // therefore cannot introduce unsupported elements. Zero amounts still count.
        private static bool Populated(object? value) => value switch
        {
            null => false,
            string text => !string.IsNullOrWhiteSpace(text),
            Identifier id => Populated(id.Value),
            ExtendedParty p => Populated(p.Name) || Populated(p.TradingName) || Populated(p.RoleCode) || p.Identifiers.Any(id => Populated(id))
                || Populated(p.LegalRegistrationIdentifier) || Populated(p.LegalAddress) || Populated(p.Address) || Populated(p.ElectronicAddress)
                || p.TaxRegistrations.Any(id => Populated(id)) || p.Contacts.Any(c => Populated(c)),
            ExtendedContact c => Populated(c.Name) || Populated(c.DepartmentName) || Populated(c.TypeCode) || Populated(c.Telephone)
                || Populated(c.Fax) || Populated(c.Email),
            Contact c => Populated(c.Name) || Populated(c.DepartmentName) || Populated(c.Telephone) || Populated(c.Email),
            PostalAddress a => Populated(a.Line1) || Populated(a.Line2) || Populated(a.Line3) || Populated(a.City)
                || Populated(a.PostCode) || Populated(a.CountrySubdivision) || Populated(a.CountryCode),
            Delivery d => d.ActualDeliveryDate.HasValue || Populated(d.Name) || Populated(d.LocationIdentifier) || Populated(d.Address)
                || Populated(d.Details.ToExtendedParty()),
            Period p => p.Start.HasValue || p.End.HasValue,
            Payee p => Populated(p.Name) || Populated(p.Identifier) || Populated(p.LegalRegistrationIdentifier) || Populated(p.Details.ToExtendedParty()),
            TaxRepresentative t => Populated(t.Name) || Populated(t.VatIdentifier) || Populated(t.Address),
            DirectDebit d => Populated(d.MandateReference) || Populated(d.CreditorIdentifier) || Populated(d.DebitedAccountIdentifier),
            PaymentCard c => Populated(c.PrimaryAccountNumber) || Populated(c.HolderName),
            CreditTransfer t => Populated(t.Iban) || Populated(t.ProprietaryId) || Populated(t.AccountName) || Populated(t.ServiceProviderIdentifier),
            ProjectReference p => Populated(p.Id) || Populated(p.Name),
            Note n => Populated(n.Text) || Populated(n.SubjectCode),
            ItemClassification c => Populated(c.Code),
            ItemProperty p => Populated(p.Name) || Populated(p.Value) || Populated(p.TypeCode) || p.Measure.HasValue,
            _ => true,
        };

        private void UnsupportedList<T>(ValueList<T> items, string prefix, string term)
        {
            for (var i = 0; i < items.Count; i++)
            {
                Unsupported(items[i], At(prefix, i), term);
            }
        }

        private void ProfileRestrictions()
        {
            if (_profile is null)
            {
                _findings.Add(new(ExportEffect.Unassessed, new("SpecificationIdentifier", "BT-24"), "No CII profile is registered for this identifier."));
                return;
            }

            var minimum = _profile == InvoiceProfiles.Minimum;
            if (!minimum && _profile != InvoiceProfiles.BasicWl && _profile != InvoiceProfiles.Basic)
            {
                return;
            }

            if (_profile == InvoiceProfiles.Basic)
            {
                for (var i = 0; i < invoice.Lines.Count; i++)
                {
                    var prefix = At("Lines", i);
                    var line = invoice.Lines[i];
                    Unsupported(line.PurchaseOrderLineReference, prefix + ".PurchaseOrderLineReference", "BT-132");
                    Unsupported(line.BuyerAccountingReference, prefix + ".BuyerAccountingReference", "BT-133");
                    Unsupported(line.ObjectIdentifier, prefix + ".ObjectIdentifier", "BT-128", writesTypeCode: true);
                    Unsupported(line.Item.Description, prefix + ".Item.Description", "BT-154");
                    Unsupported(line.Item.SellerIdentifier, prefix + ".Item.SellerIdentifier", "BT-155");
                    Unsupported(line.Item.BuyerIdentifier, prefix + ".Item.BuyerIdentifier", "BT-156");
                    Unsupported(line.Item.OriginCountryCode, prefix + ".Item.OriginCountryCode", "BT-159");
                    UnsupportedList(line.Item.Classifications, prefix + ".Item.Classifications", "BT-158");
                    UnsupportedList(line.Item.Properties, prefix + ".Item.Properties", "BG-32");
                }
            }
            else
            {
                UnsupportedList(invoice.Lines, "Lines", "BG-25");
            }

            LimitedParty(invoice.Seller, "Seller", seller: true, minimum);
            LimitedParty(invoice.Buyer, "Buyer", seller: false, minimum);
            Unsupported(invoice.Project, "Project", "BT-11");
            Unsupported(invoice.SalesOrderReference, "SalesOrderReference", "BT-14");
            Unsupported(invoice.ReceivingAdviceReference, "ReceivingAdviceReference", "BT-15");
            Unsupported(invoice.TenderOrLotReference, "TenderOrLotReference", "BT-17", writesTypeCode: true);
            Unsupported(invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18", writesTypeCode: true);
            UnsupportedList(invoice.SupportingDocuments, "SupportingDocuments", "BG-24");
            Unsupported(invoice.VatPointDate, "VatPointDate", "BT-7");
            Unsupported(invoice.Totals.RoundingAmount, "Totals.RoundingAmount", "BT-114");

            if (minimum)
            {
                MinimumRestrictions();
            }
            else if (invoice.PaymentInstructions is { } payment)
            {
                Unsupported(payment.TypeText, "PaymentInstructions.TypeText", "BT-82");
                Unsupported(payment.Card, "PaymentInstructions.Card", "BG-18");
                for (var i = 0; i < payment.CreditTransfers.Count; i++)
                {
                    var transfer = payment.CreditTransfers[i];
                    var prefix = At("PaymentInstructions.CreditTransfers", i);
                    Unsupported(transfer.AccountName, prefix + ".AccountName", "BT-85");
                    Unsupported(transfer.ServiceProviderIdentifier, prefix + ".ServiceProviderIdentifier", "BT-86");
                }
            }
        }

        private void LimitedParty(Party party, string path, bool seller, bool minimum)
        {
            Unsupported(party.AdditionalLegalInformation, path + ".AdditionalLegalInformation", seller ? "BT-33" : null);
            Unsupported(party.Contact, path + ".Contact", seller ? "BG-6" : "BG-9");

            if (!minimum)
            {
                return;
            }

            Unsupported(party.TradingName, path + ".TradingName", seller ? "BT-28" : "BT-45");
            UnsupportedList(party.Identifiers, path + ".Identifiers", seller ? "BT-29" : "BT-46");
            Unsupported(party.ElectronicAddress, path + ".ElectronicAddress", seller ? "BT-34" : "BT-49");
            if (party.Address is { } address)
            {
                Unsupported(address.Line1, path + ".Address.Line1", seller ? "BT-35" : "BT-50");
                Unsupported(address.Line2, path + ".Address.Line2", seller ? "BT-36" : "BT-51");
                Unsupported(address.Line3, path + ".Address.Line3", seller ? "BT-162" : "BT-163");
                Unsupported(address.City, path + ".Address.City", seller ? "BT-37" : "BT-52");
                Unsupported(address.PostCode, path + ".Address.PostCode", seller ? "BT-38" : "BT-53");
                Unsupported(address.CountrySubdivision, path + ".Address.CountrySubdivision", seller ? "BT-39" : "BT-54");
            }
        }

        private void MinimumRestrictions()
        {
            UnsupportedList(invoice.Notes, "Notes", "BG-1");
            Unsupported(invoice.ContractReference, "ContractReference", "BT-12");
            Unsupported(invoice.DespatchAdviceReference, "DespatchAdviceReference", "BT-16");
            Unsupported(invoice.BuyerAccountingReference, "BuyerAccountingReference", "BT-19");
            Unsupported(invoice.PaymentTerms, "PaymentTerms", "BT-20");
            Unsupported(invoice.PaymentDueDate, "PaymentDueDate", "BT-9");
            Unsupported(invoice.Payee, "Payee", "BG-10");
            Unsupported(invoice.TaxRepresentative, "TaxRepresentative", "BG-11");
            Unsupported(invoice.Delivery, "Delivery", "BG-13");
            Unsupported(invoice.InvoicingPeriod, "InvoicingPeriod", "BG-14");

            if (invoice.PaymentInstructions is { } payment)
            {
                Unsupported(payment.TypeCode, "PaymentInstructions.TypeCode", "BT-81");
                Unsupported(payment.TypeText, "PaymentInstructions.TypeText", "BT-82");
                Unsupported(payment.RemittanceInformation, "PaymentInstructions.RemittanceInformation", "BT-83");
                UnsupportedList(payment.CreditTransfers, "PaymentInstructions.CreditTransfers", "BG-17");
                Unsupported(payment.Card, "PaymentInstructions.Card", "BG-18");
                Unsupported(payment.DirectDebit, "PaymentInstructions.DirectDebit", "BG-19");
            }

            Unsupported(invoice.VatAccountingCurrencyCode, "VatAccountingCurrencyCode", "BT-6");
            Unsupported(invoice.VatPointDateCode, "VatPointDateCode", "BT-8");
            UnsupportedList(invoice.Allowances, "Allowances", "BG-20");
            UnsupportedList(invoice.Charges, "Charges", "BG-21");
            UnsupportedList(invoice.VatBreakdown, "VatBreakdown", "BG-23");
            Unsupported(invoice.Totals.PrepaidAmount, "Totals.PrepaidAmount", "BT-113");
        }
    }
}
