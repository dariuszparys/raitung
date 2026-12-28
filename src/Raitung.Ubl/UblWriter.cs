using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using Raitung.CodeLists;
using Raitung.Ubl.Internal;
using Raitung.XRechnung;

namespace Raitung.Ubl;

/// <summary>
/// Writes an <see cref="Invoice"/> as an OASIS UBL 2.1 <c>Invoice</c> or <c>CreditNote</c>, following the CEN
/// EN 16931 UBL syntax binding.
/// </summary>
/// <remarks>
/// <para>
/// The document is a <c>CreditNote</c> when the invoice type code (BT-3) is a credit note code
/// (<see cref="UblDocumentTypes.IsCreditNote"/>), otherwise an <c>Invoice</c>. Code 81 can denote either type.
/// The XRechnung extension binds it to <c>Invoice</c>.
/// Amounts keep the sign they have in the model.
/// </para>
/// <para>
/// The writer writes the model as it is and does not recalculate. The output is deterministic: UTF-8 without byte order
/// mark, <c>\n</c> line ends, two spaces of indentation, the UBL namespace as default namespace and the fixed prefixes
/// <c>cac</c> and <c>cbc</c>, invariant number formatting. Empty or whitespace-only text counts as absent.
/// An explicit third party payment is retained even when its required business terms are missing,
/// so validation can report the incomplete group.
/// </para>
/// <para>
/// Where the model holds data that UBL cannot carry, or lacks an element the UBL schema requires, the writer throws an
/// <see cref="InvalidOperationException"/> naming the business term.
/// </para>
/// </remarks>
public static partial class UblWriter
{
    /// <summary>
    /// The value written into <c>cbc:NetworkID</c> of a payment card (BG-18) without a <see cref="PaymentCard.NetworkId"/>. The UBL schema requires the element;
    /// EN 16931 has no business term for it.
    /// </summary>
    public const string UnknownCardNetwork = "NA";

    /// <summary>
    /// The value written into <c>cac:OrderReference/cbc:ID</c> when the invoice has a sales order reference (BT-14) but
    /// no purchase order reference (BT-13): the UBL schema requires the element, and the CEN binding uses "NA" for it.
    /// </summary>
    public const string NoPurchaseOrder = "NA";

