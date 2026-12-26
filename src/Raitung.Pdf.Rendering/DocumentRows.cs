using Raitung.CodeLists;

namespace Raitung.Pdf.Rendering;

internal static partial class InvoiceDisplayMapper
{
    private static void AddDocumentRows(DisplayBuilder root, Invoice invoice)
    {
        root.Text("Number", "Belegnummer", "Document number", invoice.Number, required: true);
        root.Date("IssueDate", "Rechnungsdatum", "Issue date", invoice.IssueDate);
        root.Date("VatPointDate", "Steuerdatum", "VAT point date", invoice.VatPointDate);
        root.Text("VatPointDateCode", "Steuerdatumscode", "VAT point date code", invoice.VatPointDateCode);
        root.Text("BuyerReference", "Käuferreferenz", "Buyer reference", invoice.BuyerReference);
        if (invoice.Project is { } project)
        {
            var row = root.Group("Project", "Projekt", "Project");
            row.Text("Id", "Projektnummer", "Project reference", project.Id, required: true);
            row.Text("Name", "Projektname", "Project name", project.Name);
        }

        root.Text("ContractReference", "Vertragsnummer", "Contract reference", invoice.ContractReference);
        root.Text("PurchaseOrderReference", "Bestellnummer", "Purchase order reference", invoice.PurchaseOrderReference);
        root.Text("SalesOrderReference", "Auftragsnummer", "Sales order reference", invoice.SalesOrderReference);
        root.Text("ReceivingAdviceReference", "Wareneingangsreferenz", "Receiving advice reference", invoice.ReceivingAdviceReference);
        root.Text("DespatchAdviceReference", "Lieferscheinnummer", "Despatch advice reference", invoice.DespatchAdviceReference);
        root.Text("TenderOrLotReference", "Ausschreibungs- oder Losnummer", "Tender or lot reference", invoice.TenderOrLotReference);
        root.Identifier("InvoicedObjectIdentifier", "Kennung des Abrechnungsobjekts", "Invoiced object identifier", invoice.InvoicedObjectIdentifier);
        for (var i = 0; i < invoice.AdditionalInvoicedObjectIdentifiers.Count; i++)
        {
            root.Identifier(FormattableString.Invariant($"AdditionalInvoicedObjectIdentifiers[{i}]"), "Kennung des Abrechnungsobjekts",
                "Invoiced object identifier", invoice.AdditionalInvoicedObjectIdentifiers[i]);
        }

        root.Text("BuyerAccountingReference", "Buchungsreferenz des Käufers", "Buyer accounting reference", invoice.BuyerAccountingReference);
        for (var i = 0; i < invoice.PrecedingInvoices.Count; i++)
        {
            var reference = invoice.PrecedingInvoices[i];
            var row = root.GroupAt("PrecedingInvoices", i, "Vorausgegangene Rechnung", "Preceding invoice");
            row.Text("Number", "Rechnungsnummer", "Invoice number", reference.Number, required: true);
            row.Date("IssueDate", "Rechnungsdatum", "Issue date", reference.IssueDate);
        }

        for (var i = 0; i < invoice.Notes.Count; i++)
        {
            var note = invoice.Notes[i];
            var row = root.GroupAt("Notes", i, "Rechnungshinweis", "Invoice note");
            row.Text("SubjectCode", "Betreffcode", "Subject code", note.SubjectCode);
            row.Text("Text", "Hinweis", "Note", note.Text, required: true);
        }

        for (var i = 0; i < invoice.SupportingDocuments.Count; i++)
        {
            var document = invoice.SupportingDocuments[i];
            var row = root.GroupAt("SupportingDocuments", i, "Beleg", "Supporting document");
            row.Text("Reference", "Belegreferenz", "Document reference", document.Reference, required: true);
            row.Text("Description", "Beschreibung", "Description", document.Description);
            row.Text("ExternalLocation", "Dokumentenadresse", "Document location", document.ExternalLocation);
            row.Text("Attachment.FileName", "Dateiname", "File name", document.Attachment?.FileName, required: document.Attachment is not null);
        }

        var requiresVatIdentifiers = invoice.Lines.Any(line => line.VatCategoryCode == VatCategoryCodes.IntraCommunitySupply)
            || invoice.Allowances.Any(allowance => allowance.VatCategoryCode == VatCategoryCodes.IntraCommunitySupply)
            || invoice.Charges.Any(charge => charge.VatCategoryCode == VatCategoryCodes.IntraCommunitySupply);
        AddParty(root, invoice.Seller, seller: true, requireVatIdentifier: requiresVatIdentifiers && invoice.TaxRepresentative is null);
        AddParty(root, invoice.Buyer, seller: false, requireVatIdentifier: requiresVatIdentifiers);
        if (invoice.TaxRepresentative is { } representative)
        {
            var row = root.Group("TaxRepresentative", "Steuervertreter", "Tax representative");
            row.Text("Name", "Name", "Name", representative.Name, required: true);
            row.Text("VatIdentifier", "USt-IdNr.", "VAT identifier", representative.VatIdentifier, required: true);
            AddAddress(row, representative.Address, required: true);
        }

        // An intra-community supply identifies the destination country and either delivery date or service period.
        bool intraCommunity = invoice.VatBreakdown.Any(vat => vat.CategoryCode == VatCategoryCodes.IntraCommunitySupply);
        if (invoice.Delivery is not null || intraCommunity)
        {
            var delivery = invoice.Delivery;
            var row = root.Group("Delivery", "Lieferung", "Delivery");
            row.Text("Name", "Warenempfänger", "Deliver to", delivery?.Name);
            row.Identifier("LocationIdentifier", "Lieferortkennung", "Delivery location identifier", delivery?.LocationIdentifier);
            row.Date("ActualDeliveryDate", "Lieferdatum", "Delivery date", delivery?.ActualDeliveryDate,
                required: intraCommunity && invoice.InvoicingPeriod is null);
            AddAddress(row, delivery?.Address, required: intraCommunity);
        }

        if (invoice.InvoicingPeriod is { } period)
        {
            var row = root.Group("InvoicingPeriod", "Leistungszeitraum", "Invoicing period");
            row.Date("Start", "Beginn", "From", period.Start, required: period.End is null);
            row.Date("End", "Ende", "To", period.End);
        }
    }

