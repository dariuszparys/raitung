namespace Raitung;

public static partial class InvoiceComparer
{
    private static void CompareInvoice(Scope s, Invoice a, Invoice b)
    {
        s.Value("Number", "BT-1", a.Number, b.Number);
        s.Value("IssueDate", "BT-2", a.IssueDate, b.IssueDate);
        s.Value("TypeCode", "BT-3", a.TypeCode, b.TypeCode);
        s.Value("CurrencyCode", "BT-5", a.CurrencyCode, b.CurrencyCode);
        s.Value("VatAccountingCurrencyCode", "BT-6", a.VatAccountingCurrencyCode, b.VatAccountingCurrencyCode);
        s.Value("VatPointDate", "BT-7", a.VatPointDate, b.VatPointDate);
        s.Value("VatPointDateCode", "BT-8", a.VatPointDateCode, b.VatPointDateCode);
        s.Value("PaymentDueDate", "BT-9", a.PaymentDueDate, b.PaymentDueDate);
        s.Value("BuyerReference", "BT-10", a.BuyerReference, b.BuyerReference);
        s.Value("Project.Id", "BT-11", a.Project?.Id, b.Project?.Id);
        s.Value("Project.Name", null, a.Project?.Name, b.Project?.Name);
        s.Value("ContractReference", "BT-12", a.ContractReference, b.ContractReference);
        s.Value("PurchaseOrderReference", "BT-13", a.PurchaseOrderReference, b.PurchaseOrderReference);
        s.Value("SalesOrderReference", "BT-14", a.SalesOrderReference, b.SalesOrderReference);
        s.Value("ReceivingAdviceReference", "BT-15", a.ReceivingAdviceReference, b.ReceivingAdviceReference);
        s.Value("DespatchAdviceReference", "BT-16", a.DespatchAdviceReference, b.DespatchAdviceReference);
        s.Value("TenderOrLotReference", "BT-17", a.TenderOrLotReference, b.TenderOrLotReference);
        s.Value("InvoicedObjectIdentifier.Value", "BT-18", a.InvoicedObjectIdentifier?.Value, b.InvoicedObjectIdentifier?.Value);
        s.Value("InvoicedObjectIdentifier.SchemeId", "BT-18", a.InvoicedObjectIdentifier?.SchemeId, b.InvoicedObjectIdentifier?.SchemeId);
        s.Ordered("AdditionalInvoicedObjectIdentifiers", a.AdditionalInvoicedObjectIdentifiers, b.AdditionalInvoicedObjectIdentifiers, static (s, a, b) =>
        {
            s.Value("Value", "BT-18", a?.Value, b?.Value);
            s.Value("SchemeId", "BT-18", a?.SchemeId, b?.SchemeId);
        });
        s.Value("Quotation.Id", "BT-X-403", a.Quotation?.Id, b.Quotation?.Id);
        s.Value("Quotation.IssueDate", "BT-X-404", a.Quotation?.IssueDate, b.Quotation?.IssueDate);
        s.Value("BuyerAccountingReference", "BT-19", a.BuyerAccountingReference, b.BuyerAccountingReference);
        s.Value("PaymentTerms", "BT-20", a.PaymentTerms, b.PaymentTerms);
        s.Value("BusinessProcessType", "BT-23", a.BusinessProcessType, b.BusinessProcessType);
        s.Value("SpecificationIdentifier", "BT-24", a.SpecificationIdentifier, b.SpecificationIdentifier);
        s.Ordered("Notes", a.Notes, b.Notes, static (s, a, b) =>
        {
            s.Value("Text", "BT-22", a?.Text, b?.Text);
            s.Value("SubjectCode", "BT-21", a?.SubjectCode, b?.SubjectCode);
        });
        s.Ordered("PrecedingInvoices", a.PrecedingInvoices, b.PrecedingInvoices, static (s, a, b) =>
        {
            s.Value("Number", "BT-25", a?.Number, b?.Number);
            s.Value("IssueDate", "BT-26", a?.IssueDate, b?.IssueDate);
        });
        PartyFields(s.Child("Seller"), a.Seller, b.Seller, seller: true);
        PartyFields(s.Child("Buyer"), a.Buyer, b.Buyer, seller: false);
        ExtendedPartyFields(s.Child("Invoicee"), a.Invoicee, b.Invoicee, ExtendedPartyTerms.Invoicee);
        ExtendedPartyFields(s.Child("Payer"), a.Payer, b.Payer, ExtendedPartyTerms.Payer);
        s.Value("CurrencyExchange.SourceCurrencyCode", "BT-X-258", a.CurrencyExchange?.SourceCurrencyCode, b.CurrencyExchange?.SourceCurrencyCode);
        s.Value("CurrencyExchange.TargetCurrencyCode", "BT-X-259", a.CurrencyExchange?.TargetCurrencyCode, b.CurrencyExchange?.TargetCurrencyCode);
        s.Value("CurrencyExchange.Rate", "BT-X-260", a.CurrencyExchange?.Rate, b.CurrencyExchange?.Rate);
        s.Value("CurrencyExchange.Date", "BT-X-261", a.CurrencyExchange?.Date, b.CurrencyExchange?.Date);
        s.Value("InvoiceIssuerReference", "BT-X-204", a.InvoiceIssuerReference, b.InvoiceIssuerReference);
        PartyDetails(s.Child("Payee.Details"), a.Payee?.Details.ToExtendedParty() ?? new(), b.Payee?.Details.ToExtendedParty() ?? new(), ExtendedPartyTerms.Payee, "BT-60");
        PartyDetails(s.Child("Delivery.Details"), a.Delivery?.Details.ToExtendedParty() ?? new(), b.Delivery?.Details.ToExtendedParty() ?? new(), ExtendedPartyTerms.Delivery, "BT-71");
        s.Value("Payee.Name", "BT-59", a.Payee?.Name, b.Payee?.Name);
        s.Value("Payee.Identifier.Value", "BT-60", a.Payee?.Identifier?.Value, b.Payee?.Identifier?.Value);
        s.Value("Payee.Identifier.SchemeId", "BT-60", a.Payee?.Identifier?.SchemeId, b.Payee?.Identifier?.SchemeId);
        s.Value("Payee.LegalRegistrationIdentifier.Value", "BT-61", a.Payee?.LegalRegistrationIdentifier?.Value, b.Payee?.LegalRegistrationIdentifier?.Value);
        s.Value("Payee.LegalRegistrationIdentifier.SchemeId", "BT-61", a.Payee?.LegalRegistrationIdentifier?.SchemeId, b.Payee?.LegalRegistrationIdentifier?.SchemeId);
        s.Value("TaxRepresentative.Name", "BT-62", a.TaxRepresentative?.Name, b.TaxRepresentative?.Name);
        s.Value("TaxRepresentative.VatIdentifier", "BT-63", a.TaxRepresentative?.VatIdentifier, b.TaxRepresentative?.VatIdentifier);
        s.Value("Delivery.Name", "BT-70", a.Delivery?.Name, b.Delivery?.Name);
        s.Value("Delivery.LocationIdentifier.Value", "BT-71", a.Delivery?.LocationIdentifier?.Value, b.Delivery?.LocationIdentifier?.Value);
        s.Value("Delivery.LocationIdentifier.SchemeId", "BT-71", a.Delivery?.LocationIdentifier?.SchemeId, b.Delivery?.LocationIdentifier?.SchemeId);
        s.Value("Delivery.ActualDeliveryDate", "BT-72", a.Delivery?.ActualDeliveryDate, b.Delivery?.ActualDeliveryDate);
        s.Value("InvoicingPeriod.Start", "BT-73", a.InvoicingPeriod?.Start, b.InvoicingPeriod?.Start);
        s.Value("InvoicingPeriod.End", "BT-74", a.InvoicingPeriod?.End, b.InvoicingPeriod?.End);
        Address(s.Child("TaxRepresentative.Address"), a.TaxRepresentative?.Address, b.TaxRepresentative?.Address, 64, "BT-164");
        Address(s.Child("Delivery.Address"), a.Delivery?.Address, b.Delivery?.Address, 75, "BT-165");
        Payment(s.Child("PaymentInstructions"), a.PaymentInstructions, b.PaymentInstructions);
        CreditorParty(s, a, b);
        s.Ordered("ThirdPartyPayments", a.ThirdPartyPayments, b.ThirdPartyPayments, static (s, a, b) =>
        {
            s.Value("Type", "BT-DEX-001", a?.Type, b?.Type);
            s.Value("Amount", "BT-DEX-002", a?.Amount, b?.Amount);
            s.Value("CurrencyCode", "BT-DEX-002", a?.CurrencyCode, b?.CurrencyCode);
            s.Value("Description", "BT-DEX-003", a?.Description, b?.Description);
        });
        s.Ordered("Allowances", a.Allowances, b.Allowances, static (s, a, b) => Adjustment(s, a, b, charge: false));
        s.Ordered("Charges", a.Charges, b.Charges, static (s, a, b) => Adjustment(s, a, b, charge: true));
        s.Ordered("LogisticsServiceCharges", a.LogisticsServiceCharges, b.LogisticsServiceCharges, static (s, a, b) =>
        {
            s.Value("Description", "BT-X-271", a?.Description, b?.Description);
            s.Value("Amount", "BT-X-272", a?.Amount, b?.Amount);
            s.Ordered("Taxes", a?.Taxes, b?.Taxes, static (s, a, b) =>
            {
                s.Value("CategoryCode", "BT-X-273", a?.CategoryCode, b?.CategoryCode);
                s.Value("Rate", "BT-X-274", a?.Rate, b?.Rate);
                s.Value("ExemptionReason", "BT-X-591", a?.ExemptionReason, b?.ExemptionReason);
                s.Value("ExemptionReasonCode", "BT-X-592", a?.ExemptionReasonCode, b?.ExemptionReasonCode);
                s.Value("AmountIncludingVat", "BT-X-630", a?.AmountIncludingVat, b?.AmountIncludingVat);
            });
        });
        s.Ordered("AdvancePayments", a.AdvancePayments, b.AdvancePayments, static (s, a, b) =>
        {
            s.Value("Amount", "BT-X-291", a?.Amount, b?.Amount);
            s.Value("ReceivedDate", "BT-X-292", a?.ReceivedDate, b?.ReceivedDate);
            s.Ordered("Taxes", a?.Taxes, b?.Taxes, static (s, a, b) =>
            {
                s.Value("TaxAmount", "BT-X-293", a?.TaxAmount, b?.TaxAmount);
                s.Value("TypeCode", "BT-X-294", a?.TypeCode, b?.TypeCode);
                s.Value("ExemptionReason", "BT-X-295", a?.ExemptionReason, b?.ExemptionReason);
                s.Value("CategoryCode", "BT-X-296", a?.CategoryCode, b?.CategoryCode);
                s.Value("ExemptionReasonCode", "BT-X-297", a?.ExemptionReasonCode, b?.ExemptionReasonCode);
                s.Value("Rate", "BT-X-298", a?.Rate, b?.Rate);
            });
            s.Value("Invoice.Number", "BT-X-558", a?.Invoice?.Number, b?.Invoice?.Number);
            s.Value("Invoice.TypeCode", "BT-X-559", a?.Invoice?.TypeCode, b?.Invoice?.TypeCode);
            s.Value("Invoice.IssueDate", "BT-X-560", a?.Invoice?.IssueDate, b?.Invoice?.IssueDate);
        });
        Totals(s.Child("Totals"), a.Totals, b.Totals);
        CompareVat(s, a.VatBreakdown, b.VatBreakdown);
        s.Ordered("SupportingDocuments", a.SupportingDocuments, b.SupportingDocuments, static (s, a, b) =>
        {
            s.Value("Reference", "BT-122", a?.Reference, b?.Reference);
            s.Value("Description", "BT-123", a?.Description, b?.Description);
            s.Value("ExternalLocation", "BT-124", a?.ExternalLocation, b?.ExternalLocation);
            s.Value("Attachment.FileName", "BT-125", a?.Attachment?.FileName, b?.Attachment?.FileName);
            s.Value("Attachment.MimeCode", "BT-125", a?.Attachment?.MimeCode, b?.Attachment?.MimeCode);
            if (a?.Attachment is not { } x || b?.Attachment is not { } y || !x.Content.Span.SequenceEqual(y.Content.Span))
            {
                s.Value("Attachment.Content", "BT-125", a?.Attachment?.Content, b?.Attachment?.Content);
            }
        });
        s.Match("Lines", "BG-25", a.Lines, b.Lines, LineKey, static (s, x, y) => Line(s, x, y, 1));
    }

