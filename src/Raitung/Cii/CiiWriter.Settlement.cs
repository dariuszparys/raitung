namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Writer
    {
        private void AdvancePayment(AdvancePayment advance)
        {
            RequireExtended("BG-X-45");
            Start("SpecifiedAdvancePayment");
            Amount("PaidAmount", advance.Amount);
            if (advance.ReceivedDate is { } received)
            {
                FormattedDate("FormattedReceivedDateTime", received);
            }

            foreach (var tax in advance.Taxes)
            {
                Start("IncludedTradeTax");
                Amount("CalculatedAmount", tax.TaxAmount);
                Text("TypeCode", tax.TypeCode);
                Text("ExemptionReason", tax.ExemptionReason);
                Text("CategoryCode", tax.CategoryCode);
                Text("ExemptionReasonCode", tax.ExemptionReasonCode);
                Decimal("RateApplicablePercent", tax.Rate);
                End();
            }

            if (advance.Invoice is { } invoice)
            {
                Start("InvoiceSpecifiedReferencedDocument");
                Text("IssuerAssignedID", invoice.Number);
                Text("TypeCode", invoice.TypeCode);
                if (invoice.IssueDate is { } issued)
                {
                    FormattedDate("FormattedIssueDateTime", issued);
                }

                End();
            }

            End();
        }

        private void ExtendedParty(string name, ExtendedParty party)
        {
            Start(name);
            PartyIdentifiers(party.Identifiers);
            Text("Name", party.Name);
            Text("RoleCode", party.RoleCode);
            Start("SpecifiedLegalOrganization");
            Id("ID", party.LegalRegistrationIdentifier);
            Text("TradingBusinessName", party.TradingName);
            Address(party.LegalAddress);
            End();
            foreach (var contact in party.Contacts)
            {
                Start("DefinedTradeContact");
                Text("PersonName", contact.Name);
                Text("DepartmentName", contact.DepartmentName);
                Text("TypeCode", contact.TypeCode);
                Communication("TelephoneUniversalCommunication", "CompleteNumber", contact.Telephone);
                Communication("FaxUniversalCommunication", "CompleteNumber", contact.Fax);
                Communication("EmailURIUniversalCommunication", "URIID", contact.Email);
                End();
            }

            Address(party.Address);
            Start("URIUniversalCommunication");
            Id("URIID", party.ElectronicAddress);
            End();
            foreach (var registration in party.TaxRegistrations)
            {
                Start("SpecifiedTaxRegistration");
                Id("ID", registration);
                End();
            }

            End();
        }

        private void Communication(string name, string child, string? value)
        {
            Start(name);
            Text(child, value);
            End();
        }

        private void CharacteristicCode(ItemProperty property)
        {
            if (string.IsNullOrWhiteSpace(property.TypeCode))
            {
                return;
            }

            RequireExtended("BT-X-11");
            Start("TypeCode");
            if (!string.IsNullOrWhiteSpace(property.TypeCodeListId))
            {
                RequireExtended("BT-X-11-1", requires110: true);
                Attribute("listID", property.TypeCodeListId);
            }

            Content(property.TypeCode);
            End();
        }

        private void Component(ItemComponent component)
        {
            Start("IncludedReferencedProduct");
            Text("ID", component.Id);
            foreach (var id in component.StandardIdentifiers)
            {
                Id("GlobalID", id);
            }

            Text("SellerAssignedID", component.SellerIdentifier);
            Text("BuyerAssignedID", component.BuyerIdentifier);
            Text("IndustryAssignedID", component.IndustryIdentifier);
            Text("Name", component.Name);
            Text("Description", component.Description);
            if (component.Quantity is { } quantity)
            {
                Quantity("UnitQuantity", quantity, component.UnitCode);
            }

            End();
        }

        private void ObjectReference(Identifier id, string typeCode)
        {
            Start("AdditionalReferencedDocument");
            Text("IssuerAssignedID", id.Value);
            Text("TypeCode", typeCode);
            Text("ReferenceTypeCode", id.SchemeId);
            End();
        }

        private void Quotation(string? id, string? lineId, DateOnly? issued)
        {
            Start("QuotationReferencedDocument");
            Text("IssuerAssignedID", id);
            Text("LineID", lineId);
            if (issued is { } date)
            {
                FormattedDate("FormattedIssueDateTime", date);
            }

            End();
        }

        private void FormattedDate(string name, DateOnly date)
        {
            Start(name);
            Start("qdt", "DateTimeString", Qdt);
            Attribute("format", CiiFormat.DateFormatCode);
            Content(CiiFormat.Date(date));
            End();
            End();
        }
    }
}