    private static void AddParty(DisplayBuilder root, Party? party, bool seller, bool requireVatIdentifier)
    {
        var property = seller ? "Seller" : "Buyer";
        if (party is null)
        {
            root.Missing(property);
            return;
        }

        var row = root.Group(property, seller ? "Verkäufer" : "Käufer", property);
        row.Text("Name", "Name", "Name", party.Name, required: true);
        AddAddress(row, party.Address, required: true);
        row.Text("TradingName", "Handelsname", "Trading name", party.TradingName);
        for (var i = 0; i < party.Identifiers.Count; i++)
        {
            row.Identifier(FormattableString.Invariant($"Identifiers[{i}]"), "Kennung", "Identifier", party.Identifiers[i]);
        }

        row.Identifier("LegalRegistrationIdentifier", "Registernummer", "Legal registration identifier", party.LegalRegistrationIdentifier);
        row.Text("VatIdentifier", "USt-IdNr.", "VAT identifier", party.VatIdentifier,
            required: requireVatIdentifier || (seller && party.Identifiers.Count == 0 && party.LegalRegistrationIdentifier is null));
        if (seller)
        {
            row.Text("TaxRegistrationIdentifier", "Steuernummer", "Tax registration identifier", party.TaxRegistrationIdentifier);
            row.Text("TaxRegistrationSchemeId", "Art der Steuernummer", "Tax registration scheme", party.TaxRegistrationSchemeId);
            row.Text("AdditionalLegalInformation", "Rechtliche Angaben", "Additional legal information", party.AdditionalLegalInformation);
        }

        row.Identifier("ElectronicAddress", "Elektronische Adresse", "Electronic address", party.ElectronicAddress);
        if (party.ElectronicAddress is { } address && string.IsNullOrWhiteSpace(address.SchemeId))
        {
            row.Missing("ElectronicAddress.SchemeId");
        }

        if (party.Contact is { } contact)
        {
            var details = row.Group("Contact", "Kontakt", "Contact");
            details.Text("Name", "Ansprechpartner", "Contact name", contact.Name);
            details.Text("DepartmentName", "Abteilung", "Department", contact.DepartmentName);
            details.Text("Telephone", "Telefon", "Phone", contact.Telephone);
            details.Text("Email", "E-Mail", "Email", contact.Email);
        }
    }

