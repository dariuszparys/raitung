using System.Text.RegularExpressions;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.XRechnung;

/// <summary>
/// Helps produce an XRechnung 3.0 (the German CIUS of EN 16931, version 3.0.2) from the model: <see cref="Prepare"/>
/// sets the specification identifier (BT-24) and the business process (BT-23), <see cref="Check"/> reports the data
/// XRechnung demands beyond EN 16931 before the invoice is written. Both syntaxes carry the same model, so an invoice
/// prepared with <see cref="Prepare"/> can be written as CII or as UBL. <see cref="PrepareExtension"/> selects the
/// XRechnung extension, whose sub invoice lines and third party payments are bound to UBL Invoice.
/// </summary>
/// <remarks>
/// <see cref="Check"/> mirrors the BR-DE rules (excluding CVD), BR-TMP-2 and the
/// Peppol rules on the presence of data (R001, R005, R010, R020, R061) that the XRechnung Schematron 2.6.0 (for
/// XRechnung 3.0.2) applies, with their rule identifiers and severities: fatal rules give
/// <see cref="IssueSeverity.Error"/>, warnings <see cref="IssueSeverity.Warning"/> and information
/// <see cref="IssueSeverity.Information"/>. It is a check of the data, not a validation: the EN 16931 rules,
/// calculations and code lists stay with <c>Raitung.Validation</c>. It adds two warnings of its own without rule
/// identifier: a buyer reference (BT-10) that has the form of a Leitweg-ID but wrong check digits, and file names of
/// attachments (BT-125) that differ only in upper and lower case, which the Schematron rule BR-DE-22 doesn't report.
/// For the extension it also checks attachment MIME types, sub-line sums and third party payment fields.
/// </remarks>
public static partial class XRechnungInvoice
{
    /// <summary>The XRechnung profile (BT-24 <c>urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0</c>).</summary>
    public static InvoiceProfile Profile => InvoiceProfiles.XRechnung;

    /// <summary>
    /// BT-24 specification identifier of the XRechnung extension.
    /// </summary>
    public const string ExtensionSpecificationIdentifier =
        "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0";

    /// <summary>The specification identifier of the XRechnung CVD (Clean Vehicles Directive) CIUS.</summary>
    public const string CvdSpecificationIdentifier =
        "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9";

    private static readonly string[] SupportedTypeCodes = ["326", "380", "384", "389", "381", "875", "876", "877"];

    private static readonly string[] CategoriesNeedingSellerTaxId = ["S", "Z", "E", "AE", "K", "G", "L", "M"];

    /// <summary>
    /// Tells whether a specification identifier (BT-24) is one of XRechnung 3.0: the CIUS, the extension or the CVD
    /// CIUS. These are the identifiers BR-DE-21 accepts.
    /// </summary>
    /// <param name="specificationIdentifier">A BT-24 value.</param>
    /// <returns><see langword="true"/> for an XRechnung 3.0 identifier.</returns>
    public static bool IsXRechnung(string? specificationIdentifier)
    {
        var value = specificationIdentifier?.Trim();
        return value == Profile.SpecificationIdentifier
            || value == ExtensionSpecificationIdentifier
            || value == CvdSpecificationIdentifier;
    }

    /// <summary>
    /// Makes an invoice an XRechnung: sets the specification identifier (BT-24) to the XRechnung CIUS and, when none is
    /// given, the business process (BT-23) to the Peppol billing process that XRechnung asks for.
    /// </summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The invoice with BT-24 and BT-23 set.</returns>
    public static Invoice Prepare(Invoice invoice) => PrepareProfile(invoice, Profile.SpecificationIdentifier);

    /// <summary>Sets BT-24 to the XRechnung extension and fills in the default billing process (BT-23) when absent.</summary>
    /// <param name="invoice">The invoice to prepare.</param>
    /// <returns>The invoice with the extension identifier and billing process set.</returns>
    public static Invoice PrepareExtension(Invoice invoice) => PrepareProfile(invoice, ExtensionSpecificationIdentifier);

