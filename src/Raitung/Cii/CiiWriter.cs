using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Cii;

/// <summary>
/// Writes an <see cref="Invoice"/> as UN/CEFACT Cross Industry Invoice. Factur-X defaults to 1.09.2.
/// </summary>
/// <remarks>
/// The writer preserves the model's supplied amounts. Use <see cref="Calculation.InvoiceCalculator.Calculate"/>
/// to derive totals from applied net prices when needed. The output is deterministic, in UTF-8 without byte order
/// mark, <c>\n</c> line ends, two spaces of indentation, fixed namespace prefixes, invariant number formatting.
/// <para>
/// The writer never writes an empty element: text that is empty or only white space counts as absent, and an
/// optional group whose children are all absent is left out (EN 16931 rule PEPPOL-EN16931-R008). The exceptions are
/// <c>ram:ApplicableHeaderTradeDelivery</c>, which the schema requires even when the invoice has no delivery
/// information (BG-13, BT-16, BT-15), and <c>ram:SpecifiedLineTradeSettlement</c> on a line that
/// leaves out all that it holds. Factur-X 1.10 permits omitting both groups.
/// </para>
/// <para>
/// XRechnung uses the CII D16B schema, which has room for one preceding invoice (BG-3). The writer refuses an XRechnung
/// with several. UBL and the Factur-X profiles other than MINIMUM carry all of them.
/// </para>
/// </remarks>
public static partial class CiiWriter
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
    /// <param name="output">The caller's stream. It stays open on success and failure.</param>
    /// <remarks>
    /// Serialization finishes in memory before the first write. A serialization error leaves the stream unchanged.
    /// If the stream itself fails while writing or flushing, it may already have accepted some or all of the XML.
    /// </remarks>
    /// <exception cref="ArgumentException">An invoice field contains an invalid XML character.</exception>
    /// <exception cref="InvalidOperationException">The invoice holds data CII cannot carry.</exception>
    public static void Write(Invoice invoice, Stream output) => Write(invoice, output, FacturXRelease.V1092);

    /// <summary>Writes CII for the selected Factur-X release. BT-24 alone cannot select a release.</summary>
    /// <param name="invoice">The invoice with its supplied amounts.</param>
    /// <param name="output">The caller's stream. Serialization completes before the first write. The stream stays open.</param>
    /// <param name="release">The Factur-X release. XRechnung keeps its D16B binding.</param>
    /// <exception cref="ArgumentOutOfRangeException">The release is unknown.</exception>
    /// <exception cref="ArgumentException">An invoice field contains an invalid XML character.</exception>
    /// <exception cref="InvalidOperationException">The target cannot carry the supplied data.</exception>
    public static void Write(Invoice invoice, Stream output, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(output);
        using var buffer = new XmlBuffer();
        Serialize(invoice, buffer, release);
        buffer.WriteTo(output);
        output.Flush();
    }

    /// <summary>Writes the invoice to a byte array.</summary>
    /// <param name="invoice">The invoice.</param>
    /// <returns>The UTF-8 encoded XML.</returns>
    /// <exception cref="ArgumentException">An invoice field contains an invalid XML character.</exception>
    /// <exception cref="InvalidOperationException">The invoice holds data CII cannot carry.</exception>
    public static byte[] ToBytes(Invoice invoice) => ToBytes(invoice, FacturXRelease.V1092);

    /// <summary>Writes CII for the selected Factur-X release. BT-24 alone cannot select a release.</summary>
    /// <param name="invoice">The invoice with its supplied amounts.</param>
    /// <param name="release">The Factur-X release. XRechnung keeps its D16B binding.</param>
    /// <returns>The UTF-8 encoded XML.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The release is unknown.</exception>
    /// <exception cref="ArgumentException">An invoice field contains an invalid XML character.</exception>
    /// <exception cref="InvalidOperationException">The target cannot carry the supplied data.</exception>
    public static byte[] ToBytes(Invoice invoice, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        using var buffer = new XmlBuffer();
        Serialize(invoice, buffer, release);
        return buffer.ToArray();
    }

    private static void Serialize(Invoice invoice, Stream buffer, FacturXRelease release)
    {
        if (release is not (FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(release), release, "Unsupported Factur-X release.");
        }

        if (invoice.ThirdPartyPayments.Count > 0 || invoice.Lines.Any(line => line.SubLines.Count > 0))
        {
            throw new InvalidOperationException("XRechnung sub invoice lines (BG-DEX-01) and third party payments (BG-DEX-09) can only be written as UBL Invoice.");
        }

        if (HoldsOnePrecedingInvoice(invoice) && invoice.PrecedingInvoices.Count(IsWritten) > 1)
        {
            throw new InvalidOperationException("An XRechnung in CII has room for only one preceding invoice (BG-3). Write the invoice as UBL to keep all of them.");
        }

        using var writer = XmlWriter.Create(buffer, s_settings);
        new Writer(writer, InvoiceProfiles.Find(invoice.SpecificationIdentifier), release).WriteInvoice(invoice);
    }

    // KoSIT checks every XRechnung in CII against D16B, whose InvoiceReferencedDocument is not repeatable.
    private static bool HoldsOnePrecedingInvoice(Invoice invoice) => XRechnungInvoice.IsXRechnung(invoice.SpecificationIdentifier);

    internal static bool IsWritten(PrecedingInvoiceReference reference) => reference.IssueDate.HasValue || !string.IsNullOrWhiteSpace(reference.Number);

    // XmlWriter already emits blocks of UTF-8. Keep each block once, without growing a contiguous buffer or
    // requesting a second copy for stream output. Only ToBytes needs to join the blocks of a large invoice.
    private sealed class XmlBuffer : Stream
    {
        private readonly List<byte[]> _blocks = [];

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!buffer.IsEmpty)
            {
                _blocks.Add(buffer.ToArray());
            }
        }

        public void WriteTo(Stream output)
        {
            foreach (var block in _blocks)
            {
                output.Write(block, 0, block.Length);
            }
        }

        public byte[] ToArray()
        {
            if (_blocks.Count == 1)
            {
                return _blocks[0];
            }

            var result = new byte[_blocks.Sum(block => block.Length)];
            var offset = 0;
            foreach (var block in _blocks)
            {
                block.CopyTo(result, offset);
                offset += block.Length;
            }

            return result;
        }
    }

    private sealed partial class Writer(XmlWriter w, InvoiceProfile? profile, FacturXRelease release)
    {
        private const string Rsm = CiiNamespaces.Rsm;
        private const string Ram = CiiNamespaces.Ram;
        private const string Udt = CiiNamespaces.Udt;
        private const string Qdt = CiiNamespaces.Qdt;

        private readonly List<Element> _open = [];

        public void WriteInvoice(Invoice invoice)
        {
            w.WriteStartDocument();
            w.WriteStartElement("rsm", CiiNamespaces.RootElement, Rsm);
            w.WriteAttributeString("xmlns", "rsm", null, Rsm);
            w.WriteAttributeString("xmlns", "qdt", null, Qdt);
            w.WriteAttributeString("xmlns", "ram", null, Ram);
            w.WriteAttributeString("xmlns", "udt", null, Udt);

            Start("rsm", "ExchangedDocumentContext", Rsm);
            if (invoice.BusinessProcessType is { } process)
            {
                Start("BusinessProcessSpecifiedDocumentContextParameter");
                Text("ID", process);
                End();
            }

            Start("GuidelineSpecifiedDocumentContextParameter");
            Text("ID", invoice.SpecificationIdentifier);
            End();
            End();

            Start("rsm", "ExchangedDocument", Rsm);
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

            End();

            Start("rsm", "SupplyChainTradeTransaction", Rsm, required: true);
            foreach (var line in invoice.Lines)
            {
                WriteLine(line, CiiFormat.CarriesLineExemption(invoice.SpecificationIdentifier));
            }

            WriteAgreement(invoice);
            WriteDelivery(invoice);
            WriteSettlement(invoice);
            End();

            w.WriteEndElement();
            w.WriteEndDocument();
        }

        private void WriteLine(InvoiceLine line, bool carriesExemption)
        {
            foreach (var problem in LineOmissions.Problems(line))
            {
                throw new InvalidOperationException($"Line '{line.Id}', {problem.Path} ({problem.Term}): {problem.Reason}");
            }

            Start("IncludedSupplyChainTradeLineItem");

            Start("AssociatedDocumentLineDocument");
            Text("LineID", line.Id);
            if (line.ParentLineId is not null || line.SubtypeCode is not null)
            {
                RequireExtended("BT-X-304 / BT-X-8");
                Text("ParentLineID", line.ParentLineId);
                Text("LineStatusReasonCode", line.SubtypeCode);
            }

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
                CharacteristicCode(attribute);
                Text("Description", attribute.Name);
                if (attribute.Measure is { } measure)
                {
                    RequireExtended("BT-X-12");
                    Quantity("ValueMeasure", measure, attribute.MeasureUnitCode);
                }

                Text("Value", attribute.Value);
                End();
            }

            foreach (var classification in item.Classifications)
            {
                Start("DesignatedProductClassification");
                Start("ClassCode");
                Attribute("listID", classification.ListId);
                Attribute("listVersionID", classification.ListVersionId);
                Content(classification.Code);
                End();
                End();
            }

            foreach (var instance in item.Instances)
            {
                RequireExtended("BG-X-84");
                Start("IndividualTradeProductInstance");
                Text("BatchID", instance.BatchId);
                Text("SupplierAssignedSerialID", instance.SerialNumber);
                End();
            }

            if (item.OriginCountryCode is { } origin)
            {
                Start("OriginTradeCountry");
                Text("ID", origin);
                End();
            }

            foreach (var component in item.Components)
            {
                RequireExtended("BG-X-1");
                Component(component);
            }

            End();

            Start("SpecifiedLineTradeAgreement");
            if (line.PurchaseOrderLineReference is { } orderLine)
            {
                Start("BuyerOrderReferencedDocument");
                Text("LineID", orderLine);
                End();
            }

            if (line.Quotation is { } quotation)
            {
                RequireExtended("BG-X-47");
                Quotation(quotation.Id, quotation.LineId, quotation.IssueDate);
            }

            Prices(line);
            End();

            Start("SpecifiedLineTradeDelivery");
            if (line.Quantity is { } quantity)
            {
                Quantity("BilledQuantity", quantity, line.UnitCode);
            }

            End();

            // 1.09.2 requires the element even if a GROUP line leaves out all that it holds.
            Start("ram", "SpecifiedLineTradeSettlement", Ram, required: release != FacturXRelease.V110);
            if (line.HasVat())
            {
                LineTax(line, carriesExemption);
            }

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
            if (line.AmountIncludingVat is { } total)
            {
                RequireExtended("BT-X-330");
                Amount("GrandTotalAmount", total);
            }

            End();
            // The reader takes the last object as BT-128.
            foreach (var other in line.AdditionalObjects)
            {
                if (!string.IsNullOrWhiteSpace(other.Identifier.Value))
                {
                    ObjectReference(other.Identifier, other.TypeCode);
                }
            }

            if (line.ObjectIdentifier is { } objectId)
            {
                ObjectReference(objectId, line.ObjectTypeCode);
            }

            AccountingAccount(line.BuyerAccountingReference);
            End();

            End();
        }

        private void LineTax(InvoiceLine line, bool carriesExemption)
        {
            Start("ApplicableTradeTax");
            Text("TypeCode", "VAT");
            if (line.VatExemptionReason is not null || line.VatExemptionReasonCode is not null)
            {
                if (!carriesExemption)
                {
                    throw new InvalidOperationException("BT-X-96 / BT-X-97 requires the Factur-X EXTENDED profile or XRechnung 3.0 (BT-24).");
                }

                Text("ExemptionReason", line.VatExemptionReason);
            }

            Text("CategoryCode", line.VatCategoryCode);
            if (line.VatExemptionReasonCode is not null)
            {
                Text("ExemptionReasonCode", line.VatExemptionReasonCode);
            }

            Decimal("RateApplicablePercent", line.VatRate);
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
            if (invoice.Quotation is { } quotation)
            {
                RequireExtended("BG-X-61");
                Quotation(quotation.Id, null, quotation.IssueDate);
            }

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
                    Attribute("mimeCode", attachment.MimeCode);
                    Attribute("filename", attachment.FileName);
                    BinaryContent(attachment.Content);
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

            // The reader takes the last object as BT-18.
            foreach (var other in invoice.AdditionalInvoicedObjectIdentifiers)
            {
                if (!string.IsNullOrWhiteSpace(other.Value))
                {
                    ObjectReference(other, ReferencedDocumentTypeCodes.InvoicedObject);
                }
            }

            if (invoice.InvoicedObjectIdentifier is { } objectId)
            {
                ObjectReference(objectId, ReferencedDocumentTypeCodes.InvoicedObject);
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
            var required = release == FacturXRelease.V1092 || profile is null || profile == InvoiceProfiles.XRechnung;
            Start("ram", "ApplicableHeaderTradeDelivery", Ram, required);
            if (invoice.Delivery is { } delivery)
            {
                if (delivery.Details is not null)
                {
                    RequireExtended("BG-13 details");
                    ExtendedParty("ShipToTradeParty", delivery.ToExtendedParty());
                }
                else if (delivery.Name is not null || delivery.LocationIdentifier is not null || delivery.Address is not null)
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
            if (invoice.InvoiceIssuerReference is { } reference)
            {
                RequireExtended("BT-X-204");
                Text("InvoiceIssuerReference", reference);
            }

            if (invoice.Invoicee is { } invoicee)
            {
                RequireExtended("BG-X-36");
                ExtendedParty("InvoiceeTradeParty", invoicee);
            }

            if (invoice.Payee is { Details: not null } detailed)
            {
                RequireExtended("BG-10 details");
                ExtendedParty("PayeeTradeParty", detailed.ToExtendedParty());
            }
            else if (invoice.Payee is { } payee)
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

            if (invoice.Payer is { } payer)
            {
                RequireExtended("BG-X-73");
                ExtendedParty("PayerTradeParty", payer);
            }

            if (invoice.CurrencyExchange is { } exchange)
            {
                RequireExtended("BG-X-41");
                Start("TaxApplicableTradeCurrencyExchange");
                Text("SourceCurrencyCode", exchange.SourceCurrencyCode);
                Text("TargetCurrencyCode", exchange.TargetCurrencyCode);
                Decimal("ConversionRate", exchange.Rate);
                if (exchange.Date is { } date)
                {
                    DateTime("ConversionRateDateTime", date);
                }

                End();
            }

            if (payment is not null)
            {
                PaymentMeans(payment);
            }

            if (invoice.VatBreakdown.Count == 0)
            {
                CheckCharacters(invoice.VatPointDateCode, "ApplicableTradeTax/DueDateTypeCode (BT-8)");
            }

            var firstEntry = true;
            foreach (var entry in invoice.VatBreakdown)
            {
                Start("ApplicableTradeTax");
                Amount("CalculatedAmount", entry.TaxAmount);
                Text("TypeCode", "VAT");
                Text("ExemptionReason", entry.ExemptionReason);
                Amount("BasisAmount", entry.TaxableAmount);
                Text("CategoryCode", entry.CategoryCode);
                Text("ExemptionReasonCode", entry.ExemptionReasonCode);

                // CII-SR-461: BT-7 at most once, so only in the first breakdown; BT-8 may repeat with the same value.
                if (firstEntry && invoice.VatPointDate is { } taxPoint)
                {
                    Start("TaxPointDate");
                    Start("udt", "DateString", Udt);
                    Attribute("format", CiiFormat.DateFormatCode);
                    Content(CiiFormat.Date(taxPoint));
                    End();
                    End();
                }

                Text("DueDateTypeCode", invoice.VatPointDateCode);
                Decimal("RateApplicablePercent", entry.Rate);
                InclusiveAmount(entry.TaxableAmountIncludingVat, "BT-X-629");
                End();
                firstEntry = false;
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

            foreach (var fee in invoice.LogisticsServiceCharges)
            {
                LogisticsCharge(fee);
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
            if (!InvoiceProfiles.Minimum.Matches(invoice.SpecificationIdentifier))
            {
                Amount("LineTotalAmount", totals.LineNetTotal ?? throw new InvalidOperationException("BT-106 is required outside Factur-X MINIMUM."));
                Amount("ChargeTotalAmount", totals.ChargeTotal);
                Amount("AllowanceTotalAmount", totals.AllowanceTotal);
            }

            Amount("TaxBasisTotalAmount", totals.TaxExclusiveTotal);
            if (totals.VatTotal is { } vatTotal)
            {
                Start("TaxTotalAmount");
                Attribute("currencyID", invoice.CurrencyCode);
                Content(CiiFormat.Amount(vatTotal));
                End();
            }

            if (totals.VatTotalInAccountingCurrency is { } accountingVat)
            {
                var currency = invoice.VatAccountingCurrencyCode ?? throw new InvalidOperationException(
                    "The VAT total in accounting currency (BT-111) needs the VAT accounting currency code (BT-6).");
                Start("TaxTotalAmount");
                Attribute("currencyID", currency);
                Content(CiiFormat.Amount(accountingVat));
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
                    FormattedDate("FormattedIssueDateTime", issued);
                }

                End();
            }

            AccountingAccount(invoice.BuyerAccountingReference);
            foreach (var advance in invoice.AdvancePayments)
            {
                AdvancePayment(advance);
            }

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

                CheckCharacters(payment.TypeText, "SpecifiedTradeSettlementPaymentMeans/Information (BT-82)");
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
            PartyIdentifiers(party.Identifiers);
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

        private void PartyIdentifiers(ValueList<Identifier> identifiers)
        {
            foreach (var identifier in identifiers)
            {
                if (identifier.SchemeId is null)
                {
                    Text("ID", identifier.Value);
                }
            }

            foreach (var identifier in identifiers)
            {
                if (identifier.SchemeId is not null)
                {
                    Id("GlobalID", identifier);
                }
            }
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
            RequireAmount(item.Amount, AdjustmentAmounts.LineTerm(isCharge));
            Start("SpecifiedTradeAllowanceCharge");
            Indicator("ChargeIndicator", isCharge);
            Decimal("CalculationPercent", item.Percentage);
            Amount("BasisAmount", item.BaseAmount);
            Amount("ActualAmount", item.Amount);
            AdjustmentCode(item.ReasonCode, item.NonVatTaxCode, isCharge, "BT-193");
            Text("Reason", item.Reason);
            InclusiveTax("CategoryTradeTax", item.AmountIncludingVat, isCharge ? "BT-X-626" : "BT-X-625");
            End();
        }

        private static void RequireAmount(decimal? amount, string term)
        {
            if (amount is null)
            {
                throw new InvalidOperationException($"{term}: {AdjustmentAmounts.MissingReason}");
            }
        }

        private void DocumentAllowanceCharge(DocumentAllowanceCharge item, bool isCharge)
        {
            RequireAmount(item.Amount, AdjustmentAmounts.DocumentTerm(isCharge));
            Start("SpecifiedTradeAllowanceCharge");
            Indicator("ChargeIndicator", isCharge);
            Decimal("CalculationPercent", item.Percentage);
            Amount("BasisAmount", item.BaseAmount);
            Amount("ActualAmount", item.Amount);
            AdjustmentCode(item.ReasonCode, item.NonVatTaxCode, isCharge, "BT-177");
            Text("Reason", item.Reason);
            if (item.VatExemptionReason is not null || item.VatExemptionReasonCode is not null)
            {
                RequireExtended("BT-173 to BT-176");
                RequireValue(item.VatCategoryCode, "BT-95 / BT-102");
            }

            if (item.VatCategoryCode is { } category)
            {
                if (item.AmountIncludingVat is not null)
                {
                    RequireValue(category, "BT-95 / BT-102");
                }

                Start("CategoryTradeTax");
                Text("TypeCode", "VAT");
                Text("ExemptionReason", item.VatExemptionReason);
                Text("CategoryCode", category);
                Text("ExemptionReasonCode", item.VatExemptionReasonCode);
                Decimal("RateApplicablePercent", item.VatRate);
                InclusiveAmount(item.AmountIncludingVat, isCharge ? "BT-X-628" : "BT-X-627");
                End();
            }
            else if (item.AmountIncludingVat is not null)
            {
                throw new InvalidOperationException("BT-X-627 / BT-X-628 needs a VAT category (BT-95 / BT-102).");
            }
            else if (item.VatRate is not null)
            {
                throw new InvalidOperationException(
                    "A document level allowance or charge has a VAT rate but no VAT category code; CII cannot carry it.");
            }

            End();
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
            Start("udt", "DateTimeString", Udt);
            Attribute("format", CiiFormat.DateFormatCode);
            Content(CiiFormat.Date(date));
            End();
            End();
        }

        private void Indicator(string name, bool value)
        {
            Start(name);
            Start("udt", "Indicator", Udt);
            Content(value ? "true" : "false");
            End();
            End();
        }

        private void Quantity(string name, decimal value, string? unitCode)
        {
            Start(name);
            Attribute("unitCode", unitCode);
            Content(CiiFormat.Decimal(value));
            End();
        }

        private void Amount(string name, decimal? value)
        {
            if (value is { } amount)
            {
                Text(name, CiiFormat.Amount(amount));
            }
        }

        private void Decimal(string name, decimal? value)
        {
            if (value is { } number)
            {
                Text(name, CiiFormat.Decimal(number));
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
            Content(identifier.Value);
            End();
        }

        private void Text(string name, string? value)
        {
            Start(name);
            Content(value);
            End();
        }

        private void Attribute(string name, string? value)
        {
            CheckCharacters(value, name, isAttribute: true);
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
            CheckCharacters(value);
            if (!string.IsNullOrWhiteSpace(value))
            {
                Flush();
                w.WriteString(value);
            }
        }

        private void CheckCharacters(string? value, string? field = null, bool isAttribute = false)
        {
            if (value is null)
            {
                return;
            }

            // Check before omitting white space. Vertical tab and form feed are white space but illegal in XML.
            try
            {
                XmlConvert.VerifyXmlChars(value);
            }
            catch (XmlException ex)
            {
                var path = string.Join('/', _open.Select(element => element.Name));
                if (field is not null)
                {
                    path += (isAttribute ? "/@" : "/") + field;
                }

                throw new ArgumentException($"Invalid XML in {path}. {ex.Message}", nameof(value), ex);
            }
        }

        private void BinaryContent(ReadOnlyMemory<byte> content)
        {
            if (content.IsEmpty)
            {
                return;
            }

            Flush();
            if (MemoryMarshal.TryGetArray(content, out var bytes))
            {
                w.WriteBase64(bytes.Array!, bytes.Offset, bytes.Count);
                return;
            }

            // WriteBase64 needs an array, even if the caller supplied memory backed by a custom memory manager.
            var remaining = content.Span;
            var block = new byte[Math.Min(remaining.Length, 3 * 4096)];
            while (!remaining.IsEmpty)
            {
                var count = Math.Min(remaining.Length, block.Length);
                remaining[..count].CopyTo(block);
                w.WriteBase64(block, 0, count);
                remaining = remaining[count..];
            }
        }

        private void Start(string name) => Start("ram", name, Ram);

        /// <summary>
        /// Opens an element. It is written only once it gets content, so that an element whose children are all absent
        /// leaves no trace; a <paramref name="required"/> element is written at once.
        /// </summary>
        private void Start(string prefix, string name, string ns, bool required = false)
        {
            _open.Add(new Element(prefix, name, ns));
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
}