    private static void PartyFields(Scope s, Party a, Party b, bool seller)
    {
        s.Value("Name", seller ? "BT-27" : "BT-44", a.Name, b.Name);
        s.Value("TradingName", seller ? "BT-28" : "BT-45", a.TradingName, b.TradingName);
        s.Ordered("Identifiers", a.Identifiers, b.Identifiers, (s, x, y) => IdentifierFields(s, x, y, seller ? "BT-29" : "BT-46"));
        IdentifierFields(s.Child("LegalRegistrationIdentifier"), a.LegalRegistrationIdentifier, b.LegalRegistrationIdentifier, seller ? "BT-30" : "BT-47");
        s.Value("VatIdentifier", seller ? "BT-31" : "BT-48", a.VatIdentifier, b.VatIdentifier);
        s.Value("TaxRegistrationIdentifier", seller ? "BT-32" : null, a.TaxRegistrationIdentifier, b.TaxRegistrationIdentifier);
        s.Value("TaxRegistrationSchemeId", seller ? "BT-32" : null, a.TaxRegistrationSchemeId, b.TaxRegistrationSchemeId);
        s.Value("AdditionalLegalInformation", seller ? "BT-33" : null, a.AdditionalLegalInformation, b.AdditionalLegalInformation);
        IdentifierFields(s.Child("ElectronicAddress"), a.ElectronicAddress, b.ElectronicAddress, seller ? "BT-34" : "BT-49");
        Address(s.Child("Address"), a.Address, b.Address, seller ? 35 : 50, seller ? "BT-162" : "BT-163");
        s.Value("Contact.Name", seller ? "BT-41" : "BT-56", a.Contact?.Name, b.Contact?.Name);
        s.Value("Contact.DepartmentName", seller ? "BT-41" : "BT-56", a.Contact?.DepartmentName, b.Contact?.DepartmentName);
        s.Value("Contact.Telephone", seller ? "BT-42" : "BT-57", a.Contact?.Telephone, b.Contact?.Telephone);
        s.Value("Contact.Email", seller ? "BT-43" : "BT-58", a.Contact?.Email, b.Contact?.Email);
    }

