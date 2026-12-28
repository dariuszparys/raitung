using System.Xml;
using System.Xml.Linq;
using Raitung.CodeLists;

namespace Raitung.Cii;

/// <summary>Reads a UN/CEFACT Cross Industry Invoice into an <see cref="Invoice"/>.</summary>
/// <remarks>
/// <para>
/// The reader is tolerant: inside each parent it accepts child elements in any order, skips elements it does not
/// know, and accepts every optional element being absent. It does not validate; use <see cref="CiiSchemaValidator"/>
/// for the schema and a business-rule validator for the rules.
/// </para>
/// <para>
/// It fails with an <see cref="InvoiceReadException"/> only when the model cannot be built: the document is not
/// well-formed, its root is not a CII invoice, an element the schema requires for the model is missing, or a number or
/// date cannot be represented, or the supplied price groups are ambiguous.
/// </para>
/// <para>
/// The issue date (BT-2) can include a time (UNTDID 2379 formats 203, 204, 205 and 208), as EN 16931:2026 may use for the
/// issue time (BT-166). <see cref="Invoice.IssueDate"/> is the date as written, without a time zone conversion, and the
/// time is not kept. The delivery, due, period, VAT point and preceding invoice dates must have format 102. An optional
/// date that only Factur-X EXTENDED defines is <see langword="null"/> in another format.
/// </para>
/// <para>
/// When a document has several payment terms, <see cref="Invoice.PaymentDueDate"/> and <see cref="Invoice.PaymentTerms"/>
/// come from the net term, whatever the order. A term with a structured discount never supplies the due date in
/// Factur-X EXTENDED. The date is <see langword="null"/> when the other terms disagree on it or when a term covers only
/// part of the amount due.
/// </para>
/// </remarks>
public static partial class CiiReader
{
    /// <summary>Reads an invoice from a stream.</summary>
    /// <param name="input">The stream with the XML document.</param>
    /// <returns>The invoice.</returns>
    /// <exception cref="InvoiceReadException">The document cannot be read into the model.</exception>
    public static Invoice Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var reader = XmlReader.Create(input, SecureXml.ReaderSettings());
        try
        {
            return new Reader(reader).ReadDocument();
        }
        catch (XmlException exception)
        {
            throw new InvoiceReadException(
                new ValidationIssue
                {
                    Kind = IssueKind.Format,
                    Severity = IssueSeverity.Error,
                    Message = $"The document is not well-formed XML: {exception.Message}",
                    LineNumber = exception.LineNumber,
                    LinePosition = exception.LinePosition,
                },
                exception);
        }
    }

    /// <summary>Reads an invoice from a byte array.</summary>
    /// <param name="xml">The UTF-8 (or otherwise declared) encoded XML document.</param>
    /// <returns>The invoice.</returns>
    /// <exception cref="InvoiceReadException">The document cannot be read into the model.</exception>
    public static Invoice Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        using var stream = new MemoryStream(xml, writable: false);
        return Read(stream);
    }

    internal sealed partial class Reader(XmlReader r)
    {
        private const string Rsm = CiiNamespaces.Rsm;
        private const string Ram = CiiNamespaces.Ram;
        private const string Udt = CiiNamespaces.Udt;
        private const string Qdt = CiiNamespaces.Qdt;

        // Header data collected while walking the tree; the invoice is built at the end.
        private string? _number;
        private DateOnly? _issueDate;
        private string? _typeCode;
        private string? _specificationIdentifier;
        private string? _businessProcess;
        private readonly List<Note> _notes = [];
        private readonly List<InvoiceLine> _lines = [];
        private readonly List<AdvancePayment> _advancePayments = [];
        private ExtendedParty? _invoicee;
        private ExtendedParty? _payer;
        private CurrencyExchange? _exchange;
        private string? _issuerReference;
        private List<XElement>? _beforeProfile;
        private bool _extended;
        private bool _lineExemption;
        private string? _buyerReference;
        private Party? _seller;
        private Party? _buyer;
        private TaxRepresentative? _taxRepresentative;
        private string? _salesOrder;
        private string? _purchaseOrder;
        private string? _contract;
        private readonly List<SupportingDocument> _supportingDocuments = [];
        private string? _tenderOrLot;
        private readonly List<Identifier> _invoicedObjects = [];
        private QuotationReference? _quotation;
        private ProjectReference? _project;
        private Delivery? _delivery;
        private string? _despatchAdvice;
        private string? _receivingAdvice;
        private string? _creditorReference;
        private string? _paymentReference;
        private string? _taxCurrency;
        private string? _currency;
        private Payee? _payee;
        private readonly List<PaymentMeansData> _paymentMeans = [];
        private readonly List<VatBreakdown> _vatBreakdown = [];
        private DateOnly? _vatPointDate;
        private string? _vatPointDateCode;
        private Period? _invoicingPeriod;
        private readonly List<DocumentAllowanceCharge> _allowances = [];
        private readonly List<DocumentAllowanceCharge> _charges = [];
        private readonly List<LogisticsServiceCharge> _logistics = [];
        private readonly List<PaymentTermData> _paymentTerms = [];
        private string? _mandate;
        private TotalsData? _totals;
        private readonly List<PrecedingInvoiceReference> _preceding = [];
        private string? _buyerAccounting;

        public Invoice ReadDocument()
        {
            r.MoveToContent();
            if (r.NodeType != XmlNodeType.Element || r.LocalName != CiiNamespaces.RootElement || r.NamespaceURI != Rsm)
            {
                throw Error($"The root element is {{{r.NamespaceURI}}}{r.LocalName}, not a CII invoice ({{{Rsm}}}{CiiNamespaces.RootElement}).");
            }

            var root = Position();
            Children(Rsm, name =>
            {
                switch (name)
                {
                    case "ExchangedDocumentContext":
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "BusinessProcessSpecifiedDocumentContextParameter":
                                    _businessProcess = ContextParameter();
                                    break;
                                case "GuidelineSpecifiedDocumentContextParameter":
                                    _specificationIdentifier = ContextParameter();
                                    _extended = InvoiceProfiles.Extended.Matches(_specificationIdentifier);
                                    _lineExemption = CiiFormat.CarriesLineExemption(_specificationIdentifier);
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "ExchangedDocument":
                        ExchangedDocument();
                        break;
                    case "SupplyChainTradeTransaction":
                        Transaction();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            if (_beforeProfile is not null)
            {
                foreach (var element in _beforeProfile)
                {
                    using var reader = element.CreateReader();
                    r = reader;
                    r.MoveToContent();
                    TransactionChild(r.LocalName);
                }
            }

            return BuildInvoice(root);
        }

        private Invoice BuildInvoice(Position root)
        {
            var totals = _totals ?? throw Error("SpecifiedTradeSettlementHeaderMonetarySummation is missing.", root);
            var vatTotal = totals.TaxTotals.FirstOrDefault(t => t.Currency is null || t.Currency == _currency)?.Amount;
            var accountingVatTotal = _taxCurrency is not null && _taxCurrency != _currency
                ? totals.TaxTotals.FirstOrDefault(t => t.Currency == _taxCurrency)?.Amount
                : null;

            if (totals.LineTotal is null && !InvoiceProfiles.Minimum.Matches(_specificationIdentifier))
            {
                throw Error("LineTotalAmount (BT-106) is missing.", totals.Position);
            }

            var (dueDate, paymentTerms) = NetPaymentTerm(totals.DuePayable);
            var (invoicedObject, otherObjects) = LastObject(_invoicedObjects, o => o);
            return new Invoice
            {
                Number = _number ?? throw Error("ExchangedDocument/ID (BT-1) is missing.", root),
                IssueDate = _issueDate ?? throw Error("ExchangedDocument/IssueDateTime (BT-2) is missing.", root),
                TypeCode = _typeCode ?? throw Error("ExchangedDocument/TypeCode (BT-3) is missing.", root),
                CurrencyCode = _currency ?? throw Error("InvoiceCurrencyCode (BT-5) is missing.", root),
                VatAccountingCurrencyCode = _taxCurrency,
                VatPointDate = _vatPointDate,
                VatPointDateCode = _vatPointDateCode,
                PaymentDueDate = dueDate,
                BuyerReference = _buyerReference,
                Project = _project,
                ContractReference = _contract,
                PurchaseOrderReference = _purchaseOrder,
                SalesOrderReference = _salesOrder,
                ReceivingAdviceReference = _receivingAdvice,
                DespatchAdviceReference = _despatchAdvice,
                TenderOrLotReference = _tenderOrLot,
                InvoicedObjectIdentifier = invoicedObject,
                AdditionalInvoicedObjectIdentifiers = otherObjects,
                Quotation = _extended ? _quotation : null,
                BuyerAccountingReference = _buyerAccounting,
                PaymentTerms = paymentTerms,
                Notes = _notes.ToValueList(),
                BusinessProcessType = _businessProcess,
                SpecificationIdentifier = _specificationIdentifier
                    ?? throw Error("GuidelineSpecifiedDocumentContextParameter/ID (BT-24) is missing.", root),
                PrecedingInvoices = _preceding.ToValueList(),
                Seller = _seller ?? throw Error("SellerTradeParty (BG-4) is missing.", root),
                Buyer = _buyer ?? throw Error("BuyerTradeParty (BG-7) is missing.", root),
                Invoicee = _invoicee,
                Payer = _payer,
                CurrencyExchange = _exchange,
                InvoiceIssuerReference = _issuerReference,
                Payee = _payee,
                TaxRepresentative = _taxRepresentative,
                Delivery = _delivery,
                InvoicingPeriod = _invoicingPeriod,
                PaymentInstructions = BuildPaymentInstructions(),
                Allowances = _allowances.ToValueList(),
                Charges = _charges.ToValueList(),
                LogisticsServiceCharges = _logistics.ToValueList(),
                AdvancePayments = _advancePayments.ToValueList(),
                Totals = new DocumentTotals
                {
                    LineNetTotal = totals.LineTotal,
                    ChargeTotal = totals.ChargeTotal,
                    AllowanceTotal = totals.AllowanceTotal,
                    TaxExclusiveTotal = totals.TaxBasisTotal ?? throw Error("TaxBasisTotalAmount (BT-109) is missing.", totals.Position),
                    VatTotal = vatTotal,
                    VatTotalInAccountingCurrency = accountingVatTotal,
                    TaxInclusiveTotal = totals.GrandTotal ?? throw Error("GrandTotalAmount (BT-112) is missing.", totals.Position),
                    PrepaidAmount = totals.Prepaid,
                    RoundingAmount = totals.Rounding,
                    AmountDue = totals.DuePayable ?? throw Error("DuePayableAmount (BT-115) is missing.", totals.Position),
                },
                VatBreakdown = _vatBreakdown.ToValueList(),
                SupportingDocuments = _supportingDocuments.ToValueList(),
                Lines = _lines.ToValueList(),
            };
        }

        private PaymentInstructions? BuildPaymentInstructions()
        {
            var first = _paymentMeans.Count > 0 ? _paymentMeans[0] : null;
            var debitedAccount = _paymentMeans.Select(m => m.DebitedAccount).FirstOrDefault(a => a is not null);
            DirectDebit? directDebit = _mandate is not null || _creditorReference is not null || debitedAccount is not null
                ? new DirectDebit
                {
                    MandateReference = _mandate,
                    CreditorIdentifier = _creditorReference,
                    DebitedAccountIdentifier = debitedAccount,
                }
                : null;

            if (first is null && directDebit is null && _paymentReference is null)
            {
                return null;
            }

            return new PaymentInstructions
            {
                TypeCode = first?.TypeCode,
                TypeText = first?.Information,
                RemittanceInformation = _paymentReference,
                CreditTransfers = _paymentMeans.Where(m => m.Transfer is not null).Select(m => m.Transfer!).ToValueList(),
                Card = _paymentMeans.Select(m => m.Card).FirstOrDefault(c => c is not null),
                DirectDebit = directDebit,
            };
        }

        private void ExchangedDocument() => Children(Ram, name =>
        {
            switch (name)
            {
                case "ID":
                    _number = Token();
                    break;
                case "TypeCode":
                    _typeCode = Token();
                    break;
                case "IssueDateTime":
                    _issueDate = DateValue(Udt, "DateTimeString", allowTime: true);
                    break;
                case "IncludedNote":
                    _notes.Add(NoteValue());
                    break;
                default:
                    r.Skip();
                    break;
            }
        });

        private void Transaction() => Children(Ram, name =>
        {
            // D16B uses some of the same element names with different meanings. In a document out
            // of schema order only, defer these children until BT-24 is known. Supporting documents
            // in the header agreement still stream through the reader.
            if (_specificationIdentifier is null && name is "IncludedSupplyChainTradeLineItem" or "ApplicableHeaderTradeDelivery" or "ApplicableHeaderTradeSettlement")
            {
                using (var subtree = r.ReadSubtree())
                {
                    (_beforeProfile ??= []).Add(XElement.Load(subtree, LoadOptions.SetLineInfo));
                }

                r.Read();
                return;
            }

            TransactionChild(name);
        });

        private void TransactionChild(string name)
        {
            switch (name)
            {
                case "IncludedSupplyChainTradeLineItem":
                    ReadLine();
                    break;
                case "ApplicableHeaderTradeAgreement":
                    Agreement();
                    break;
                case "ApplicableHeaderTradeDelivery":
                    DeliveryElement();
                    break;
                case "ApplicableHeaderTradeSettlement":
                    Settlement();
                    break;
                default:
                    r.Skip();
                    break;
            }
        }

        private void Agreement() => Children(Ram, name =>
        {
            switch (name)
            {
                case "BuyerReference":
                    _buyerReference = TextValue();
                    break;
                case "SellerTradeParty":
                    _seller = PartyValue();
                    break;
                case "BuyerTradeParty":
                    _buyer = PartyValue();
                    break;
                case "SellerTaxRepresentativeTradeParty":
                    var party = PartyValue();
                    _taxRepresentative = new TaxRepresentative
                    {
                        Name = party.Name,
                        VatIdentifier = party.VatIdentifier,
                        Address = party.Address,
                    };
                    break;
                case "SellerOrderReferencedDocument":
                    _salesOrder = ReferencedDocumentValue().IssuerAssignedId;
                    break;
                case "BuyerOrderReferencedDocument":
                    _purchaseOrder = ReferencedDocumentValue().IssuerAssignedId;
                    break;
                case "ContractReferencedDocument":
                    _contract = ReferencedDocumentValue().IssuerAssignedId;
                    break;
                case "QuotationReferencedDocument" when _extended || _specificationIdentifier is null:
                    var quotation = QuotationValue();
                    _quotation = quotation.Id is null && quotation.IssueDate is null
                        ? null
                        : new QuotationReference { Id = quotation.Id, IssueDate = quotation.IssueDate };
                    break;
                case "AdditionalReferencedDocument":
                    var document = ReferencedDocumentValue();
                    switch (document.TypeCode)
                    {
                        case ReferencedDocumentTypeCodes.TenderOrLot:
                            _tenderOrLot = document.IssuerAssignedId;
                            break;
                        case ReferencedDocumentTypeCodes.InvoicedObject when document.IssuerAssignedId is not null:
                            _invoicedObjects.Add(new Identifier(document.IssuerAssignedId, document.ReferenceTypeCode));
                            break;
                        default:
                            _supportingDocuments.Add(new SupportingDocument
                            {
                                Reference = document.IssuerAssignedId,
                                Description = document.Name,
                                ExternalLocation = document.UriId,
                                Attachment = document.Attachment,
                            });
                            break;
                    }

                    break;
                case "SpecifiedProcuringProject":
                    _project = ProjectValue();
                    break;
                default:
                    r.Skip();
                    break;
            }
        });

        private void DeliveryElement()
        {
            Party? shipTo = null;
            ExtendedParty? details = null;
            DateOnly? actualDate = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "ShipToTradeParty":
                        (shipTo, details) = PartyWithDetails();
                        break;
                    case "ActualDeliverySupplyChainEvent":
                        Children(Ram, child =>
                        {
                            if (child == "OccurrenceDateTime")
                            {
                                actualDate = DateTimeValue();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "DespatchAdviceReferencedDocument":
                        _despatchAdvice = ReferencedDocumentValue().IssuerAssignedId;
                        break;
                    case "ReceivingAdviceReferencedDocument":
                        _receivingAdvice = ReferencedDocumentValue().IssuerAssignedId;
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            if (shipTo is not null || actualDate is not null)
            {
                _delivery = new Delivery
                {
                    Name = shipTo?.Name,
                    LocationIdentifier = shipTo is { Identifiers.Count: > 0 } ? shipTo.Identifiers[0] : null,
                    ActualDeliveryDate = actualDate,
                    Address = shipTo?.Address,
                    Details = details.DeliveryDetails(),
                };
            }
        }

        private void Settlement() => Children(Ram, name =>
        {
            switch (name)
            {
                case "CreditorReferenceID":
                    _creditorReference = Token();
                    break;
                case "PaymentReference":
                    _paymentReference = TextValue();
                    break;
                case "TaxCurrencyCode":
                    _taxCurrency = Token();
                    break;
                case "InvoiceCurrencyCode":
                    _currency = Token();
                    break;
                case "InvoiceeTradeParty" when _extended:
                    _invoicee = ExtendedPartyValue();
                    break;
                case "PayeeTradeParty":
                    var (party, details) = PartyWithDetails();
                    _payee = new Payee
                    {
                        Name = party.Name,
                        Identifier = party.Identifiers.Count > 0 ? party.Identifiers[0] : null,
                        LegalRegistrationIdentifier = party.LegalRegistrationIdentifier,
                        Details = details.PayeeDetails(),
                    };
                    break;
                case "PayerTradeParty" when _extended:
                    _payer = ExtendedPartyValue();
                    break;
                case "TaxApplicableTradeCurrencyExchange" when _extended:
                    _exchange = CurrencyExchangeValue();
                    break;
                case "InvoiceIssuerReference" when _extended:
                    _issuerReference = OptionalText();
                    break;
                case "SpecifiedTradeSettlementPaymentMeans":
                    _paymentMeans.Add(PaymentMeansValue());
                    break;
                case "ApplicableTradeTax":
                    _vatBreakdown.Add(HeaderTax());
                    break;
                case "BillingSpecifiedPeriod":
                    _invoicingPeriod = PeriodValue();
                    break;
                case "SpecifiedTradeAllowanceCharge":
                    var (isCharge, item) = DocumentAllowanceChargeValue();
                    (isCharge ? _charges : _allowances).Add(item);
                    break;
                case "SpecifiedLogisticsServiceCharge" when _extended:
                    _logistics.Add(LogisticsCharge());
                    break;
                case "SpecifiedTradePaymentTerms":
                    PaymentTermsElement();
                    break;
                case "SpecifiedTradeSettlementHeaderMonetarySummation":
                    _totals = TotalsValue();
                    break;
                case "InvoiceReferencedDocument":
                    var document = ReferencedDocumentValue();
                    _preceding.Add(new PrecedingInvoiceReference { Number = document.IssuerAssignedId, IssueDate = document.IssueDate });
                    break;
                case "ReceivableSpecifiedTradeAccountingAccount":
                    _buyerAccounting = AccountingAccountValue();
                    break;
                case "SpecifiedAdvancePayment" when _extended:
                    AdvancePaymentElement();
                    break;
                default:
                    r.Skip();
                    break;
            }
        });

        private void PaymentTermsElement()
        {
            string? description = null;
            DateOnly? dueDate = null;
            string? partialAmount = null;
            var discount = false;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "Description":
                        description = TextValue();
                        break;
                    case "DueDateDateTime":
                        dueDate = DateTimeValue();
                        break;
                    case "DirectDebitMandateID":
                        _mandate = Token();
                        break;
                    case "PartialPaymentAmount":
                        partialAmount = Token();
                        break;
                    case "ApplicableTradePaymentDiscountTerms":
                        discount = true;
                        r.Skip();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            _paymentTerms.Add(new PaymentTermData(description, dueDate, partialAmount, discount));
        }

        /// <summary>
        /// BT-9 and BT-20: the date by which the whole balance is due without a discount, and the description of that same
        /// term. The order of the terms has no influence, and a date or text that is not unique is left out.
        /// </summary>
        private (DateOnly? DueDate, string? Description) NetPaymentTerm(decimal? amountDue)
        {
            // The other profiles have one term without a discount group: its date is BT-9 whatever else it holds.
            if (_paymentTerms is [var only] && !_extended)
            {
                return (only.DueDate, only.Description);
            }

            var ordinary = _paymentTerms.Where(t => !t.Discount).ToList();
            var dates = ordinary.Where(t => t.DueDate is not null).Select(t => t.DueDate).Distinct().ToList();
            var installments = _paymentTerms.Any(t => t.PartialAmount is { } text
                && !(ExactDecimal.TryParse(text, out var amount) && amount == amountDue));
            var dueDate = dates.Count == 1 && !installments ? dates[0] : null;

            var described = dueDate is not null ? ordinary.Where(t => t.DueDate == dueDate) : ordinary.Count > 0 ? ordinary : _paymentTerms;
            var descriptions = described.Select(t => t.Description).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            return (dueDate, descriptions.Count == 1 ? descriptions[0] : null);
        }

        private PaymentMeansData PaymentMeansValue()
        {
            var position = Position();
            string? typeCode = null;
            string? information = null;
            PaymentCard? card = null;
            string? debited = null;
            string? iban = null;
            string? accountName = null;
            string? proprietary = null;
            string? bic = null;
            var hasCreditorAccount = false;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "TypeCode":
                        typeCode = Token();
                        break;
                    case "Information":
                        information = TextValue();
                        break;
                    case "ApplicableTradeSettlementFinancialCard":
                        string? cardId = null;
                        string? holder = null;
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "ID":
                                    cardId = Token();
                                    break;
                                case "CardholderName":
                                    holder = TextValue();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        card = new PaymentCard
                        {
                            PrimaryAccountNumber = cardId ?? string.Empty, // optional in D16B
                            HolderName = holder,
                        };
                        break;
                    case "PayerPartyDebtorFinancialAccount":
                        Children(Ram, child =>
                        {
                            if (child == "IBANID")
                            {
                                debited = Token();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "PayeePartyCreditorFinancialAccount":
                        hasCreditorAccount = true;
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "IBANID":
                                    iban = Token();
                                    break;
                                case "AccountName":
                                    accountName = TextValue();
                                    break;
                                case "ProprietaryID":
                                    proprietary = Token();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "PayeeSpecifiedCreditorFinancialInstitution":
                        hasCreditorAccount = true;
                        Children(Ram, child =>
                        {
                            if (child == "BICID")
                            {
                                bic = Token();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var transfer = hasCreditorAccount
                ? new CreditTransfer { Iban = iban, AccountName = accountName, ProprietaryId = proprietary, ServiceProviderIdentifier = bic }
                : null;
            return new PaymentMeansData(
                typeCode ?? throw Error("SpecifiedTradeSettlementPaymentMeans/TypeCode (BT-81) is missing.", position),
                information,
                card,
                debited,
                transfer);
        }

        private VatBreakdown HeaderTax()
        {
            var tax = TradeTaxValue(TaxUse.Breakdown);
            _vatPointDate ??= tax.TaxPointDate;
            _vatPointDateCode ??= tax.DueDateTypeCode;
            return new VatBreakdown
            {
                TaxableAmount = tax.BasisAmount,
                TaxableAmountIncludingVat = tax.IncludingVat,
                TaxAmount = tax.CalculatedAmount,
                CategoryCode = tax.RequiredCategory,
                Rate = tax.Rate,
                ExemptionReason = tax.ExemptionReason,
                ExemptionReasonCode = tax.ExemptionReasonCode,
            };
        }

        private TradeTaxData TradeTaxValue(TaxUse use)
        {
            var position = Position();
            string? type = null;
            decimal? includingVat = null;
            decimal? calculated = null;
            decimal? basis = null;
            string? category = null;
            decimal? rate = null;
            string? reason = null;
            string? reasonCode = null;
            DateOnly? taxPoint = null;
            string? dueDateType = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "CalculatedAmount":
                        CheckSingle(_extended && calculated is not null);
                        calculated = DecimalValue();
                        break;
                    case "TypeCode":
                        CheckSingle(type is not null);
                        type = Token();
                        break;
                    case "ExemptionReason":
                        CheckSingle(reason is not null);
                        reason = TextValue();
                        break;
                    case "BasisAmount":
                        basis = DecimalValue();
                        break;
                    case "CategoryCode":
                        CheckSingle(category is not null);
                        category = Token();
                        break;
                    case "ExemptionReasonCode":
                        CheckSingle(reasonCode is not null);
                        reasonCode = Token();
                        break;
                    case "TaxPointDate":
                        taxPoint = DateValue(Udt, "DateString");
                        break;
                    case "DueDateTypeCode":
                        dueDateType = Token();
                        break;
                    case "RateApplicablePercent":
                        CheckSingle(rate is not null);
                        rate = DecimalValue();
                        break;
                    case "GrandTotalAmount" when _extended:
                        CheckSingle(includingVat is not null);
                        includingVat = DecimalValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            if ((includingVat is not null || use is TaxUse.InclusiveAmount or TaxUse.NetPrice or TaxUse.Logistics) && type != "VAT")
            {
                throw Error("TypeCode VAT is required for price and VAT-inclusive tax information.", position);
            }

            if (use == TaxUse.InclusiveAmount && (includingVat is null || calculated is not null || category is not null
                || rate is not null || reason is not null || reasonCode is not null))
            {
                throw Error("A gross price or adjustment tax group requires just TypeCode VAT and GrandTotalAmount.", position);
            }

            if (use == TaxUse.Line && includingVat is not null)
            {
                throw Error("BT-X-330 belongs to the line summation, not ApplicableTradeTax.", position);
            }

            return new TradeTaxData(position, calculated, basis, category, rate, reason, reasonCode, taxPoint, dueDateType, includingVat);
        }

        private (bool IsCharge, DocumentAllowanceCharge Item) DocumentAllowanceChargeValue()
        {
            var data = AllowanceChargeData(TaxUse.DocumentAdjustment);
            return (data.IsCharge, new DocumentAllowanceCharge
            {
                Amount = data.Amount,
                BaseAmount = data.BaseAmount,
                Percentage = data.Percentage,
                VatCategoryCode = data.Tax?.RequiredCategory,
                VatRate = data.Tax?.Rate,
                VatExemptionReason = _extended ? data.Tax?.ExemptionReason : null,
                VatExemptionReasonCode = _extended ? data.Tax?.ExemptionReasonCode : null,
                Reason = data.Reason,
                ReasonCode = data.ReasonCode,
                NonVatTaxCode = data.NonVatTaxCode,
                AmountIncludingVat = data.Tax?.IncludingVat,
            });
        }

        private AllowanceChargeRecord AllowanceChargeData(TaxUse use)
        {
            var position = Position();
            bool? isCharge = null;
            decimal? percentage = null;
            decimal? basis = null;
            decimal? amount = null;
            string? reasonCode = null;
            string? nonVatTaxCode = null;
            string? reason = null;
            TradeTaxData? tax = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "ChargeIndicator":
                        CheckSingle(isCharge is not null);
                        isCharge = IndicatorValue();
                        break;
                    case "CalculationPercent":
                        CheckSingle(percentage is not null);
                        percentage = DecimalValue();
                        break;
                    case "BasisAmount":
                        CheckSingle(basis is not null);
                        basis = DecimalValue();
                        break;
                    case "ActualAmount":
                        CheckSingle(_extended && amount is not null);
                        amount = DecimalValue();
                        break;
                    case "ReasonCode":
                        CheckSingle(reasonCode is not null || nonVatTaxCode is not null);
                        if (_extended && r.GetAttribute("listID")?.Trim() == CiiFormat.NonVatTaxList)
                        {
                            nonVatTaxCode = Token();
                        }
                        else
                        {
                            reasonCode = Token();
                        }

                        break;
                    case "Reason":
                        CheckSingle(reason is not null);
                        reason = TextValue();
                        break;
                    case "CategoryTradeTax" when _extended || use == TaxUse.DocumentAdjustment:
                        CheckSingle(_extended && tax is not null);
                        tax = TradeTaxValue(use);
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new AllowanceChargeRecord(
                isCharge ?? throw Error("ChargeIndicator is missing in an allowance or charge.", position),
                amount ?? throw Error("ActualAmount is missing in an allowance or charge.", position),
                basis,
                percentage,
                reasonCode,
                nonVatTaxCode,
                reason,
                tax);
        }

        private TotalsData TotalsValue()
        {
            var totals = new TotalsData(Position());
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "LineTotalAmount":
                        totals.LineTotal = DecimalValue();
                        break;
                    case "ChargeTotalAmount":
                        totals.ChargeTotal = DecimalValue();
                        break;
                    case "AllowanceTotalAmount":
                        totals.AllowanceTotal = DecimalValue();
                        break;
                    case "TaxBasisTotalAmount":
                        totals.TaxBasisTotal = DecimalValue();
                        break;
                    case "TaxTotalAmount":
                        var currency = r.GetAttribute("currencyID")?.Trim();
                        totals.TaxTotals.Add(new TaxTotal(currency, DecimalValue()));
                        break;
                    case "RoundingAmount":
                        totals.Rounding = DecimalValue();
                        break;
                    case "GrandTotalAmount":
                        totals.GrandTotal = DecimalValue();
                        break;
                    case "TotalPrepaidAmount":
                        totals.Prepaid = DecimalValue();
                        break;
                    case "DuePayableAmount":
                        totals.DuePayable = DecimalValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return totals;
        }

        private void ReadLine()
        {
            var position = Position();
            string? id = null;
            string? parent = null;
            string? subtype = null;
            string? note = null;
            Item? item = null;
            string? orderLine = null;
            Prices? prices = null;
            decimal? quantity = null;
            string? unitCode = null;
            TradeTaxData? tax = null;
            Period? period = null;
            var allowances = new List<LineAllowanceCharge>();
            var charges = new List<LineAllowanceCharge>();
            decimal? netAmount = null;
            decimal? includingVat = null;
            var objects = new List<LineObjectReference>();
            LineQuotationReference? quotation = null;
            string? accounting = null;

            Children(Ram, name =>
            {
                switch (name)
                {
                    case "AssociatedDocumentLineDocument":
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "LineID":
                                    id = Token();
                                    break;
                                case "ParentLineID" when _extended:
                                    CheckSingle(parent is not null);
                                    parent = Token();
                                    break;
                                case "LineStatusReasonCode" when _extended:
                                    CheckSingle(subtype is not null);
                                    subtype = Token();
                                    break;
                                case "IncludedNote":
                                    note = NoteValue().Text;
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "SpecifiedTradeProduct":
                        item = ItemValue();
                        break;
                    case "SpecifiedLineTradeAgreement":
                        CheckSingle(prices is not null);
                        (orderLine, quotation, prices) = LineAgreement();
                        break;
                    case "SpecifiedLineTradeDelivery":
                        Children(Ram, child =>
                        {
                            if (child == "BilledQuantity")
                            {
                                unitCode = r.GetAttribute("unitCode")?.Trim();
                                quantity = DecimalValue();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "SpecifiedLineTradeSettlement":
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "ApplicableTradeTax":
                                    if (_extended && tax is not null)
                                    {
                                        throw Error("The model supports only one VAT assignment per EXTENDED line (BG-30).");
                                    }

                                    tax = TradeTaxValue(TaxUse.Line);
                                    break;
                                case "BillingSpecifiedPeriod":
                                    period = PeriodValue();
                                    break;
                                case "SpecifiedTradeAllowanceCharge":
                                    var data = AllowanceChargeData(TaxUse.InclusiveAmount);
                                    (data.IsCharge ? charges : allowances).Add(new LineAllowanceCharge
                                    {
                                        Amount = data.Amount,
                                        BaseAmount = data.BaseAmount,
                                        Percentage = data.Percentage,
                                        Reason = data.Reason,
                                        ReasonCode = data.ReasonCode,
                                        NonVatTaxCode = data.NonVatTaxCode,
                                        AmountIncludingVat = data.Tax?.IncludingVat,
                                    });
                                    break;
                                case "SpecifiedTradeSettlementLineMonetarySummation":
                                    Children(Ram, sum =>
                                    {
                                        if (sum == "LineTotalAmount")
                                        {
                                            CheckSingle(_extended && netAmount is not null);
                                            netAmount = DecimalValue();
                                        }
                                        else if (_extended && sum == "GrandTotalAmount")
                                        {
                                            CheckSingle(includingVat is not null);
                                            includingVat = DecimalValue();
                                        }
                                        else
                                        {
                                            r.Skip();
                                        }
                                    });
                                    break;
                                case "AdditionalReferencedDocument":
                                    var document = ReferencedDocumentValue();
                                    if (document.IssuerAssignedId is not null)
                                    {
                                        var reference = new LineObjectReference { Identifier = new(document.IssuerAssignedId, document.ReferenceTypeCode) };
                                        objects.Add(string.IsNullOrEmpty(document.TypeCode) ? reference : reference with { TypeCode = document.TypeCode });
                                    }

                                    break;
                                case "ReceivableSpecifiedTradeAccountingAccount":
                                    accounting = AccountingAccountValue();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var optional = _extended && LineOmissions.Permitted(subtype);
            var omitted = OmittedLineValues.None;
            if (tax is null || (optional && string.IsNullOrEmpty(tax.CategoryCode)))
            {
                Omitted(OmittedLineValues.VatCategory, "SpecifiedLineTradeSettlement/ApplicableTradeTax (BG-30)");
            }

            var category = omitted == OmittedLineValues.None ? tax!.RequiredCategory : "";
            var (lastObject, otherObjects) = LastObject(objects, o => o.Identifier);
            var lineId = id ?? throw Error("AssociatedDocumentLineDocument/LineID (BT-126) is missing.", position);
            if (quantity is null)
            {
                Omitted(OmittedLineValues.Quantity, "BilledQuantity (BT-129)");
            }

            if (netAmount is null)
            {
                Omitted(OmittedLineValues.NetAmount, "LineTotalAmount (BT-131)");
            }

            if (prices?.HasNet(_extended) != true)
            {
                Omitted(OmittedLineValues.NetPrice, "NetPriceProductTradePrice (BT-146)");
            }

            _lines.Add(new InvoiceLine
            {
                Id = lineId,
                ParentLineId = parent,
                SubtypeCode = subtype,
                OmittedValues = omitted,
                Note = note,
                ObjectIdentifier = lastObject?.Identifier,
                ObjectTypeCode = lastObject?.TypeCode ?? ReferencedDocumentTypeCodes.InvoicedObject,
                AdditionalObjects = otherObjects,
                Quotation = quotation,
                Quantity = quantity ?? 0m,
                UnitCode = unitCode,
                NetAmount = netAmount ?? 0m,
                AmountIncludingVat = includingVat,
                PurchaseOrderLineReference = orderLine,
                BuyerAccountingReference = accounting,
                Period = period,
                Allowances = allowances.ToValueList(),
                Charges = charges.ToValueList(),
                Price = prices?.Build(_extended) ?? new PriceDetails { NetPrice = 0m },
                VatCategoryCode = category,
                VatRate = tax?.Rate,
                VatExemptionReason = LineExemption(tax?.ExemptionReason),
                VatExemptionReasonCode = LineExemption(tax?.ExemptionReasonCode),
                Item = item ?? throw Error("SpecifiedTradeProduct (BG-31) is missing.", position),
            });

            void Omitted(OmittedLineValues value, string element) =>
                omitted |= optional ? value : throw Error(element + " is missing.", position);
        }

        // The last object is the single one of EN 16931. A reference with a blank ID refers to nothing, so it doesn't displace another.
        private static (T? Last, ValueList<T> Others) LastObject<T>(List<T> objects, Func<T, Identifier> id) where T : class
        {
            var filled = objects.Where(o => id(o).Value.Length > 0).ToList();
            return filled.Count == 0 ? (objects.LastOrDefault(), []) : (filled[^1], filled.SkipLast(1).ToValueList());
        }

        // In XRechnung an empty element explains nothing. It must not block a conversion to UBL.
        private string? LineExemption(string? value) =>
            _extended || (_lineExemption && !string.IsNullOrWhiteSpace(value)) ? value : null;

        private Item ItemValue()
        {
            var position = Position();
            Identifier? standard = null;
            string? sellerId = null;
            string? buyerId = null;
            string? name = null;
            string? description = null;
            var attributes = new List<ItemProperty>();
            var classifications = new List<ItemClassification>();
            var instances = new List<ItemInstance>();
            var components = new List<ItemComponent>();
            string? origin = null;
            Children(Ram, element =>
            {
                switch (element)
                {
                    case "GlobalID":
                        standard = IdValue();
                        break;
                    case "SellerAssignedID":
                        sellerId = Token();
                        break;
                    case "BuyerAssignedID":
                        buyerId = Token();
                        break;
                    case "Name":
                        name = TextValue();
                        break;
                    case "Description":
                        description = TextValue();
                        break;
                    case "ApplicableProductCharacteristic":
                        var characteristicPosition = Position();
                        string? attributeName = null;
                        string? attributeValue = null;
                        var extension = new ItemProperty("", "");
                        var measured = false;
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "Description":
                                    attributeName = TextValue();
                                    break;
                                case "Value":
                                    attributeValue = TextValue();
                                    break;
                                case "TypeCode" or "ValueMeasure" when _extended:
                                    measured |= child == "ValueMeasure";
                                    extension = CodedProperty(extension, child);
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        attributes.Add(extension with
                        {
                            Name = attributeName ?? (extension.TypeCode is not null ? ""
                                : throw Error("ApplicableProductCharacteristic/Description (BT-160) is missing.", characteristicPosition)),
                            Value = attributeValue ?? (extension.Measure is not null ? ""
                                : throw Error(measured ? "ApplicableProductCharacteristic/ValueMeasure (BT-X-12) is not a number."
                                    : "ApplicableProductCharacteristic/Value (BT-161) is missing.", characteristicPosition)),
                        });
                        break;
                    case "DesignatedProductClassification":
                        var classification = new ItemClassification();
                        Children(Ram, child =>
                        {
                            if (child == "ClassCode")
                            {
                                var listId = r.GetAttribute("listID")?.Trim();
                                var listVersion = r.GetAttribute("listVersionID")?.Trim();
                                classification = new ItemClassification { Code = Token(), ListId = listId, ListVersionId = listVersion };
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        classifications.Add(classification);
                        break;
                    case "IndividualTradeProductInstance" when _extended:
                        var instance = InstanceValue();
                        if (instance != new ItemInstance())
                        {
                            instances.Add(instance);
                        }

                        break;
                    case "IncludedReferencedProduct" when _extended:
                        var component = ComponentValue();
                        if (component != new ItemComponent())
                        {
                            components.Add(component);
                        }

                        break;
                    case "OriginTradeCountry":
                        Children(Ram, child =>
                        {
                            if (child == "ID")
                            {
                                origin = Token();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new Item
            {
                Name = name ?? throw Error("SpecifiedTradeProduct/Name (BT-153) is missing.", position),
                Description = description,
                SellerIdentifier = sellerId,
                BuyerIdentifier = buyerId,
                StandardIdentifier = standard,
                Classifications = classifications.ToValueList(),
                OriginCountryCode = origin,
                Properties = attributes.ToValueList(),
                Instances = instances.ToValueList(),
                Components = components.ToValueList(),
            };
        }

        private Party PartyValue()
        {
            var ids = new List<Identifier>();
            var globalIds = new List<Identifier>();
            string? name = null;
            string? description = null;
            Identifier? legal = null;
            string? tradingName = null;
            Contact? contact = null;
            PostalAddress? address = null;
            Identifier? electronic = null;
            string? vat = null;
            string? taxNumber = null;
            Children(Ram, element =>
            {
                switch (element)
                {
                    case "ID":
                        ids.Add(IdValue());
                        break;
                    case "GlobalID":
                        globalIds.Add(IdValue());
                        break;
                    case "Name":
                        name = TextValue();
                        break;
                    case "Description":
                        description = TextValue();
                        break;
                    case "SpecifiedLegalOrganization":
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "ID":
                                    legal = IdValue();
                                    break;
                                case "TradingBusinessName":
                                    tradingName = TextValue();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "DefinedTradeContact":
                        contact = ContactValue();
                        break;
                    case "PostalTradeAddress":
                        address = AddressValue();
                        break;
                    case "URIUniversalCommunication":
                        Children(Ram, child =>
                        {
                            if (child == "URIID")
                            {
                                electronic = IdValue();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "SpecifiedTaxRegistration":
                        Identifier? registration = null;
                        Children(Ram, child =>
                        {
                            if (child == "ID")
                            {
                                registration = IdValue();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        switch (registration?.SchemeId)
                        {
                            case "VA":
                                vat = registration.Value;
                                break;
                            case "FC":
                                taxNumber = registration.Value;
                                break;
                        }

                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new Party
            {
                Name = name,
                TradingName = tradingName,
                Identifiers = ids.Concat(globalIds).ToValueList(),
                LegalRegistrationIdentifier = legal,
                VatIdentifier = vat,
                TaxRegistrationIdentifier = taxNumber,
                AdditionalLegalInformation = description,
                ElectronicAddress = electronic,
                Address = address,
                Contact = contact,
            };
        }

        private Contact ContactValue()
        {
            string? person = null;
            string? department = null;
            string? telephone = null;
            string? email = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "PersonName":
                        person = TextValue();
                        break;
                    case "DepartmentName":
                        department = TextValue();
                        break;
                    case "TelephoneUniversalCommunication":
                        Children(Ram, child =>
                        {
                            if (child == "CompleteNumber")
                            {
                                telephone = TextValue();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "EmailURIUniversalCommunication":
                        Children(Ram, child =>
                        {
                            if (child == "URIID")
                            {
                                email = Token();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new Contact { Name = person, DepartmentName = department, Telephone = telephone, Email = email };
        }

        private PostalAddress AddressValue()
        {
            var position = Position();
            string? postCode = null;
            string? line1 = null;
            string? line2 = null;
            string? line3 = null;
            string? city = null;
            string? country = null;
            string? subdivision = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "PostcodeCode":
                        postCode = Token();
                        break;
                    case "LineOne":
                        line1 = TextValue();
                        break;
                    case "LineTwo":
                        line2 = TextValue();
                        break;
                    case "LineThree":
                        line3 = TextValue();
                        break;
                    case "CityName":
                        city = TextValue();
                        break;
                    case "CountryID":
                        country = Token();
                        break;
                    case "CountrySubDivisionName":
                        subdivision = TextValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new PostalAddress
            {
                PostCode = postCode,
                Line1 = line1,
                Line2 = line2,
                Line3 = line3,
                City = city,
                CountryCode = country ?? throw Error("PostalTradeAddress/CountryID is missing.", position),
                CountrySubdivision = subdivision,
            };
        }

        private ProjectReference ProjectValue()
        {
            var position = Position();
            string? id = null;
            string? name = null;
            Children(Ram, element =>
            {
                switch (element)
                {
                    case "ID":
                        id = Token();
                        break;
                    case "Name":
                        name = TextValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var project = new ProjectReference { Id = id ?? throw Error("SpecifiedProcuringProject/ID (BT-11) is missing.", position) };
            return name is null ? project : project with { Name = name };
        }

        private ReferencedDocumentData ReferencedDocumentValue()
        {
            var document = new ReferencedDocumentData();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "IssuerAssignedID":
                        document.IssuerAssignedId = Token();
                        break;
                    case "URIID":
                        document.UriId = Token();
                        break;
                    case "LineID":
                        document.LineId = Token();
                        break;
                    case "TypeCode":
                        document.TypeCode = Token();
                        break;
                    case "Name":
                        document.Name = TextValue();
                        break;
                    case "AttachmentBinaryObject":
                        document.Attachment = AttachmentValue();
                        break;
                    case "ReferenceTypeCode":
                        document.ReferenceTypeCode = Token();
                        break;
                    case "FormattedIssueDateTime":
                        document.IssueDate = DateValue(Qdt, "DateTimeString");
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return document;
        }

        private Attachment AttachmentValue()
        {
            var position = Position();
            var mimeCode = r.GetAttribute("mimeCode")?.Trim() ?? string.Empty; // both are optional in D16B
            var fileName = r.GetAttribute("filename") ?? string.Empty;
            var text = r.ReadElementContentAsString();
            try
            {
                return new Attachment { MimeCode = mimeCode, FileName = fileName, Content = Convert.FromBase64String(text) };
            }
            catch (FormatException exception)
            {
                throw Error($"AttachmentBinaryObject is not valid base64: {exception.Message}", position);
            }
        }

        private string? AccountingAccountValue()
        {
            string? id = null;
            Children(Ram, name =>
            {
                if (name == "ID")
                {
                    id = Token();
                }
                else
                {
                    r.Skip();
                }
            });
            return id;
        }

        private Period PeriodValue()
        {
            DateOnly? start = null;
            DateOnly? end = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "StartDateTime":
                        start = DateTimeValue();
                        break;
                    case "EndDateTime":
                        end = DateTimeValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new Period { Start = start, End = end };
        }

        private Note NoteValue()
        {
            string? content = null;
            string? subject = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "Content":
                        content = TextValue();
                        break;
                    case "SubjectCode":
                        subject = Token();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new Note { Text = content ?? string.Empty, SubjectCode = subject }; // Content is optional in D16B
        }

        private string ContextParameter()
        {
            var position = Position();
            string? id = null;
            Children(Ram, name =>
            {
                if (name == "ID")
                {
                    id = Token();
                }
                else
                {
                    r.Skip();
                }
            });
            return id ?? throw Error("The document context parameter has no ID.", position);
        }

        private bool IndicatorValue()
        {
            var position = Position();
            bool? value = null;
            Children(Udt, name =>
            {
                if (name == "Indicator")
                {
                    var text = Token();
                    value = text switch
                    {
                        "true" or "1" => true,
                        "false" or "0" => false,
                        _ => throw Error($"'{text}' is not a boolean indicator.", position),
                    };
                }
                else
                {
                    r.Skip();
                }
            });
            return value ?? throw Error("udt:Indicator is missing.", position);
        }

        private DateOnly DateTimeValue() => DateValue(Udt, "DateTimeString");

        /// <summary>
        /// Reads a date element whose single child (udt:DateTimeString and similar) has format 102. With
        /// <paramref name="allowTime"/> the child can also hold a time, which is checked but not returned.
        /// </summary>
        private DateOnly DateValue(string childNamespace, string childName, bool allowTime = false)
        {
            var position = Position();
            DateOnly? value = null;
            Children(childNamespace, name =>
            {
                if (name == childName)
                {
                    var valuePosition = Position();
                    var format = r.GetAttribute("format")?.Trim();
                    var text = r.ReadElementContentAsString();
                    if (allowTime && CiiFormat.IsDateWithTimeFormat(format))
                    {
                        value = CiiFormat.TryParseDateWithTime(format, text, out var written)
                            ? written
                            : throw Error($"'{text}' is not a date and time in format {format}.", valuePosition);
                        return;
                    }

                    if (format != CiiFormat.DateFormatCode)
                    {
                        var withTime = allowTime ? " With a time, the formats 203, 204, 205 and 208 can be read." : null;
                        throw Error($"Date format '{format}' is not supported; EN 16931 uses format 102 (YYYYMMDD).{withTime}", valuePosition);
                    }

                    if (!CiiFormat.TryParseDate(text, out var date))
                    {
                        throw Error($"'{text}' is not a date in format 102 (YYYYMMDD).", valuePosition);
                    }

                    value = date;
                }
                else
                {
                    r.Skip();
                }
            });
            return value ?? throw Error($"The date element has no {childName}.", position);
        }

        private Identifier IdValue()
        {
            var scheme = r.GetAttribute("schemeID")?.Trim();
            return new Identifier(Token(), string.IsNullOrEmpty(scheme) ? null : scheme);
        }

        private decimal DecimalValue()
        {
            var position = Position();
            var text = r.ReadElementContentAsString();
            return ExactDecimal.TryParse(text, out var value)
                ? value
                : throw Error($"'{text}' is not a decimal number.", position);
        }

        private string Token() => r.ReadElementContentAsString().Trim();

        private string TextValue() => r.ReadElementContentAsString();

        /// <summary>
        /// Calls <paramref name="handle"/> for each child element in <paramref name="childNamespace"/>; the handler
        /// must consume the element. Other nodes and elements of other namespaces are skipped.
        /// </summary>
        /// <exception cref="InvalidOperationException">The handler left its element unread, which would repeat it forever.</exception>
        internal void Children(string childNamespace, Action<string> handle)
        {
            if (r.IsEmptyElement)
            {
                r.Read();
                return;
            }

            var depth = r.Depth;
            r.Read();
            while (true)
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth)
                {
                    r.Read();
                    return;
                }

                if (r.NodeType == XmlNodeType.Element && r.Depth == depth + 1)
                {
                    if (r.NamespaceURI != childNamespace)
                    {
                        r.Skip();
                        continue;
                    }

                    var name = r.LocalName;
                    var start = Position();
                    handle(name);
                    if (r.NodeType == XmlNodeType.Element && Position() == start)
                    {
                        throw new InvalidOperationException($"The handler for {name} did not read its element.");
                    }
                }
                else if (r.NodeType == XmlNodeType.None)
                {
                    throw Error("Unexpected end of the document.");
                }
                else
                {
                    r.Read();
                }
            }
        }

        private Position Position() => r is IXmlLineInfo info ? new(info.LineNumber, info.LinePosition) : default;

        private InvoiceReadException Error(string message) => Error(message, Position());

        internal static InvoiceReadException Error(string message, Position position) => new(new ValidationIssue
        {
            Kind = IssueKind.Format,
            Severity = IssueSeverity.Error,
            Message = message,
            LineNumber = position.Line,
            LinePosition = position.Column,
        });
    }

    internal readonly record struct Position(int? Line, int? Column);

    private sealed record PaymentMeansData(
        string TypeCode,
        string? Information,
        PaymentCard? Card,
        string? DebitedAccount,
        CreditTransfer? Transfer);

    private enum TaxUse { Breakdown, Line, DocumentAdjustment, InclusiveAmount, NetPrice, Logistics }

    private sealed record PaymentTermData(string? Description, DateOnly? DueDate, string? PartialAmount, bool Discount);

    private sealed record TradeTaxData(
        Position Position,
        decimal? CalculatedAmount,
        decimal? BasisAmount,
        string? CategoryCode,
        decimal? Rate,
        string? ExemptionReason,
        string? ExemptionReasonCode,
        DateOnly? TaxPointDate,
        string? DueDateTypeCode,
        decimal? IncludingVat)
    {
        public string RequiredCategory => CategoryCode ?? throw Reader.Error("CategoryCode is missing in a trade tax element.", Position);
    }

    private sealed record AllowanceChargeRecord(
        bool IsCharge,
        decimal Amount,
        decimal? BaseAmount,
        decimal? Percentage,
        string? ReasonCode,
        string? NonVatTaxCode,
        string? Reason,
        TradeTaxData? Tax);

    private sealed record TaxTotal(string? Currency, decimal Amount);

    private sealed class TotalsData(Position position)
    {
        public Position Position { get; } = position;

        public decimal? LineTotal { get; set; }

        public decimal? ChargeTotal { get; set; }

        public decimal? AllowanceTotal { get; set; }

        public decimal? TaxBasisTotal { get; set; }

        public List<TaxTotal> TaxTotals { get; } = [];

        public decimal? Rounding { get; set; }

        public decimal? GrandTotal { get; set; }

        public decimal? Prepaid { get; set; }

        public decimal? DuePayable { get; set; }
    }

    private sealed class ReferencedDocumentData
    {
        public string? IssuerAssignedId { get; set; }

        public string? UriId { get; set; }

        public string? LineId { get; set; }

        public string? TypeCode { get; set; }

        public string? Name { get; set; }

        public Attachment? Attachment { get; set; }

        public string? ReferenceTypeCode { get; set; }

        public DateOnly? IssueDate { get; set; }
    }
}
