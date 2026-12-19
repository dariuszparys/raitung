using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        // These are populated fields excluded by the profile schemas. The writer deliberately
        // does not enforce the schemas, so a restriction need not prevent output or change a value.
        private void Unsupported(object? value, string path, string? term)
        {
            if (value is not null && (value is not string text || !string.IsNullOrWhiteSpace(text)))
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, term), "The selected CII profile does not include this field or group."));
            }
        }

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
                    Unsupported(line.ObjectIdentifier, prefix + ".ObjectIdentifier", "BT-128");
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
            Unsupported(invoice.TenderOrLotReference, "TenderOrLotReference", "BT-17");
            Unsupported(invoice.InvoicedObjectIdentifier, "InvoicedObjectIdentifier", "BT-18");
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
            if (party.Contact is { } contact && (!string.IsNullOrWhiteSpace(contact.Name) || !string.IsNullOrWhiteSpace(contact.DepartmentName)
                || !string.IsNullOrWhiteSpace(contact.Telephone) || !string.IsNullOrWhiteSpace(contact.Email)))
            {
                Unsupported(contact, path + ".Contact", seller ? "BG-6" : "BG-9");
            }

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
            if (invoice.Delivery is { } delivery && (delivery.ActualDeliveryDate.HasValue || delivery.LocationIdentifier is not null
                || delivery.Address is not null || !string.IsNullOrWhiteSpace(delivery.Name)))
            {
                Unsupported(delivery, "Delivery", "BG-13");
            }

            if (invoice.InvoicingPeriod is { } period && (period.Start.HasValue || period.End.HasValue))
            {
                Unsupported(period, "InvoicingPeriod", "BG-14");
            }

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