    private static readonly XmlWriterSettings s_settings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = true,
        IndentChars = "  ",
        NewLineChars = "\n",
        NewLineHandling = NewLineHandling.Replace,
        CloseOutput = false,
    };

    /// <summary>Writes the invoice to a stream.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <param name="output">The stream; it stays open.</param>
    /// <exception cref="InvalidOperationException">The invoice holds data UBL cannot carry.</exception>
    public static void Write(Invoice invoice, Stream output)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(output);

        // Write into a buffer first, so that an invoice UBL cannot carry leaves no partial document in the stream.
        var bytes = ToBytes(invoice);
        output.Write(bytes);
    }

    /// <summary>Writes the invoice to a byte array.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The UTF-8 encoded XML.</returns>
    /// <exception cref="InvalidOperationException">The invoice holds data UBL cannot carry.</exception>
    public static byte[] ToBytes(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, s_settings))
        {
            new Writer(writer, invoice).WriteDocument();
        }

        return stream.ToArray();
    }

    private const string MissingValue = "Every line of the UBL binding needs this value.";
    private const string MissingAdjustmentAmount =
        "The allowance or charge has no amount. Set it, or set a base amount and a percentage and use InvoiceCalculator.";

    // UBL has no lines without these values. A sub-line (BG-DEX-01) can lack the quantity and the price group.
    private static IEnumerable<(string Path, string Term)> MissingValues(InvoiceLineBase line)
    {
        if (line is InvoiceLine { Quantity: null })
        {
            yield return ("Quantity", "BT-129");
        }

        if (line is InvoiceLine { Price.NetPrice: null } or SubInvoiceLine { Price.NetPrice: null, Price: not null })
        {
            yield return ("Price.NetPrice", "BT-146");
        }

        if (line.NetAmount is null)
        {
            yield return ("NetAmount", "BT-131");
        }

        if (string.IsNullOrWhiteSpace(line.VatCategoryCode))
        {
            yield return ("VatCategoryCode", "BT-151");
        }
    }

    private sealed class Writer(XmlWriter w, Invoice invoice)
    {
        private const string Cac = UblNamespaces.Cac;
        private const string Cbc = UblNamespaces.Cbc;
        private const string Vat = UblWriter.VatScheme;

        private readonly bool _creditNote = WritesCreditNote(invoice);
        private readonly List<Element> _open = [];

        private static bool WritesCreditNote(Invoice invoice)
        {
            var extension = invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier;
            // BR-CL-01 permits either document for code 81. KoSIT binds the UBL extension to Invoice.
            if (extension && invoice.TypeCode.Trim() == "81")
            {
                return false;
            }

            var creditNote = UblDocumentTypes.IsCreditNote(invoice.TypeCode);
            if ((!extension || creditNote) && (invoice.ThirdPartyPayments.Count > 0 || invoice.Lines.Any(line => line.SubLines.Count > 0)))
            {
                throw new InvalidOperationException("Sub invoice lines (BG-DEX-01) and third party payments (BG-DEX-09) require a UBL Invoice with the XRechnung extension identifier (BT-24).");
            }

            return creditNote;
        }

        public void WriteDocument()
        {
            if (invoice.LogisticsServiceCharges.Count != 0)
            {
                throw new InvalidOperationException("The UBL binding cannot carry EXTENDED logistics service charges (BG-X-42).");
            }

            if (invoice.Invoicee is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry the EXTENDED invoicee (BG-X-36).");
            }

            if (invoice.CurrencyExchange is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry the EXTENDED exchange rate (BG-X-41).");
            }

            if (invoice.Quotation is not null || invoice.Lines.Any(line => line.Quotation is not null))
            {
                throw new InvalidOperationException("The UBL binding cannot carry an EXTENDED quotation reference (BG-X-61, BG-X-47).");
            }

            if (invoice.Payer is not null || invoice.InvoiceIssuerReference is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry the EXTENDED payer (BG-X-73) or the reference of the issuer (BT-X-204).");
            }

            if (invoice.Payee?.Details is not null || invoice.Delivery?.Details is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry the EXTENDED details of the payee (BG-10) or the delivery party (BG-13).");
            }

            if (invoice.AdvancePayments.Count != 0)
            {
                throw new InvalidOperationException("The UBL binding cannot carry EXTENDED advance payments (BG-X-45). Only the paid amount (BT-113) has a place.");
            }

            var root = _creditNote ? "CreditNote" : "Invoice";
            w.WriteStartDocument();
            var rootNamespace = _creditNote ? UblNamespaces.CreditNote : UblNamespaces.Invoice;
            w.WriteStartElement(root, rootNamespace);
            w.WriteAttributeString("xmlns", rootNamespace);
            w.WriteAttributeString("xmlns", "cac", null, Cac);
            w.WriteAttributeString("xmlns", "cbc", null, Cbc);

            Text("CustomizationID", invoice.SpecificationIdentifier);
            Text("ProfileID", invoice.BusinessProcessType);
            Text("ID", invoice.Number);
            Date("IssueDate", invoice.IssueDate);
            if (_creditNote)
            {
                Date("TaxPointDate", invoice.VatPointDate);
                Text("CreditNoteTypeCode", invoice.TypeCode);
            }
            else
            {
                Date("DueDate", invoice.PaymentDueDate);
                Text("InvoiceTypeCode", invoice.TypeCode);
            }

            foreach (var note in invoice.Notes)
            {
                Text("Note", UblFormat.JoinNote(note));
            }

            if (!_creditNote)
            {
                Date("TaxPointDate", invoice.VatPointDate);
            }

            Text("DocumentCurrencyCode", invoice.CurrencyCode);
            Text("TaxCurrencyCode", invoice.VatAccountingCurrencyCode);
            Text("AccountingCost", invoice.BuyerAccountingReference);
            Text("BuyerReference", invoice.BuyerReference);
            InvoicePeriod();
            OrderReference();
            foreach (var preceding in invoice.PrecedingInvoices)
            {
                Start("BillingReference");
                Start("InvoiceDocumentReference");
                Text("ID", preceding.Number ?? throw new InvalidOperationException(
                    "A preceding invoice reference (BG-3) needs the preceding invoice number (BT-25); UBL requires it."));
                Date("IssueDate", preceding.IssueDate);
                End();
                End();
            }

            DocumentReference("DespatchDocumentReference", invoice.DespatchAdviceReference);
            DocumentReference("ReceiptDocumentReference", invoice.ReceivingAdviceReference);
            if (_creditNote)
            {
                DocumentReference("ContractDocumentReference", invoice.ContractReference);
                AdditionalDocumentReferences();
                DocumentReference("OriginatorDocumentReference", invoice.TenderOrLotReference);
            }
            else
            {
                DocumentReference("OriginatorDocumentReference", invoice.TenderOrLotReference);
                DocumentReference("ContractDocumentReference", invoice.ContractReference);
                AdditionalDocumentReferences();
                if (invoice.Project is { } project)
                {
                    Start("ProjectReference");
                    Text("ID", project.Id);
                    End();
                }
            }

            var payment = invoice.PaymentInstructions;
            var creditor = payment?.DirectDebit?.CreditorIdentifier;
            var creditorParty = payment?.DirectDebit?.CreditorIdentifierParty
                ?? (invoice.Payee is null ? CreditorIdentifierParty.Seller : CreditorIdentifierParty.Payee);
            if (invoice.Payee is null && creditorParty == CreditorIdentifierParty.Payee && !string.IsNullOrWhiteSpace(creditor))
            {
                throw new InvalidOperationException("The creditor identifier (BT-90) belongs to the payee, but the invoice has no payee (BG-10).");
            }

            Start("AccountingSupplierParty", required: true);
            Party(invoice.Seller, creditorParty == CreditorIdentifierParty.Payee ? null : creditor);
            End();
            Start("AccountingCustomerParty", required: true);
            Party(invoice.Buyer, sepaCreditor: null);
            End();
            Payee(invoice.Payee, creditorParty == CreditorIdentifierParty.Seller ? null : creditor);
            TaxRepresentative(invoice.TaxRepresentative);
            Delivery(invoice.Delivery);
            PaymentMeans(payment);
            if (invoice.PaymentTerms is { } terms)
            {
                Start("PaymentTerms");
                Text("Note", terms);
                End();
            }

            foreach (var thirdParty in invoice.ThirdPartyPayments)
            {
                if (thirdParty.CurrencyCode is not null && thirdParty.Amount is null)
                {
                    throw new InvalidOperationException("A third party payment currency requires a payment amount (BT-DEX-002).");
                }

                Start("PrepaidPayment", required: true);
                Text("ID", thirdParty.Type);
                Amount("PaidAmount", thirdParty.Amount, thirdParty.CurrencyCode);
                Text("InstructionID", thirdParty.Description);
                End();
            }

            foreach (var allowance in invoice.Allowances)
            {
                DocumentAllowanceCharge(allowance, isCharge: false);
            }

            foreach (var charge in invoice.Charges)
            {
                DocumentAllowanceCharge(charge, isCharge: true);
            }

            TaxTotals();
            MonetaryTotal();
            foreach (var line in invoice.Lines)
            {
                Line(_creditNote ? "CreditNoteLine" : "InvoiceLine", line, line.Quantity, line.Price);
            }

            w.WriteEndElement();
            w.WriteEndDocument();
        }

        private void InvoicePeriod()
        {
            var period = invoice.InvoicingPeriod;
            Start("InvoicePeriod");
            Date("StartDate", period?.Start);
            Date("EndDate", period?.End);
            Text("DescriptionCode", invoice.VatPointDateCode is { } code ? UblFormat.VatPointDateCodeToUbl(code) : null);
            End();
        }

        private void OrderReference()
        {
            if (invoice.PurchaseOrderReference is null && invoice.SalesOrderReference is null)
            {
                return;
            }

            Start("OrderReference");
            Text("ID", string.IsNullOrWhiteSpace(invoice.PurchaseOrderReference) ? NoPurchaseOrder : invoice.PurchaseOrderReference);
            Text("SalesOrderID", invoice.SalesOrderReference);
            End();
        }

        private void AdditionalDocumentReferences()
        {
            foreach (var document in invoice.SupportingDocuments)
            {
                Start("AdditionalDocumentReference");
                Text("ID", document.Reference ?? throw new InvalidOperationException(
                    "A supporting document (BG-24) needs a supporting document reference (BT-122); UBL requires it."));
                Text("DocumentDescription", document.Description);
                Start("Attachment");
                if (document.Attachment is { } attachment)
                {
                    Start("EmbeddedDocumentBinaryObject", Cbc);
                    Attribute("mimeCode", attachment.MimeCode);
                    Attribute("filename", attachment.FileName);
                    Content(Convert.ToBase64String(attachment.Content.Span));
                    End();
                }

                if (document.ExternalLocation is { } location)
                {
                    Start("ExternalReference");
                    Text("URI", location);
                    End();
                }

                End();
                End();
            }

            // The reader takes the first object as BT-18.
            if (invoice.InvoicedObjectIdentifier is { } objectId && !string.IsNullOrWhiteSpace(objectId.Value))
            {
                ObjectReference("AdditionalDocumentReference", objectId, ReferencedDocumentTypeCodes.InvoicedObject);
            }

            foreach (var other in invoice.AdditionalInvoicedObjectIdentifiers)
            {
                if (!string.IsNullOrWhiteSpace(other.Value))
                {
                    ObjectReference("AdditionalDocumentReference", other, ReferencedDocumentTypeCodes.InvoicedObject);
                }
            }

            // A UBL 2.1 CreditNote has no ProjectReference; the CEN binding carries BT-11 as a document reference of type 50.
            if (_creditNote && invoice.Project is { } project)
            {
                Start("AdditionalDocumentReference");
                Text("ID", project.Id);
                Text("DocumentTypeCode", UblProjectDocumentTypeCode);
                End();
            }
        }

        private void Party(Party party, string? sepaCreditor)
        {
            Start("Party");
            Id("EndpointID", party.ElectronicAddress);
            foreach (var identifier in party.Identifiers)
            {
                Start("PartyIdentification");
                Id("ID", identifier);
                End();
            }

            SepaIdentification(sepaCreditor);
            PartyName(party.TradingName);
            Address("PostalAddress", party.Address);
            TaxScheme(party.VatIdentifier, Vat);
            if (!string.IsNullOrWhiteSpace(party.TaxRegistrationIdentifier) && string.Equals(party.TaxRegistrationSchemeId?.Trim(), Vat, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"The tax registration of the {(party == invoice.Seller ? "seller (BT-32)" : "buyer")} has the scheme VAT and would be read as the VAT identifier. Use VatIdentifier.");
            }

            TaxScheme(party.TaxRegistrationIdentifier, NullIfBlank(party.TaxRegistrationSchemeId) ?? TaxRegistrationScheme);
            Start("PartyLegalEntity");
            Text("RegistrationName", party.Name);
            Id("CompanyID", party.LegalRegistrationIdentifier);
            Text("CompanyLegalForm", party.AdditionalLegalInformation);
            End();
            if (party.Contact is { } contact)
            {
                Start("Contact");

                // UBL has one element for BT-41; the department name (CII only) stands in when there is no contact name.
                Text("Name", string.IsNullOrWhiteSpace(contact.Name) ? contact.DepartmentName : contact.Name);
                Text("Telephone", contact.Telephone);
                Text("ElectronicMail", contact.Email);
                End();
            }

            End();
        }

        private void Payee(Payee? payee, string? sepaCreditor)
        {
            if (payee is null)
            {
                return;
            }

            Start("PayeeParty");
            if (payee.Identifier is { } identifier)
            {
                Start("PartyIdentification");
                Id("ID", identifier);
                End();
            }

            SepaIdentification(sepaCreditor);
            PartyName(payee.Name);
            Start("PartyLegalEntity");
            Id("CompanyID", payee.LegalRegistrationIdentifier);
            End();
            End();
        }

        private void TaxRepresentative(TaxRepresentative? representative)
        {
            if (representative is null)
            {
                return;
            }

            Start("TaxRepresentativeParty");
            PartyName(representative.Name);
            Address("PostalAddress", representative.Address);
            TaxScheme(representative.VatIdentifier, Vat);
            End();
        }

        private void Delivery(Delivery? delivery)
        {
            if (delivery is null)
            {
                return;
            }

            Start("Delivery");
            Date("ActualDeliveryDate", delivery.ActualDeliveryDate);
            Start("DeliveryLocation");
            Id("ID", delivery.LocationIdentifier);
            Address("Address", delivery.Address);
            End();
            if (delivery.Name is { } name)
            {
                Start("DeliveryParty");
                PartyName(name);
                End();
            }

            End();
        }

        private void PaymentMeans(PaymentInstructions? payment)
        {
            var dueDate = _creditNote ? invoice.PaymentDueDate : null;
            var mandate = payment?.DirectDebit?.MandateReference;
            var debitedAccount = payment?.DirectDebit?.DebitedAccountIdentifier;
            if (payment?.TypeCode is not { } typeCode)
            {
                if (payment is not null && (payment.CreditTransfers.Count > 0 || payment.Card is not null || mandate is not null
                    || debitedAccount is not null || payment.RemittanceInformation is not null || payment.TypeText is not null))
                {
                    throw new InvalidOperationException(
                        "Payment instructions with accounts, a card, a mandate, a debited account, a remittance information or a payment means text need a payment means type code (BT-81); UBL carries them in cac:PaymentMeans.");
                }

                if (dueDate is not null)
                {
                    throw new InvalidOperationException(
                        "A credit note with a payment due date (BT-9) needs payment instructions with a payment means type code (BT-81); a UBL credit note carries BT-9 in cac:PaymentMeans.");
                }

                return;
            }

            // UBL has one payee account per payment means: each credit transfer (BG-17) gets a payment means of its own,
            // which repeats BT-81 and BT-83. The text (BT-82), the due date of a credit note (BT-9), the card (BG-18)
            // and the mandate (BG-19) may occur once in the document (UBL-SR-45, -46, -54, -55) and go into the first.
            var count = Math.Max(1, payment.CreditTransfers.Count);
            for (var i = 0; i < count; i++)
            {
                Start("PaymentMeans");
                Start("PaymentMeansCode", Cbc);
                if (i == 0)
                {
                    Attribute("name", payment.TypeText);
                }

                Content(typeCode);
                End();
                if (i == 0)
                {
                    Date("PaymentDueDate", dueDate);
                }

                Text("PaymentID", payment.RemittanceInformation);
                // The network placeholder is content, so an empty card would not disappear by itself.
                if (i == 0 && payment.Card is { } card
                    && !(string.IsNullOrWhiteSpace(card.PrimaryAccountNumber) && string.IsNullOrWhiteSpace(card.HolderName)))
                {
                    if (string.IsNullOrWhiteSpace(card.PrimaryAccountNumber))
                    {
                        throw new InvalidOperationException(
                            "A payment card (BG-18) with a holder name needs the card number (BT-87); UBL requires it.");
                    }

                    Start("CardAccount");
                    Text("PrimaryAccountNumberID", card.PrimaryAccountNumber);
                    Text("NetworkID", NullIfBlank(card.NetworkId) ?? UnknownCardNetwork);
                    Text("HolderName", card.HolderName);
                    End();
                }

                if (i < payment.CreditTransfers.Count)
                {
                    var transfer = payment.CreditTransfers[i];
                    if (transfer.Iban is not null && transfer.ProprietaryId is not null)
                    {
                        throw new InvalidOperationException(
                            "A credit transfer (BG-17) has both an IBAN and a proprietary payment account identifier (BT-84); UBL carries one.");
                    }

                    Start("PayeeFinancialAccount");
                    Text("ID", transfer.Iban ?? transfer.ProprietaryId);
                    Text("Name", transfer.AccountName);
                    if (transfer.ServiceProviderIdentifier is { } bic)
                    {
                        Start("FinancialInstitutionBranch");
                        Text("ID", bic);
                        End();
                    }

                    End();
                }

                if (i == 0 && (mandate is not null || debitedAccount is not null))
                {
                    Start("PaymentMandate");
                    Text("ID", mandate);
                    if (debitedAccount is not null)
                    {
                        Start("PayerFinancialAccount");
                        Text("ID", debitedAccount);
                        End();
                    }

                    End();
                }

                End();
            }
        }

        private static void RequireAmount(decimal? amount, string term)
        {
            if (amount is null)
            {
                throw new InvalidOperationException($"{term}: {MissingAdjustmentAmount}");
            }
        }

        private void DocumentAllowanceCharge(DocumentAllowanceCharge item, bool isCharge)
        {
            RequireAmount(item.Amount, isCharge ? "BT-99" : "BT-92");
            if (item.AmountIncludingVat is not null || item.NonVatTaxCode is not null
                || item.VatExemptionReason is not null || item.VatExemptionReasonCode is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry EXTENDED document adjustments (BT-X-627 / BT-X-628 / BT-173 to BT-177).");
            }

            Start("AllowanceCharge");
            Text("ChargeIndicator", isCharge ? "true" : "false");
            Text("AllowanceChargeReasonCode", item.ReasonCode);
            Text("AllowanceChargeReason", item.Reason);
            Decimal("MultiplierFactorNumeric", item.Percentage);
            Amount("Amount", item.Amount);
            Amount("BaseAmount", item.BaseAmount);
            if (item.VatCategoryCode is not null || item.VatRate is not null)
            {
                Start("TaxCategory");
                Text("ID", item.VatCategoryCode);
                Decimal("Percent", item.VatRate);
                CategoryScheme();
                End();
            }

            End();
        }

        private void LineAllowanceCharge(LineAllowanceCharge item, bool isCharge)
        {
            RequireAmount(item.Amount, isCharge ? "BT-141" : "BT-136");
            if (item.AmountIncludingVat is not null || item.NonVatTaxCode is not null)
            {
                throw new InvalidOperationException("The UBL binding cannot carry EXTENDED line adjustments (BT-X-625 / BT-X-626 / BT-193).");
            }

            Start("AllowanceCharge");
            Text("ChargeIndicator", isCharge ? "true" : "false");
            Text("AllowanceChargeReasonCode", item.ReasonCode);
            Text("AllowanceChargeReason", item.Reason);
            Decimal("MultiplierFactorNumeric", item.Percentage);
            Amount("Amount", item.Amount);
            Amount("BaseAmount", item.BaseAmount);
            End();
        }

        private void TaxTotals()
        {
            var totals = invoice.Totals;
            if (totals.VatTotal is { } vatTotal)
            {
                Start("TaxTotal");
                Amount("TaxAmount", vatTotal);
                foreach (var entry in invoice.VatBreakdown)
                {
                    if (entry.TaxableAmountIncludingVat is not null)
                    {
                        throw new InvalidOperationException("The UBL binding cannot carry a VAT-inclusive taxable amount (BT-X-629).");
                    }

                    Start("TaxSubtotal");
                    Amount("TaxableAmount", entry.TaxableAmount);
                    Amount("TaxAmount", entry.TaxAmount ?? throw new InvalidOperationException(
                        $"The VAT breakdown of category {entry.CategoryCode} has no VAT category tax amount (BT-117); UBL requires it."));
                    Start("TaxCategory");
                    Text("ID", entry.CategoryCode);
                    Decimal("Percent", entry.Rate);
                    Text("TaxExemptionReasonCode", entry.ExemptionReasonCode);
                    Text("TaxExemptionReason", entry.ExemptionReason);
                    CategoryScheme();
                    End();
                    End();
                }

                End();
            }
            else if (invoice.VatBreakdown.Count > 0)
            {
                throw new InvalidOperationException(
                    "An invoice with a VAT breakdown (BG-23) needs the invoice total VAT amount (BT-110); UBL carries the breakdown inside cac:TaxTotal, which requires it.");
            }

            if (totals.VatTotalInAccountingCurrency is { } accountingVat)
            {
                var currency = invoice.VatAccountingCurrencyCode ?? throw new InvalidOperationException(
                    "The VAT total in accounting currency (BT-111) needs the VAT accounting currency code (BT-6).");
                Start("TaxTotal");
                Amount("TaxAmount", accountingVat, currency);
                End();
            }
        }

        private void MonetaryTotal()
        {
            var totals = invoice.Totals;
            Start("LegalMonetaryTotal", required: true);
            Amount("LineExtensionAmount", totals.LineNetTotal ?? throw new InvalidOperationException("UBL requires the sum of invoice line net amounts (BT-106)."));
            Amount("TaxExclusiveAmount", totals.TaxExclusiveTotal);
            Amount("TaxInclusiveAmount", totals.TaxInclusiveTotal);
            Amount("AllowanceTotalAmount", totals.AllowanceTotal);
            Amount("ChargeTotalAmount", totals.ChargeTotal);
            Amount("PrepaidAmount", totals.PrepaidAmount);
            Amount("PayableRoundingAmount", totals.RoundingAmount);
            Amount("PayableAmount", totals.AmountDue);
            End();
        }

        private void ObjectReference(string element, Identifier id, string typeCode)
        {
            Start(element);
            Id("ID", id);
            Text("DocumentTypeCode", typeCode);
            End();
        }

        private void Line(string element, InvoiceLineBase line, decimal? quantity, PriceDetails? price)
        {
            if (line is InvoiceLine detail && (detail.AmountIncludingVat is not null || detail.ParentLineId is not null || detail.SubtypeCode is not null))
            {
                throw new InvalidOperationException($"Line '{line.Id}' has EXTENDED terms (BT-X-330 / BT-X-304 / BT-X-8) outside the UBL binding.");
            }

            foreach (var (path, term) in MissingValues(line))
            {
                throw new InvalidOperationException($"Line '{line.Id}', {path} ({term}): {MissingValue}");
            }

            if (line.Item.Instances.Count != 0 || line.Item.Components.Count != 0)
            {
                throw new InvalidOperationException($"Line '{line.Id}' has EXTENDED serial numbers (BG-X-84) or components (BG-X-1). The UBL binding has no place for them.");
            }

            if (line is InvoiceLine { VatExemptionReason: not null } or InvoiceLine { VatExemptionReasonCode: not null })
            {
                throw new InvalidOperationException(
                    $"Line '{line.Id}' has a VAT exemption reason (BT-X-96 / BT-X-97). A UBL line has no place for it; only the VAT breakdown (BT-120, BT-121) does.");
            }

            Start(element);
            Text("ID", line.Id);
            Text("Note", line.Note);
            if (quantity is { } value)
            {
                Start(_creditNote ? "CreditedQuantity" : "InvoicedQuantity", Cbc);
                Attribute("unitCode", line.UnitCode);
                Content(UblFormat.Decimal(value));
                End();
            }
            else if (line.UnitCode is not null)
            {
                throw new InvalidOperationException($"Line '{line.Id}' has a quantity unit (BT-130) without a quantity (BT-129).");
            }

            var sub = line as SubInvoiceLine;
            var priceCurrency = NullIfBlank(sub?.PriceCurrencyCode);
            Amount("LineExtensionAmount", line.NetAmount, NullIfBlank(sub?.NetAmountCurrencyCode));
            Text("AccountingCost", line.BuyerAccountingReference);
            if (line.Period is { } period)
            {
                Start("InvoicePeriod");
                Date("StartDate", period.Start);
                Date("EndDate", period.End);
                End();
            }

            if (line.PurchaseOrderLineReference is { } orderLine)
            {
                Start("OrderLineReference");
                Text("LineID", orderLine);
                End();
            }

            // The reader takes the first object as BT-128.
            if (line.ObjectIdentifier is { } objectId && !string.IsNullOrWhiteSpace(objectId.Value))
            {
                ObjectReference("DocumentReference", objectId, line.ObjectTypeCode);
            }

            foreach (var other in line.AdditionalObjects)
            {
                if (!string.IsNullOrWhiteSpace(other.Identifier.Value))
                {
                    ObjectReference("DocumentReference", other.Identifier, other.TypeCode);
                }
            }

            foreach (var allowance in line.Allowances)
            {
                LineAllowanceCharge(allowance, isCharge: false);
            }

            foreach (var charge in line.Charges)
            {
                LineAllowanceCharge(charge, isCharge: true);
            }

            Item(line);
            if (price is not null)
            {
                Price(price, line.Id, priceCurrency);
            }
            else if (priceCurrency is not null)
            {
                throw new InvalidOperationException($"Line '{line.Id}' has a price currency without a price (BG-DEX-07).");
            }

            if (line.SubLines.Count > 0 && !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                throw new InvalidOperationException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to write.");
            }

            foreach (var child in line.SubLines)
            {
                Line("SubInvoiceLine", child, child.Quantity, child.Price);
            }

            End();
        }

        private void Item(InvoiceLineBase line)
        {
            var item = line.Item;
            Start("Item", required: true);
            Text("Description", item.Description);
            Text("Name", item.Name);
            ItemIdentification("BuyersItemIdentification", item.BuyerIdentifier is { } buyerId ? new Identifier(buyerId) : null);
            ItemIdentification("SellersItemIdentification", item.SellerIdentifier is { } sellerId ? new Identifier(sellerId) : null);
            ItemIdentification("StandardItemIdentification", item.StandardIdentifier);
            if (item.OriginCountryCode is { } origin)
            {
                Start("OriginCountry");
                Text("IdentificationCode", origin);
                End();
            }

            foreach (var classification in item.Classifications)
            {
                if (classification.Code is not { } code)
                {
                    continue;
                }

                Start("CommodityClassification");
                Start("ItemClassificationCode", Cbc);
                Attribute("listID", classification.ListId);
                Attribute("listVersionID", classification.ListVersionId);
                Content(code);
                End();
                End();
            }

            Start("ClassifiedTaxCategory");
            Text("ID", line.VatCategoryCode);
            Decimal("Percent", line.VatRate);
            CategoryScheme((line as SubInvoiceLine)?.TaxSchemeId);
            End();
            foreach (var property in item.Properties)
            {
                if (property.TypeCode is not null || property.TypeCodeListId is not null || property.Measure is not null || property.MeasureUnitCode is not null)
                {
                    throw new InvalidOperationException($"Line '{line.Id}' has an item attribute with an EXTENDED code (BT-X-11) or measure (BT-X-12). The UBL binding has only a name and a value.");
                }

                Start("AdditionalItemProperty");
                Text("Name", property.Name);
                Text("Value", property.Value);
                End();
            }

            End();
        }

        private void Price(PriceDetails price, string lineId, string? currency)
        {
            if (price.GrossPriceVariations.Count != 0 || price.NetPriceVariations.Count != 0 || price.Adjustments.Count != 0
                || price.EffectiveNetPrice is not null || price.GrossPriceIncludingVat is not null || price.NetPriceVat is not null)
            {
                throw new InvalidOperationException($"Line '{lineId}' has EXTENDED prices (BG-29) outside the UBL binding.");
            }

            Start("Price");
            Amount("PriceAmount", price.NetPrice, currency);
            if (price.BaseQuantity is { } baseQuantity)
            {
                Start("BaseQuantity", Cbc);
                Attribute("unitCode", price.BaseQuantityUnitCode);
                Content(UblFormat.Decimal(baseQuantity));
                End();
            }
            else if (price.BaseQuantityUnitCode is not null)
            {
                throw new InvalidOperationException(
                    $"Line '{lineId}' has an item price base quantity unit (BT-150) without a base quantity (BT-149); UBL cannot carry it alone.");
            }

            if (price.PriceDiscount is not null || price.GrossPrice is not null)
            {
                // UBL requires cbc:Amount; a gross price without a discount is written with a discount of zero.
                Start("AllowanceCharge");
                Text("ChargeIndicator", "false");
                Amount("Amount", price.PriceDiscount ?? 0.00m, currency);
                Amount("BaseAmount", price.GrossPrice, currency);
                End();
            }

            End();
        }

        private void ItemIdentification(string name, Identifier? identifier)
        {
            if (identifier is null)
            {
                return;
            }

            Start(name);
            Id("ID", identifier);
            End();
        }

        private void SepaIdentification(string? creditor)
        {
            if (string.IsNullOrWhiteSpace(creditor))
            {
                return;
            }

            Start("PartyIdentification");
            Id("ID", new Identifier(creditor, SepaScheme));
            End();
        }

        private void PartyName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            Start("PartyName");
            Text("Name", name);
            End();
        }

        private void TaxScheme(string? companyId, string scheme)
        {
            if (string.IsNullOrWhiteSpace(companyId))
            {
                return;
            }

            Start("PartyTaxScheme");
            Text("CompanyID", companyId);
            Start("TaxScheme");
            Text("ID", scheme);
            End();
            End();
        }

        private void CategoryScheme(string? scheme = null)
        {
            Start("TaxScheme");
            Text("ID", NullIfBlank(scheme) ?? Vat);
            End();
        }

        private void Address(string name, PostalAddress? address)
        {
            if (address is null)
            {
                return;
            }

            Start(name);
            Text("StreetName", address.Line1);
            Text("AdditionalStreetName", address.Line2);
            Text("CityName", address.City);
            Text("PostalZone", address.PostCode);
            Text("CountrySubentity", address.CountrySubdivision);
            if (!string.IsNullOrWhiteSpace(address.Line3))
            {
                Start("AddressLine");
                Text("Line", address.Line3);
                End();
            }

            Start("Country");
            Text("IdentificationCode", address.CountryCode);
            End();
            End();
        }

        private void DocumentReference(string name, string? id)
        {
            if (id is null)
            {
                return;
            }

            Start(name);
            Text("ID", id);
            End();
        }

        private void Date(string name, DateOnly? value)
        {
            if (value is { } date)
            {
                Text(name, UblFormat.Date(date));
            }
        }

        private void Amount(string name, decimal? value, string? currency = null)
        {
            if (value is not { } amount)
            {
                return;
            }

            Start(name, Cbc);
            Attribute("currencyID", currency ?? invoice.CurrencyCode);
            Content(UblFormat.Amount(amount));
            End();
        }

        private void Decimal(string name, decimal? value)
        {
            if (value is { } number)
            {
                Text(name, UblFormat.Decimal(number));
            }
        }

        private void Id(string name, Identifier? identifier)
        {
            if (identifier is null)
            {
                return;
            }

            Start(name, Cbc);
            Attribute("schemeID", identifier.SchemeId);
            Content(identifier.Value);
            End();
        }

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private void Text(string name, string? value)
        {
            Start(name, Cbc);
            Content(value);
            End();
        }

        private void Attribute(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _open[^1].Attributes.Add((name, value));
                if (_open[^1].Written)
                {
                    w.WriteAttributeString(name, value);
                }
            }
        }

        private void Content(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Flush();
                w.WriteString(value);
            }
        }

        /// <summary>
        /// Opens an element, by default an aggregate (<c>cac</c>). It is written only once it gets content, so that an
        /// element whose children are all absent leaves no trace; a <paramref name="required"/> element is written at
        /// once.
        /// </summary>
        private void Start(string name, string ns = Cac, bool required = false)
        {
            _open.Add(new Element(ns == Cac ? "cac" : "cbc", name, ns));
            if (required)
            {
                Flush();
            }
        }

        private void End()
        {
            var element = _open[^1];
            _open.RemoveAt(_open.Count - 1);
            if (element.Written)
            {
                w.WriteEndElement();
            }
        }

        /// <summary>Writes the open elements that have not been written yet, outermost first.</summary>
        private void Flush()
        {
            foreach (var element in _open)
            {
                if (!element.Written)
                {
                    w.WriteStartElement(element.Prefix, element.Name, element.Namespace);
                    foreach (var (name, value) in element.Attributes)
                    {
                        w.WriteAttributeString(name, value);
                    }

                    element.Written = true;
                }
            }
        }

        private sealed class Element(string prefix, string name, string ns)
        {
            public string Prefix { get; } = prefix;

            public string Name { get; } = name;

            public string Namespace { get; } = ns;

            public List<(string Name, string Value)> Attributes { get; } = [];

            public bool Written { get; set; }
        }
    }

    /// <summary>The tax scheme of a VAT identifier, category or rate.</summary>
    internal const string VatScheme = "VAT";

    /// <summary>The scheme of a SEPA creditor identifier (BT-90) in <c>cac:PartyIdentification</c>.</summary>
    internal const string SepaScheme = "SEPA";

    /// <summary>The tax scheme written for the seller tax registration identifier (BT-32), as in CII.</summary>
    internal const string TaxRegistrationScheme = "FC";

    /// <summary>The document type code of a project reference (BT-11) in a credit note.</summary>
    internal const string UblProjectDocumentTypeCode = "50";
}