    private static void AddAddress(DisplayBuilder owner, PostalAddress? address, bool required)
    {
        if (address is null)
        {
            if (required)
            {
                owner.Missing("Address");
            }

            return;
        }

        var row = owner.Group("Address", "Anschrift", "Address");
        row.Text("Line1", "Adresszeile 1", "Address line 1", address.Line1);
        row.Text("Line2", "Adresszeile 2", "Address line 2", address.Line2);
        row.Text("Line3", "Adresszeile 3", "Address line 3", address.Line3);
        row.Text("PostCode", "Postleitzahl", "Postal code", address.PostCode);
        row.Text("City", "Ort", "City", address.City);
        row.Text("CountrySubdivision", "Region", "Region", address.CountrySubdivision);
        row.Text("CountryCode", "Land", "Country", address.CountryCode, required: true);
    }

    private static void AddPaymentRows(DisplayBuilder root, Invoice invoice)
    {
        if (invoice.Payee is { } payee)
        {
            var row = root.Group("Payee", "Zahlungsempfänger", "Payee");
            row.Text("Name", "Name", "Name", payee.Name, required: true);
            row.Identifier("Identifier", "Kennung", "Identifier", payee.Identifier);
            row.Identifier("LegalRegistrationIdentifier", "Registernummer", "Legal registration identifier", payee.LegalRegistrationIdentifier);
        }

        root.Date("PaymentDueDate", "Fälligkeitsdatum", "Payment due date", invoice.PaymentDueDate);
        root.Text("PaymentTerms", "Zahlungsbedingungen", "Payment terms", invoice.PaymentTerms);
        if (invoice.PaymentInstructions is not { } payment)
        {
            return;
        }

        var instructions = root.Group("PaymentInstructions", "Zahlungsanweisungen", "Payment instructions");
        // CII carries remittance information, creditor ID and mandate outside the payment means group.
        var requiresMeans = payment.CreditTransfers.Count > 0 || payment.Card is not null ||
            payment.DirectDebit?.DebitedAccountIdentifier is not null || payment.TypeText is not null;
        instructions.Text("TypeCode", "Zahlungsartcode", "Payment means code", payment.TypeCode, required: requiresMeans);
        instructions.Text("TypeText", "Zahlungsart", "Payment means", payment.TypeText);
        instructions.Text("RemittanceInformation", "Verwendungszweck", "Remittance reference", payment.RemittanceInformation);
        if (payment.CreditTransfers.Count == 0 && payment.TypeCode is PaymentMeansCodes.CreditTransfer or PaymentMeansCodes.SepaCreditTransfer)
        {
            instructions.Missing("CreditTransfers");
        }

        for (var i = 0; i < payment.CreditTransfers.Count; i++)
        {
            var transfer = payment.CreditTransfers[i];
            var account = instructions.GroupAt("CreditTransfers", i, "Zahlungskonto", "Payment account");
            account.Text("Iban", "IBAN", "IBAN", transfer.Iban, required: string.IsNullOrWhiteSpace(transfer.ProprietaryId));
            account.Text("ProprietaryId", "Kontokennung", "Account identifier", transfer.ProprietaryId);
            account.Text("AccountName", "Kontobezeichnung", "Account name", transfer.AccountName);
            account.Text("ServiceProviderIdentifier", "BIC", "BIC", transfer.ServiceProviderIdentifier);
        }

        if (payment.Card is { } card)
        {
            var row = instructions.Group("Card", "Zahlungskarte", "Payment card");
            row.CardNumber(card.PrimaryAccountNumber);
            row.Text("HolderName", "Karteninhaber", "Cardholder", card.HolderName);
            row.Text("NetworkId", "Kartennetzwerk", "Card network", card.NetworkId);
        }

        if (payment.DirectDebit is { } debit)
        {
            var row = instructions.Group("DirectDebit", "Lastschrift", "Direct debit");
            row.Text("MandateReference", "Mandatsreferenz", "Mandate reference", debit.MandateReference);
            row.Text("CreditorIdentifier", "Gläubiger-ID", "Creditor identifier", debit.CreditorIdentifier);
            row.Text("DebitedAccountIdentifier", "Belastetes Konto", "Debited account", debit.DebitedAccountIdentifier);
        }
    }
}
