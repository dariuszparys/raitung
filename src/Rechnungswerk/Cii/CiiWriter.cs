using System.Text;
using System.Xml;
using Rechnungswerk.CodeLists;

namespace Rechnungswerk.Cii;

/// <summary>
/// Writes an <see cref="Invoice"/> as UN/CEFACT Cross Industry Invoice in the element order of the Factur-X 1.09.2
/// schemas.
/// </summary>
/// <remarks>
/// The writer writes the model as it is and does not recalculate; call
/// <see cref="Calculation.InvoiceCalculator.Calculate"/> first. The output is deterministic: UTF-8 without byte order
/// mark, <c>\n</c> line ends, two spaces of indentation, fixed namespace prefixes, invariant number formatting.
/// </remarks>
public static class CiiWriter
{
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
    /// <exception cref="InvalidOperationException">The invoice holds data CII cannot carry.</exception>
    public static void Write(Invoice invoice, Stream output)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(output);
        using var writer = XmlWriter.Create(output, s_settings);
        new Writer(writer).WriteInvoice(invoice);
    }

    /// <summary>Writes the invoice to a byte array.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The UTF-8 encoded XML.</returns>
    /// <exception cref="InvalidOperationException">The invoice holds data CII cannot carry.</exception>
    public static byte[] ToBytes(Invoice invoice)
    {
        using var stream = new MemoryStream();
        Write(invoice, stream);
        return stream.ToArray();
    }

    private sealed class Writer(XmlWriter w)
    {
        private const string Rsm = CiiNamespaces.Rsm;
        private const string Ram = CiiNamespaces.Ram;
        private const string Udt = CiiNamespaces.Udt;
        private const string Qdt = CiiNamespaces.Qdt;

        public void WriteInvoice(Invoice invoice)
        {
            w.WriteStartDocument();
            w.WriteStartElement("rsm", CiiNamespaces.RootElement, Rsm);
            w.WriteAttributeString("xmlns", "rsm", null, Rsm);
            w.WriteAttributeString("xmlns", "qdt", null, Qdt);
            w.WriteAttributeString("xmlns", "ram", null, Ram);
            w.WriteAttributeString("xmlns", "udt", null, Udt);

            w.WriteStartElement("rsm", "ExchangedDocumentContext", Rsm);
            if (invoice.BusinessProcessType is { } process)
            {
                Start("BusinessProcessSpecifiedDocumentContextParameter");
                Text("ID", process);
                End();
            }

            Start("GuidelineSpecifiedDocumentContextParameter");
            Text("ID", invoice.SpecificationIdentifier);
            End();
            w.WriteEndElement();

            w.WriteStartElement("rsm", "ExchangedDocument", Rsm);
            Text("ID", invoice.Number);
            Text("TypeCode", invoice.TypeCode);
            DateTime("IssueDateTime", invoice.IssueDate);
            foreach (var note in invoice.Notes)
            {
                Start("IncludedNote");
                Text("Content", note.Text);
                Text("SubjectCode", note.SubjectCode);
                End();
            }

            w.WriteEndElement();

            w.WriteStartElement("rsm", "SupplyChainTradeTransaction", Rsm);
            foreach (var line in invoice.Lines)
            {
                WriteLine(line);
            }

            WriteAgreement(invoice);
            WriteDelivery(invoice);
            WriteSettlement(invoice);
            w.WriteEndElement();

            w.WriteEndElement();
            w.WriteEndDocument();
        }

        private void WriteLine(InvoiceLine line)
        {
            Start("IncludedSupplyChainTradeLineItem");

            Start("AssociatedDocumentLineDocument");
            Text("LineID", line.Id);
            if (line.Note is { } note)
            {
                Start("IncludedNote");
                Text("Content", note);
                End();
            }

            End();

            var item = line.Item;
            Start("SpecifiedTradeProduct");
            Id("GlobalID", item.StandardIdentifier);
            Text("SellerAssignedID", item.SellerIdentifier);
            Text("BuyerAssignedID", item.BuyerIdentifier);
            Text("Name", item.Name);
            Text("Description", item.Description);
            foreach (var attribute in item.Properties)
            {
                Start("ApplicableProductCharacteristic");
                Text("Description", attribute.Name);
                Text("Value", attribute.Value);
                End();
            }

            foreach (var classification in item.Classifications)
            {
                Start("DesignatedProductClassification");
                if (classification.Code is { } code)
                {
                    Start("ClassCode");
                    Attribute("listID", classification.ListId);
                    Attribute("listVersionID", classification.ListVersionId);
                    w.WriteString(code);
                    End();
                }

                End();
            }

            if (item.OriginCountryCode is { } origin)
            {
                Start("OriginTradeCountry");
                Text("ID", origin);
                End();
            }

            End();

            var price = line.Price;
            Start("SpecifiedLineTradeAgreement");
            if (line.PurchaseOrderLineReference is { } orderLine)
            {
                Start("BuyerOrderReferencedDocument");
                Text("LineID", orderLine);
                End();
            }

            if (price.GrossPrice is { } gross)
            {
                Start("GrossPriceProductTradePrice");
                Amount("ChargeAmount", gross);
                BasisQuantity(price);
                if (price.PriceDiscount is { } discount)
                {
                    Start("AppliedTradeAllowanceCharge");
                    Indicator("ChargeIndicator", false);
                    Amount("ActualAmount", discount);
                    End();
                }

                End();
            }
            else if (price.PriceDiscount is not null)
            {
                throw new InvalidOperationException(
                    $"Line '{line.Id}' has an item price discount (BT-147) without a gross price (BT-148); CII cannot carry it.");
            }

            Start("NetPriceProductTradePrice");
            Amount("ChargeAmount", price.NetPrice);
            BasisQuantity(price);
            End();
            End();

            Start("SpecifiedLineTradeDelivery");
            Quantity("BilledQuantity", line.Quantity, line.UnitCode);
            End();

            Start("SpecifiedLineTradeSettlement");
            Start("ApplicableTradeTax");
            Text("TypeCode", "VAT");
            Text("CategoryCode", line.VatCategoryCode);
            Decimal("RateApplicablePercent", line.VatRate);
            End();
            Period("BillingSpecifiedPeriod", line.Period);
            foreach (var allowance in line.Allowances)
            {
                LineAllowanceCharge(allowance, isCharge: false);
            }

            foreach (var charge in line.Charges)
            {
                LineAllowanceCharge(charge, isCharge: true);
            }

            Start("SpecifiedTradeSettlementLineMonetarySummation");
            Amount("LineTotalAmount", line.NetAmount);
            End();
            if (line.ObjectIdentifier is { } objectId)
            {
                Start("AdditionalReferencedDocument");
                Text("IssuerAssignedID", objectId.Value);
                Text("TypeCode", ReferencedDocumentTypeCodes.InvoicedObject);
                Text("ReferenceTypeCode", objectId.SchemeId);
                End();
            }

            AccountingAccount(line.BuyerAccountingReference);
            End();

            End();
        }

        private void WriteAgreement(Invoice invoice)
        {
            Start("ApplicableHeaderTradeAgreement");
            Text("BuyerReference", invoice.BuyerReference);
            Party("SellerTradeParty", invoice.Seller);
            Party("BuyerTradeParty", invoice.Buyer);
            if (invoice.TaxRepresentative is { } representative)
            {
                Start("SellerTaxRepresentativeTradeParty");
                Text("Name", representative.Name);
                Address(representative.Address);
                TaxRegistration("VA", representative.VatIdentifier);
                End();
            }

            ReferencedDocument("SellerOrderReferencedDocument", invoice.SalesOrderReference);
            ReferencedDocument("BuyerOrderReferencedDocument", invoice.PurchaseOrderReference);
            ReferencedDocument("ContractReferencedDocument", invoice.ContractReference);
            foreach (var document in invoice.SupportingDocuments)
            {
                Start("AdditionalReferencedDocument");
                Text("IssuerAssignedID", document.Reference);
                Text("URIID", document.ExternalLocation);
                Text("TypeCode", ReferencedDocumentTypeCodes.SupportingDocument);
                Text("Name", document.Description);
                if (document.Attachment is { } attachment)
                {
                    Start("AttachmentBinaryObject");
                    w.WriteAttributeString("mimeCode", attachment.MimeCode);
                    w.WriteAttributeString("filename", attachment.FileName);
                    w.WriteString(Convert.ToBase64String(attachment.Content.Span));
                    End();
                }

                End();
            }

            if (invoice.TenderOrLotReference is { } tender)
            {
                Start("AdditionalReferencedDocument");
                Text("IssuerAssignedID", tender);
                Text("TypeCode", ReferencedDocumentTypeCodes.TenderOrLot);
                End();
            }

            if (invoice.InvoicedObjectIdentifier is { } objectId)
            {
                Start("AdditionalReferencedDocument");
                Text("IssuerAssignedID", objectId.Value);
                Text("TypeCode", ReferencedDocumentTypeCodes.InvoicedObject);
                Text("ReferenceTypeCode", objectId.SchemeId);
                End();
            }

            if (invoice.Project is { } project)
            {
                Start("SpecifiedProcuringProject");
                Text("ID", project.Id);
                Text("Name", project.Name);
                End();
            }

            End();
        }

        private void WriteDelivery(Invoice invoice)
        {
            Start("ApplicableHeaderTradeDelivery");
            if (invoice.Delivery is { } delivery)
            {
                if (delivery.Name is not null || delivery.LocationIdentifier is not null || delivery.Address is not null)
                {
                    Start("ShipToTradeParty");
                    PartyIdentifier(delivery.LocationIdentifier);
                    Text("Name", delivery.Name);
                    Address(delivery.Address);
                    End();
                }

                if (delivery.ActualDeliveryDate is { } date)
                {
                    Start("ActualDeliverySupplyChainEvent");
                    DateTime("OccurrenceDateTime", date);
                    End();
                }
            }

            ReferencedDocument("DespatchAdviceReferencedDocument", invoice.DespatchAdviceReference);
            ReferencedDocument("ReceivingAdviceReferencedDocument", invoice.ReceivingAdviceReference);
            End();
        }

        private void WriteSettlement(Invoice invoice)
        {
            var payment = invoice.PaymentInstructions;
            var directDebit = payment?.DirectDebit;

            Start("ApplicableHeaderTradeSettlement");
            Text("CreditorReferenceID", directDebit?.CreditorIdentifier);
            Text("PaymentReference", payment?.RemittanceInformation);
            Text("TaxCurrencyCode", invoice.VatAccountingCurrencyCode);
            Text("InvoiceCurrencyCode", invoice.CurrencyCode);
            if (invoice.Payee is { } payee)
            {
                Start("PayeeTradeParty");
                PartyIdentifier(payee.Identifier);
                Text("Name", payee.Name);
                if (payee.LegalRegistrationIdentifier is { } legal)
                {
                    Start("SpecifiedLegalOrganization");
                    Id("ID", legal);
                    End();
                }

                End();
            }

            if (payment is not null)
            {
                PaymentMeans(payment);
            }

            foreach (var entry in invoice.VatBreakdown)
            {
                Start("ApplicableTradeTax");
                Amount("CalculatedAmount", entry.TaxAmount);
                Text("TypeCode", "VAT");
                Text("ExemptionReason", entry.ExemptionReason);
                Amount("BasisAmount", entry.TaxableAmount);
                Text("CategoryCode", entry.CategoryCode);
                Text("ExemptionReasonCode", entry.ExemptionReasonCode);
                if (invoice.VatPointDate is { } taxPoint)
                {
                    Start("TaxPointDate");
                    w.WriteStartElement("udt", "DateString", Udt);
                    w.WriteAttributeString("format", CiiFormat.DateFormatCode);
                    w.WriteString(CiiFormat.Date(taxPoint));
                    w.WriteEndElement();
                    End();
                }

                Text("DueDateTypeCode", invoice.VatPointDateCode);
                Decimal("RateApplicablePercent", entry.Rate);
                End();
            }

            Period("BillingSpecifiedPeriod", invoice.InvoicingPeriod);
            foreach (var allowance in invoice.Allowances)
            {
                DocumentAllowanceCharge(allowance, isCharge: false);
            }

            foreach (var charge in invoice.Charges)
            {
                DocumentAllowanceCharge(charge, isCharge: true);
            }

            if (invoice.PaymentTerms is not null || invoice.PaymentDueDate is not null || directDebit?.MandateReference is not null)
            {
                Start("SpecifiedTradePaymentTerms");
                Text("Description", invoice.PaymentTerms);
                if (invoice.PaymentDueDate is { } due)
                {
                    DateTime("DueDateDateTime", due);
                }

                Text("DirectDebitMandateID", directDebit?.MandateReference);
                End();
            }

            var totals = invoice.Totals;
            Start("SpecifiedTradeSettlementHeaderMonetarySummation");
            Amount("LineTotalAmount", totals.LineNetTotal);
            Amount("ChargeTotalAmount", totals.ChargeTotal);
            Amount("AllowanceTotalAmount", totals.AllowanceTotal);
            Amount("TaxBasisTotalAmount", totals.TaxExclusiveTotal);
            if (totals.VatTotal is { } vatTotal)
            {
                Start("TaxTotalAmount");
                w.WriteAttributeString("currencyID", invoice.CurrencyCode);
                w.WriteString(CiiFormat.Amount(vatTotal));
                End();
            }

            if (totals.VatTotalInAccountingCurrency is { } accountingVat)
            {
                var currency = invoice.VatAccountingCurrencyCode ?? throw new InvalidOperationException(
                    "The VAT total in accounting currency (BT-111) needs the VAT accounting currency code (BT-6).");
                Start("TaxTotalAmount");
                w.WriteAttributeString("currencyID", currency);
                w.WriteString(CiiFormat.Amount(accountingVat));
                End();
            }

            Amount("RoundingAmount", totals.RoundingAmount);
            Amount("GrandTotalAmount", totals.TaxInclusiveTotal);
            Amount("TotalPrepaidAmount", totals.PrepaidAmount);
            Amount("DuePayableAmount", totals.AmountDue);
            End();

            foreach (var preceding in invoice.PrecedingInvoices)
            {
                Start("InvoiceReferencedDocument");
                Text("IssuerAssignedID", preceding.Number);
                if (preceding.IssueDate is { } issued)
                {
                    Start("FormattedIssueDateTime");
                    w.WriteStartElement("qdt", "DateTimeString", Qdt);
                    w.WriteAttributeString("format", CiiFormat.DateFormatCode);
                    w.WriteString(CiiFormat.Date(issued));
                    w.WriteEndElement();
                    End();
                }

                End();
            }

            AccountingAccount(invoice.BuyerAccountingReference);
            End();
        }

        private void PaymentMeans(PaymentInstructions payment)
        {
            var debitedAccount = payment.DirectDebit?.DebitedAccountIdentifier;
            if (payment.TypeCode is not { } typeCode)
            {
                if (payment.CreditTransfers.Count > 0 || payment.Card is not null || debitedAccount is not null)
                {
                    throw new InvalidOperationException(
                        "Payment instructions with accounts, a card or a debited account need a payment means type code (BT-81).");
                }

                return;
            }

            // CII has one payment means per account: each credit transfer (BG-17) gets its own element, which repeats
            // BT-81 and BT-82. Card and debited account go into the first one.
            var count = Math.Max(1, payment.CreditTransfers.Count);
            for (var i = 0; i < count; i++)
            {
                Start("SpecifiedTradeSettlementPaymentMeans");
                Text("TypeCode", typeCode);
                Text("Information", payment.TypeText);
                if (i == 0 && payment.Card is { } card)
                {
                    Start("ApplicableTradeSettlementFinancialCard");
                    Text("ID", card.PrimaryAccountNumber);
                    Text("CardholderName", card.HolderName);
                    End();
                }

                if (i == 0 && debitedAccount is not null)
                {
                    Start("PayerPartyDebtorFinancialAccount");
                    Text("IBANID", debitedAccount);
                    End();
                }

                if (i < payment.CreditTransfers.Count)
                {
                    var transfer = payment.CreditTransfers[i];
                    if (transfer.Iban is not null || transfer.AccountName is not null || transfer.ProprietaryId is not null)
                    {
                        Start("PayeePartyCreditorFinancialAccount");
                        Text("IBANID", transfer.Iban);
                        Text("AccountName", transfer.AccountName);
                        Text("ProprietaryID", transfer.ProprietaryId);
                        End();
                    }

                    if (transfer.ServiceProviderIdentifier is { } bic)
                    {
                        Start("PayeeSpecifiedCreditorFinancialInstitution");
                        Text("BICID", bic);
                        End();
                    }
                }

                End();
            }
        }

        private void Party(string name, Party party)
        {
            Start(name);
            foreach (var identifier in party.Identifiers)
            {
                if (identifier.SchemeId is null)
                {
                    Text("ID", identifier.Value);
                }
            }

            foreach (var identifier in party.Identifiers)
            {
                if (identifier.SchemeId is not null)
                {
                    Id("GlobalID", identifier);
                }
            }

            Text("Name", party.Name);
            Text("Description", party.AdditionalLegalInformation);
            if (party.LegalRegistrationIdentifier is not null || party.TradingName is not null)
            {
                Start("SpecifiedLegalOrganization");
                Id("ID", party.LegalRegistrationIdentifier);
                Text("TradingBusinessName", party.TradingName);
                End();
            }

            if (party.Contact is { } contact)
            {
                Start("DefinedTradeContact");
                Text("PersonName", contact.Name);
                Text("DepartmentName", contact.DepartmentName);
                if (contact.Telephone is { } telephone)
                {
                    Start("TelephoneUniversalCommunication");
                    Text("CompleteNumber", telephone);
                    End();
                }

                if (contact.Email is { } email)
                {
                    Start("EmailURIUniversalCommunication");
                    Text("URIID", email);
                    End();
                }

                End();
            }

            Address(party.Address);
            if (party.ElectronicAddress is { } electronic)
            {
                Start("URIUniversalCommunication");
                Id("URIID", electronic);
                End();
            }

            TaxRegistration("VA", party.VatIdentifier);
            TaxRegistration("FC", party.TaxRegistrationIdentifier);
            End();
        }

        private void PartyIdentifier(Identifier? identifier)
        {
            if (identifier is null)
            {
                return;
            }

            if (identifier.SchemeId is null)
            {
                Text("ID", identifier.Value);
            }
            else
            {
                Id("GlobalID", identifier);
            }
        }

        private void TaxRegistration(string scheme, string? value)
        {
            if (value is null)
            {
                return;
            }

            Start("SpecifiedTaxRegistration");
            Id("ID", new Identifier(value, scheme));
            End();
        }

        private void Address(PostalAddress? address)
        {
            if (address is null)
            {
                return;
            }

            Start("PostalTradeAddress");
            Text("PostcodeCode", address.PostCode);
            Text("LineOne", address.Line1);
            Text("LineTwo", address.Line2);
            Text("LineThree", address.Line3);
            Text("CityName", address.City);
            Text("CountryID", address.CountryCode);
            Text("CountrySubDivisionName", address.CountrySubdivision);
            End();
        }

        private void LineAllowanceCharge(LineAllowanceCharge item, bool isCharge)
        {
            Start("SpecifiedTradeAllowanceCharge");
            Indicator("ChargeIndicator", isCharge);
            Decimal("CalculationPercent", item.Percentage);
            Amount("BasisAmount", item.BaseAmount);
            Amount("ActualAmount", item.Amount);
            Text("ReasonCode", item.ReasonCode);
            Text("Reason", item.Reason);
            End();
        }

        private void DocumentAllowanceCharge(DocumentAllowanceCharge item, bool isCharge)
        {
            Start("SpecifiedTradeAllowanceCharge");
            Indicator("ChargeIndicator", isCharge);
            Decimal("CalculationPercent", item.Percentage);
            Amount("BasisAmount", item.BaseAmount);
            Amount("ActualAmount", item.Amount);
            Text("ReasonCode", item.ReasonCode);
            Text("Reason", item.Reason);
            if (item.VatCategoryCode is { } category)
            {
                Start("CategoryTradeTax");
                Text("TypeCode", "VAT");
                Text("CategoryCode", category);
                Decimal("RateApplicablePercent", item.VatRate);
                End();
            }
            else if (item.VatRate is not null)
            {
                throw new InvalidOperationException(
                    "A document level allowance or charge has a VAT rate but no VAT category code; CII cannot carry it.");
            }

            End();
        }

        private void BasisQuantity(PriceDetails price)
        {
            if (price.BaseQuantity is { } quantity)
            {
                Quantity("BasisQuantity", quantity, price.BaseQuantityUnitCode);
            }
            else if (price.BaseQuantityUnitCode is not null)
            {
                throw new InvalidOperationException(
                    "An item price base quantity unit (BT-150) needs a base quantity (BT-149); CII cannot carry it alone.");
            }
        }

        private void Period(string name, Period? period)
        {
            if (period is null)
            {
                return;
            }

            Start(name);
            if (period.Start is { } start)
            {
                DateTime("StartDateTime", start);
            }

            if (period.End is { } end)
            {
                DateTime("EndDateTime", end);
            }

            End();
        }

        private void ReferencedDocument(string name, string? issuerAssignedId)
        {
            if (issuerAssignedId is null)
            {
                return;
            }

            Start(name);
            Text("IssuerAssignedID", issuerAssignedId);
            End();
        }

        private void AccountingAccount(string? reference)
        {
            if (reference is null)
            {
                return;
            }

            Start("ReceivableSpecifiedTradeAccountingAccount");
            Text("ID", reference);
            End();
        }

        private void DateTime(string name, DateOnly date)
        {
            Start(name);
            w.WriteStartElement("udt", "DateTimeString", Udt);
            w.WriteAttributeString("format", CiiFormat.DateFormatCode);
            w.WriteString(CiiFormat.Date(date));
            w.WriteEndElement();
            End();
        }

        private void Indicator(string name, bool value)
        {
            Start(name);
            w.WriteElementString("udt", "Indicator", Udt, value ? "true" : "false");
            End();
        }

        private void Quantity(string name, decimal value, string? unitCode)
        {
            Start(name);
            Attribute("unitCode", unitCode);
            w.WriteString(CiiFormat.Decimal(value));
            End();
        }

        private void Amount(string name, decimal? value)
        {
            if (value is { } amount)
            {
                w.WriteElementString("ram", name, Ram, CiiFormat.Amount(amount));
            }
        }

        private void Decimal(string name, decimal? value)
        {
            if (value is { } number)
            {
                w.WriteElementString("ram", name, Ram, CiiFormat.Decimal(number));
            }
        }

        private void Id(string name, Identifier? identifier)
        {
            if (identifier is null)
            {
                return;
            }

            Start(name);
            Attribute("schemeID", identifier.SchemeId);
            w.WriteString(identifier.Value);
            End();
        }

        private void Text(string name, string? value)
        {
            if (value is not null)
            {
                w.WriteElementString("ram", name, Ram, value);
            }
        }

        private void Attribute(string name, string? value)
        {
            if (value is not null)
            {
                w.WriteAttributeString(name, value);
            }
        }

        private void Start(string name) => w.WriteStartElement("ram", name, Ram);

        private void End() => w.WriteEndElement();
    }
}