    private static void IdentifierFields(Scope s, Identifier? a, Identifier? b, string term)
    {
        s.Value("Value", term, a?.Value, b?.Value);
        s.Value("SchemeId", term, a?.SchemeId, b?.SchemeId);
    }

    private static void Address(Scope s, PostalAddress? a, PostalAddress? b, int first, string third)
    {
        s.Value("Line1", Term(0), a?.Line1, b?.Line1);
        s.Value("Line2", Term(1), a?.Line2, b?.Line2);
        s.Value("Line3", third, a?.Line3, b?.Line3);
        s.Value("City", Term(2), a?.City, b?.City);
        s.Value("PostCode", Term(3), a?.PostCode, b?.PostCode);
        s.Value("CountrySubdivision", Term(4), a?.CountrySubdivision, b?.CountrySubdivision);
        s.Value("CountryCode", Term(5), a?.CountryCode, b?.CountryCode);

        string Term(int offset) => FormattableString.Invariant($"BT-{first + offset}");
    }

    /// <summary>The party that UBL names with BT-90 if the model doesn't say.</summary>
    internal static CreditorIdentifierParty UsualCreditorParty(Invoice invoice) =>
        invoice.Payee is null ? CreditorIdentifierParty.Seller : CreditorIdentifierParty.Payee;