    private static Invoice PrepareProfile(Invoice invoice, string specificationIdentifier)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice with
        {
            SpecificationIdentifier = specificationIdentifier,
            BusinessProcessType = string.IsNullOrWhiteSpace(invoice.BusinessProcessType)
                ? Profile.BusinessProcessType
                : invoice.BusinessProcessType,
        };
    }

    /// <summary>Checks the data that XRechnung demands beyond EN 16931.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The issues found, in rule order; empty when the data is complete.</returns>
    public static ValueList<ValidationIssue> Check(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var issues = new List<ValidationIssue>();
        void Add(bool ok, string ruleId, IssueSeverity severity, string message)
        {
            if (!ok)
            {
                issues.Add(new ValidationIssue
                {
                    Kind = IssueKind.BusinessRule,
                    Severity = severity,
                    RuleId = ruleId,
                    Message = message,
                });
            }
        }

        const IssueSeverity Error = IssueSeverity.Error;
        const IssueSeverity Warning = IssueSeverity.Warning;

        var payment = invoice.PaymentInstructions;
        Add(payment is not null, "BR-DE-1", Error, "Payment instructions (BG-16) must be given.");

        var seller = invoice.Seller;
        var contact = seller.Contact;
        Add(contact is not null, "BR-DE-2", Error, "The seller contact (BG-6) must be given.");
        if (seller.Address is { } sellerAddress)
        {
            Add(HasText(sellerAddress.City), "BR-DE-3", Error, "The seller city (BT-37) must be given.");
            Add(HasText(sellerAddress.PostCode), "BR-DE-4", Error, "The seller post code (BT-38) must be given.");
        }

        if (contact is not null)
        {
            Add(HasText(contact.Name) || HasText(contact.DepartmentName), "BR-DE-5", Error, "The seller contact point (BT-41) must be given.");
            Add(HasText(contact.Telephone), "BR-DE-6", Error, "The seller contact telephone number (BT-42) must be given.");
            Add(HasText(contact.Email), "BR-DE-7", Error, "The seller contact email address (BT-43) must be given.");
        }

        if (invoice.Buyer.Address is { } buyerAddress)
        {
            Add(HasText(buyerAddress.City), "BR-DE-8", Error, "The buyer city (BT-52) must be given.");
            Add(HasText(buyerAddress.PostCode), "BR-DE-9", Error, "The buyer post code (BT-53) must be given.");
        }

        if (invoice.Delivery?.Address is { } deliveryAddress)
        {
            Add(HasText(deliveryAddress.City), "BR-DE-10", Error, "The deliver to city (BT-77) must be given with a deliver to address (BG-15).");
            Add(HasText(deliveryAddress.PostCode), "BR-DE-11", Error, "The deliver to post code (BT-78) must be given with a deliver to address (BG-15).");
        }

        foreach (var breakdown in invoice.VatBreakdown)
        {
            Add(breakdown.Rate is not null, "BR-DE-14", Error, $"The VAT category rate (BT-119) must be given; it is missing for category {breakdown.CategoryCode}.");
        }

        Add(HasText(invoice.BuyerReference), "BR-DE-15", Error, "The buyer reference (BT-10) must be given.");
        Add(
            !UsesCategoryNeedingSellerTaxId(invoice) || HasText(seller.VatIdentifier) || HasText(seller.TaxRegistrationIdentifier) || invoice.TaxRepresentative is not null,
            "BR-DE-16",
            Error,
            "With VAT category S, Z, E, AE, K, G, L or M, the seller VAT identifier (BT-31), the seller tax registration identifier (BT-32) or the seller tax representative (BG-11) must be given.");
        Add(Array.IndexOf(SupportedTypeCodes, invoice.TypeCode.Trim()) >= 0, "BR-DE-17", Warning, $"The invoice type code (BT-3) should be 326, 380, 384, 389, 381, 875, 876 or 877, not {invoice.TypeCode}.");
        Add(SkontoIsWellFormed(invoice.PaymentTerms), "BR-DE-18", Error, "Cash discount lines in the payment terms (BT-20) must have the form #SKONTO#TAGE=n#PROZENT=n.nn# (optionally #BASISBETRAG=n.nn#), each followed by a line break.");

        var typeCode = payment?.TypeCode?.Trim();
        var creditTransfers = payment?.CreditTransfers ?? [];
        if (typeCode == "58")
        {
            // The rule checks the account of every payment means; without a credit transfer it checks an empty one.
            foreach (var account in creditTransfers.Count == 0 ? [null] : creditTransfers.Select(transfer => transfer.Iban ?? transfer.ProprietaryId))
            {
                Add(IsIban(account), "BR-DE-19", Warning, $"The payment account identifier (BT-84) should be a correct IBAN with SEPA credit transfer (58): '{account}'.");
            }
        }

        var directDebit = payment?.DirectDebit;
        if (typeCode == "59")
        {
            Add(IsIban(directDebit?.DebitedAccountIdentifier), "BR-DE-20", Warning, $"The debited account identifier (BT-91) should be a correct IBAN with SEPA direct debit (59): '{directDebit?.DebitedAccountIdentifier}'.");
        }

        Add(IsXRechnung(invoice.SpecificationIdentifier), "BR-DE-21", Warning, $"The specification identifier (BT-24) should be the one of XRechnung ({Profile.SpecificationIdentifier}), not {invoice.SpecificationIdentifier}.");
        Add(AttachmentNamesAreUnique(invoice), "BR-DE-22", Error, "The file names of the attached documents (BT-125) must be unique.");
        foreach (var location in invoice.SupportingDocuments.Select(document => document.ExternalLocation).OfType<string>())
        {
            Add(UrlPattern().IsMatch(location), "BR-TMP-2", Error, $"The external document location (BT-124) must be an absolute URL with a scheme: '{location}'.");
        }

        var hasCard = HasText(payment?.Card?.PrimaryAccountNumber) || HasText(payment?.Card?.HolderName);
        var hasMandate = HasMandate(directDebit);
        if (typeCode is "30" or "58")
        {
            Add(creditTransfers.Count > 0 && creditTransfers.All(HasAccount), "BR-DE-23-a", Error, $"With payment means {typeCode} a credit transfer (BG-17) must be given, and each needs a payment account.");
            Add(!hasCard && !hasMandate, "BR-DE-23-b", Error, $"With payment means {typeCode} neither payment card information (BG-18) nor a direct debit (BG-19) may be given.");
        }
        else if (typeCode is "48" or "54" or "55")
        {
            Add(hasCard, "BR-DE-24-a", Error, $"With payment means {typeCode} payment card information (BG-18) must be given.");
            Add(!HasCreditTransfer(creditTransfers) && !hasMandate, "BR-DE-24-b", Error, $"With payment means {typeCode} neither a credit transfer (BG-17) nor a direct debit (BG-19) may be given.");
        }
        else if (typeCode == "59")
        {
            Add(hasMandate, "BR-DE-25-a", Error, "With payment means 59 a direct debit (BG-19) must be given.");
            Add(!HasCreditTransfer(creditTransfers) && !hasCard, "BR-DE-25-b", Error, "With payment means 59 neither a credit transfer (BG-17) nor payment card information (BG-18) may be given.");
        }

        Add(invoice.TypeCode.Trim() != "384" || invoice.PrecedingInvoices.Any(CiiWriter.IsWritten), "BR-DE-26", Warning, "A corrected invoice (384) should reference the preceding invoice (BG-3).");
        if (contact is not null)
        {
            Add(TelephonePattern().IsMatch(Normalize(contact.Telephone)), "BR-DE-27", Warning, $"The seller contact telephone number (BT-42) should contain at least three digits: '{contact.Telephone}'.");
            Add(EmailPattern().IsMatch(Normalize(contact.Email)), "BR-DE-28", Warning, $"The seller contact email address (BT-43) should be an email address: '{contact.Email}'.");
        }

        if (hasMandate)
        {
            Add(HasText(directDebit!.CreditorIdentifier), "BR-DE-30", Error, "With a direct debit (BG-19) the bank assigned creditor identifier (BT-90) must be given.");
            Add(HasText(directDebit.DebitedAccountIdentifier), "BR-DE-31", Error, "With a direct debit (BG-19) the debited account identifier (BT-91) must be given.");
        }

        Add(
            invoice.Delivery?.ActualDeliveryDate is not null || invoice.InvoicingPeriod is not null || invoice.Lines.All(line => line.Period is not null),
            "BR-DE-TMP-32",
            IssueSeverity.Information,
            "The invoice should give the delivery date: the actual delivery date (BT-72), the invoicing period (BG-14) or a period on every line (BG-26).");

        Add(HasText(invoice.BusinessProcessType), "PEPPOL-EN16931-R001", Error, "The business process (BT-23) must be given.");
        Add(
            invoice.VatAccountingCurrencyCode is null || invoice.VatAccountingCurrencyCode.Trim() != invoice.CurrencyCode.Trim(),
            "PEPPOL-EN16931-R005",
            Error,
            "The VAT accounting currency (BT-6) must differ from the invoice currency (BT-5) when given.");
        Add(HasText(invoice.Buyer.ElectronicAddress?.Value), "PEPPOL-EN16931-R010", Error, "The buyer electronic address (BT-49) must be given.");
        Add(HasText(invoice.Seller.ElectronicAddress?.Value), "PEPPOL-EN16931-R020", Error, "The seller electronic address (BT-34) must be given.");
        if (typeCode is "49" or "59")
        {
            Add(HasText(directDebit?.MandateReference), "PEPPOL-EN16931-R061", Error, "With a direct debit the mandate reference (BT-89) must be given.");
        }

        if (invoice.BuyerReference is { } reference && LeitwegShape().IsMatch(reference.Trim()) && LeitwegId.Check(reference.Trim()) is { } problem)
        {
            issues.Add(new ValidationIssue
            {
                Kind = IssueKind.BusinessRule,
                Severity = Warning,
                Message = $"The buyer reference (BT-10) looks like a Leitweg-ID but is not one: {problem}",
            });
        }

        if (AttachmentNamesDifferOnlyInCase(invoice))
        {
            issues.Add(new ValidationIssue
            {
                Kind = IssueKind.BusinessRule,
                Severity = Warning,
                Message = "The file names of the attached documents (BT-125) must be unique regardless of upper and lower case.",
            });
        }

        if (invoice.SpecificationIdentifier == ExtensionSpecificationIdentifier)
        {
            foreach (var document in invoice.SupportingDocuments)
            {
                if (document.Attachment is { } attachment)
                {
                    Add(attachment.MimeCode == "application/xml" || CodeLists.CodeLists.MimeCodes.Contains(attachment.MimeCode),
                        "BR-DEX-01", Error, $"Attachment '{attachment.FileName}' has an unsupported MIME type (BT-125).");
                }
            }

            Add(SubLineTotalsMatch(invoice), "BR-DEX-02", Warning, "Each parent line net amount (BT-131) should equal the sum of its direct sub-lines.");
            foreach (var thirdParty in invoice.ThirdPartyPayments)
            {
                Add(HasText(thirdParty.Type), "BR-DEX-10", Error, "The third party payment type (BT-DEX-001) must be given.");
                Add(thirdParty.Amount is not null, "BR-DEX-11", Error, "The third party payment amount (BT-DEX-002) must be given.");
                Add(HasText(thirdParty.Description), "BR-DEX-12", Error, "The third party payment description (BT-DEX-003) must be given.");
                Add(thirdParty.Amount is not { Scale: > 2 }, "BR-DEX-13", Error, "The third party payment amount (BT-DEX-002) may have at most two decimal places.");
                Add(thirdParty.Amount is not null && (thirdParty.CurrencyCode is null || thirdParty.CurrencyCode == invoice.CurrencyCode),
                    "BR-DEX-14", Error, "The third party payment amount (BT-DEX-002) must carry the invoice currency (BT-5).");
            }
        }

        return issues.ToValueList();
    }

    private static bool SubLineTotalsMatch(Invoice invoice)
    {
        var parents = new Stack<InvoiceLineBase>(invoice.Lines.Where(line => line.SubLines.Count > 0));
        while (parents.TryPop(out var parent))
        {
            if (parent.SubLines.Any(child => child.NetAmount is null)
                || !AmountSum.Sum(parent.SubLines, child => child.NetAmount ?? 0m).Matches(parent.NetAmount))
            {
                return false;
            }

            foreach (var child in parent.SubLines)
            {
                if (child.SubLines.Count > 0)
                {
                    parents.Push(child);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Tells whether a value is an IBAN with correct check digits, as the XRechnung Schematron function
    /// <c>xr:checkIBAN</c> decides: spaces removed, two letters, two digits, up to 30 letters or digits, and the value
    /// with its first four characters moved to the end is 1 modulo 97.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> for a correct IBAN.</returns>
    public static bool IsIban(string? value)
    {
        if (value is null)
        {
            return false;
        }

        var iban = WhiteSpace().Replace(value, string.Empty);
        if (!IbanForm().IsMatch(iban))
        {
            return false;
        }

        var rearranged = string.Concat(iban.AsSpan(4), iban[..2].ToUpperInvariant(), iban.AsSpan(2, 2));
        var remainder = 0;
        foreach (var c in rearranged)
        {
            var digits = c > 64 ? c - 55 : c - 48;
            remainder = digits >= 10 ? ((remainder * 100) + digits) % 97 : ((remainder * 10) + digits) % 97;
        }

        return remainder == 1;
    }

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

    private static string Normalize(string? value) =>
        value is null ? string.Empty : WhiteSpace().Replace(value.Trim(), " ");

    /// <summary>Tells whether CII gets the account group of a credit transfer; the BIC goes into a group of its own.</summary>
    private static bool HasAccount(CreditTransfer transfer) =>
        HasText(transfer.Iban) || HasText(transfer.AccountName) || HasText(transfer.ProprietaryId);

    /// <summary>
    /// Tells whether the credit transfers leave a trace in a document. Of a single empty one nothing is written; of
    /// several, each gets a payment means of its own.
    /// </summary>
    private static bool HasCreditTransfer(ValueList<CreditTransfer> transfers) =>
        transfers.Count > 1 || transfers.Any(transfer => HasAccount(transfer) || HasText(transfer.ServiceProviderIdentifier));

    private static bool HasMandate(DirectDebit? directDebit) =>
        directDebit is not null && (HasText(directDebit.MandateReference) || HasText(directDebit.DebitedAccountIdentifier));

    private static bool UsesCategoryNeedingSellerTaxId(Invoice invoice)
    {
        static bool Needs(string? code) => code is not null && Array.IndexOf(CategoriesNeedingSellerTaxId, code.Trim()) >= 0;
        return invoice.Allowances.Any(allowance => Needs(allowance.VatCategoryCode))
            || invoice.Charges.Any(charge => Needs(charge.VatCategoryCode))
            || invoice.Lines.Any(line => Needs(line.VatCategoryCode));
    }

    private static bool AttachmentNamesAreUnique(Invoice invoice)
    {
        var names = AttachmentNames(invoice);
        return names.Distinct(StringComparer.Ordinal).Count() == names.Count;
    }

    private static bool AttachmentNamesDifferOnlyInCase(Invoice invoice)
    {
        var names = AttachmentNames(invoice);
        return names.Distinct(StringComparer.OrdinalIgnoreCase).Count() < names.Distinct(StringComparer.Ordinal).Count();
    }

    private static List<string> AttachmentNames(Invoice invoice) =>
        invoice.SupportingDocuments.Select(document => document.Attachment?.FileName).OfType<string>().Where(HasText).ToList();

    /// <summary>
    /// BR-DE-18: every line of the payment terms that starts with <c>#</c> is a well-formed cash discount line, and a
    /// line break follows the last of them.
    /// </summary>
    private static bool SkontoIsWellFormed(string? paymentTerms)
    {
        if (paymentTerms is null)
        {
            return true;
        }

        var hasSkontoLine = false;
        foreach (var line in LineBreak().Split(paymentTerms))
        {
            var normalized = Normalize(line);
            if (!normalized.StartsWith('#'))
            {
                continue;
            }

            hasSkontoLine = true;
            if (!SkontoLine().IsMatch(normalized))
            {
                return false;
            }
        }

        if (!hasSkontoLine)
        {
            return true;
        }

        var segments = HashSegment().Matches(paymentTerms);
        var last = segments[^1];
        return LeadingLineBreak().IsMatch(paymentTerms.AsSpan(last.Index + last.Length));
    }

    [GeneratedRegex(@"^\s*\n")]
    private static partial Regex LeadingLineBreak();

    [GeneratedRegex("#.+#")]
    private static partial Regex HashSegment();

    [GeneratedRegex(@"\r?\n")]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"(^|\r?\n)#(SKONTO)#TAGE=([0-9]+#PROZENT=[0-9]+\.[0-9]{2})(#BASISBETRAG=-?[0-9]+\.[0-9]{2})?#$")]
    private static partial Regex SkontoLine();

    [GeneratedRegex("^([a-zA-Z])([a-zA-Z0-9+.-])+:.*")]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"^[^@\s]+@([^@.\s]+\.)+[^@.\s]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"([0-9].*){3,}")]
    private static partial Regex TelephonePattern();

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[a-zA-Z0-9]{0,30}$")]
    private static partial Regex IbanForm();

    [GeneratedRegex(@"^[0-9]{2,12}(-[0-9A-Za-z]{1,30})?-[0-9]{2}\z")]
    private static partial Regex LeitwegShape();
}