    // Without an explicit party the identifier only follows the payee, whose own differences are reported.
    private static void CreditorParty(Scope s, Invoice a, Invoice b)
    {
        var (x, y) = (a.PaymentInstructions?.DirectDebit, b.PaymentInstructions?.DirectDebit);
        if (!string.IsNullOrWhiteSpace(x?.CreditorIdentifier) && !string.IsNullOrWhiteSpace(y?.CreditorIdentifier)
            && (x.CreditorIdentifierParty ?? y.CreditorIdentifierParty) is not null)
        {
            s.Value("PaymentInstructions.DirectDebit.CreditorIdentifierParty", "BT-90",
                x.CreditorIdentifierParty ?? UsualCreditorParty(a), y.CreditorIdentifierParty ?? UsualCreditorParty(b));
        }
    }

    private static void Payment(Scope s, PaymentInstructions? a, PaymentInstructions? b)
    {
        s.Value("TypeCode", "BT-81", a?.TypeCode, b?.TypeCode);
        s.Value("TypeText", "BT-82", a?.TypeText, b?.TypeText);
        s.Value("RemittanceInformation", "BT-83", a?.RemittanceInformation, b?.RemittanceInformation);
        var left = a?.CreditTransfers ?? [];
        var right = b?.CreditTransfers ?? [];
        if (left.Count <= 1 && right.Count <= 1)
        {
            s.Ordered("CreditTransfers", left, right, Account);
        }
        else
        {
            // CII can carry both forms. Neither is a safe key, including for a candidate on the other side.
            HashSet<string> contested = new(StringComparer.Ordinal);
            foreach (var account in left.Concat(right))
            {
                if (!string.IsNullOrWhiteSpace(account.Iban) && !string.IsNullOrWhiteSpace(account.ProprietaryId))
                {
                    contested.Add(account.Iban);
                    contested.Add(account.ProprietaryId);
                }
            }

            s.Match("CreditTransfers", "BG-17", left, right, Key, Account);

            string? Key(CreditTransfer account)
            {
                var id = string.IsNullOrWhiteSpace(account.Iban) ? account.ProprietaryId : account.Iban;
                return string.IsNullOrWhiteSpace(id) || contested.Contains(id) ? null : id;
            }
        }

        s.Value("Card.PrimaryAccountNumber", "BT-87", a?.Card?.PrimaryAccountNumber, b?.Card?.PrimaryAccountNumber);
        s.Value("Card.HolderName", "BT-88", a?.Card?.HolderName, b?.Card?.HolderName);
        s.Value("Card.NetworkId", "BG-18", a?.Card?.NetworkId, b?.Card?.NetworkId);
        s.Value("DirectDebit.MandateReference", "BT-89", a?.DirectDebit?.MandateReference, b?.DirectDebit?.MandateReference);
        s.Value("DirectDebit.CreditorIdentifier", "BT-90", a?.DirectDebit?.CreditorIdentifier, b?.DirectDebit?.CreditorIdentifier);
        s.Value("DirectDebit.DebitedAccountIdentifier", "BT-91", a?.DirectDebit?.DebitedAccountIdentifier, b?.DirectDebit?.DebitedAccountIdentifier);

        static void Account(Scope s, CreditTransfer? a, CreditTransfer? b)
        {
            s.Value("Iban", "BT-84", a?.Iban, b?.Iban);
            s.Value("ProprietaryId", "BT-84", a?.ProprietaryId, b?.ProprietaryId);
            s.Value("AccountName", "BT-85", a?.AccountName, b?.AccountName);
            s.Value("ServiceProviderIdentifier", "BT-86", a?.ServiceProviderIdentifier, b?.ServiceProviderIdentifier);
        }
    }

    private static void Adjustment(Scope s, DocumentAllowanceCharge? a, DocumentAllowanceCharge? b, bool charge)
    {
        s.Value("Amount", charge ? "BT-99" : "BT-92", a?.Amount, b?.Amount);
        s.Value("BaseAmount", charge ? "BT-100" : "BT-93", a?.BaseAmount, b?.BaseAmount);
        s.Value("Percentage", charge ? "BT-101" : "BT-94", a?.Percentage, b?.Percentage);
        s.Value("VatCategoryCode", charge ? "BT-102" : "BT-95", a?.VatCategoryCode, b?.VatCategoryCode);
        s.Value("VatRate", charge ? "BT-103" : "BT-96", a?.VatRate, b?.VatRate);
        s.Value("Reason", charge ? "BT-104" : "BT-97", a?.Reason, b?.Reason);
        s.Value("ReasonCode", charge ? "BT-105" : "BT-98", a?.ReasonCode, b?.ReasonCode);
        s.Value("VatExemptionReason", charge ? "BT-175" : "BT-173", a?.VatExemptionReason, b?.VatExemptionReason);
        s.Value("VatExemptionReasonCode", charge ? "BT-176" : "BT-174", a?.VatExemptionReasonCode, b?.VatExemptionReasonCode);
        s.Value("AmountIncludingVat", charge ? "BT-X-628" : "BT-X-627", a?.AmountIncludingVat, b?.AmountIncludingVat);
        s.Value("NonVatTaxCode", "BT-177", a?.NonVatTaxCode, b?.NonVatTaxCode);
    }

    private static void Totals(Scope s, DocumentTotals a, DocumentTotals b)
    {
        s.Value("LineNetTotal", "BT-106", a.LineNetTotal, b.LineNetTotal);
        s.Value("AllowanceTotal", "BT-107", a.AllowanceTotal, b.AllowanceTotal);
        s.Value("ChargeTotal", "BT-108", a.ChargeTotal, b.ChargeTotal);
        s.Value("TaxExclusiveTotal", "BT-109", a.TaxExclusiveTotal, b.TaxExclusiveTotal);
        s.Value("VatTotal", "BT-110", a.VatTotal, b.VatTotal);
        s.Value("VatTotalInAccountingCurrency", "BT-111", a.VatTotalInAccountingCurrency, b.VatTotalInAccountingCurrency);
        s.Value("TaxInclusiveTotal", "BT-112", a.TaxInclusiveTotal, b.TaxInclusiveTotal);
        s.Value("PrepaidAmount", "BT-113", a.PrepaidAmount, b.PrepaidAmount);
        s.Value("RoundingAmount", "BT-114", a.RoundingAmount, b.RoundingAmount);
        s.Value("AmountDue", "BT-115", a.AmountDue, b.AmountDue);
    }
}
