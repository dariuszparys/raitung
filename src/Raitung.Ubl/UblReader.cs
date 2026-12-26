using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using Raitung.CodeLists;
using Raitung.Ubl.Internal;
using Raitung.XRechnung;

namespace Raitung.Ubl;

/// <summary>Reads an OASIS UBL 2.1 <c>Invoice</c> or <c>CreditNote</c> into an <see cref="Invoice"/>.</summary>
/// <remarks>
/// <para>
/// The reader follows the CEN EN 16931 UBL syntax binding and is tolerant: inside each parent it accepts child
/// elements in any order, skips unknown elements and takes the first occurrence where UBL allows several but
/// EN 16931 one. For an XRechnung extension Invoice it also reads sub invoice lines and third party payments.
/// It does not validate.
/// </para>
/// <para>
/// It fails with an <see cref="InvoiceReadException"/> only when the model cannot be built: the document is not
/// well-formed, its root is neither a UBL invoice nor a credit note, an element the model requires is missing (also
/// where the UBL schema makes it optional but EN 16931 does not, for example the invoice type code BT-3), or a number,
/// date or base64 attachment cannot be parsed.
/// </para>
/// </remarks>
public static class UblReader
{
    /// <summary>Reads an invoice from a stream.</summary>
    /// <param name="input">The stream with the XML document.</param>
    /// <returns>The invoice.</returns>
    /// <exception cref="InvoiceReadException">The document cannot be read into the model.</exception>
    public static Invoice Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var reader = XmlReader.Create(input, UblFormat.ReaderSettings());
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

    internal sealed class Reader(XmlReader r)
    {
        private readonly IXmlLineInfo? _lineInfo = r as IXmlLineInfo;
        private bool _creditNote;

        // Header data collected while walking the tree; the invoice is built at the end.
        private string? _customization;
        private string? _profile;
        private string? _number;
        private DateOnly? _issueDate;
        private DateOnly? _dueDate;
        private string? _typeCode;
        private readonly List<Note> _notes = [];
        private DateOnly? _taxPointDate;
        private string? _currency;
        private string? _taxCurrency;
        private string? _accountingCost;
        private string? _buyerReference;
        private Period? _invoicingPeriod;
        private string? _vatPointDateCode;
        private string? _purchaseOrder;
        private string? _salesOrder;
        private readonly List<PrecedingInvoiceReference> _preceding = [];
        private string? _despatchAdvice;
        private string? _receivingAdvice;
        private string? _tenderOrLot;
        private string? _contract;
        private readonly List<SupportingDocument> _supportingDocuments = [];
        private Identifier? _invoicedObject;
        private readonly List<Identifier> _additionalObjects = [];
        private ProjectReference? _project;
        private PartyData? _seller;
        private PartyData? _buyer;
        private PayeeData? _payee;
        private TaxRepresentative? _taxRepresentative;
        private Delivery? _delivery;
        private readonly List<PaymentMeansData> _paymentMeans = [];
        private string? _paymentTerms;
        private readonly List<ThirdPartyPayment> _thirdPartyPayments = [];
        private readonly List<DocumentAllowanceCharge> _allowances = [];
        private readonly List<DocumentAllowanceCharge> _charges = [];
        private readonly List<TaxTotalData> _taxTotals = [];
        private TotalsData? _totals;
        private readonly List<InvoiceLine> _lines = [];

        public Invoice ReadDocument()
        {
            r.MoveToContent();
            if (r.NodeType != XmlNodeType.Element
                || !((r.LocalName == "Invoice" && r.NamespaceURI == UblNamespaces.Invoice)
                    || (r.LocalName == "CreditNote" && r.NamespaceURI == UblNamespaces.CreditNote)))
            {
                throw Error($"The root element is {{{r.NamespaceURI}}}{r.LocalName}, not a UBL invoice ({{{UblNamespaces.Invoice}}}Invoice) or credit note ({{{UblNamespaces.CreditNote}}}CreditNote).");
            }

            _creditNote = r.LocalName == "CreditNote";
            var root = Position();
            List<XElement>? deferred = null;
            Children(name =>
            {
                switch (name)
                {
                    case "cac:InvoiceLine" or "cac:PrepaidPayment" when !_creditNote
                        && (_customization is null || _currency is null || deferred is not null):
                        // UBL puts BT-24 and BT-5 first. In a document out of schema order, read these elements at the end,
                        // when their profile and the invoice currency are known.
                        using (var subtree = r.ReadSubtree())
                        {
                            (deferred ??= []).Add(XElement.Load(subtree, LoadOptions.SetLineInfo));
                        }

                        r.Skip();
                        break;
                    case "cbc:CustomizationID":
                        _customization = Token();
                        break;
                    case "cbc:ProfileID":
                        _profile = Token();
                        break;
                    case "cbc:ID":
                        _number = Token();
                        break;
                    case "cbc:IssueDate":
                        _issueDate = DateValue();
                        break;
                    case "cbc:DueDate":
                        _dueDate = DateValue();
                        break;
                    case "cbc:InvoiceTypeCode":
                    case "cbc:CreditNoteTypeCode":
                        _typeCode = Token();
                        break;
                    case "cbc:Note":
                        if (TextValue() is { } note)
                        {
                            var (subject, text) = UblFormat.SplitNote(note);
                            _notes.Add(new Note { Text = text, SubjectCode = subject });
                        }

                        break;
                    case "cbc:TaxPointDate":
                        _taxPointDate = DateValue();
                        break;
                    case "cbc:DocumentCurrencyCode":
                        _currency = Token();
                        break;
                    case "cbc:TaxCurrencyCode":
                        _taxCurrency = Token();
                        break;
                    case "cbc:AccountingCost":
                        _accountingCost = TextValue();
                        break;
                    case "cbc:BuyerReference":
                        _buyerReference = TextValue();
                        break;
                    case "cac:InvoicePeriod":
                        InvoicePeriodElement();
                        break;
                    case "cac:OrderReference":
                        OrderReferenceElement();
                        break;
                    case "cac:BillingReference":
                        BillingReferenceElement();
                        break;
                    case "cac:DespatchDocumentReference":
                        KeepFirst(ref _despatchAdvice, DocumentReferenceId());
                        break;
                    case "cac:ReceiptDocumentReference":
                        KeepFirst(ref _receivingAdvice, DocumentReferenceId());
                        break;
                    case "cac:OriginatorDocumentReference":
                        KeepFirst(ref _tenderOrLot, DocumentReferenceId());
                        break;
                    case "cac:ContractDocumentReference":
                        KeepFirst(ref _contract, DocumentReferenceId());
                        break;
                    case "cac:AdditionalDocumentReference":
                        AdditionalDocumentReference();
                        break;
                    case "cac:ProjectReference":
                        var project = DocumentReferenceId();
                        _project ??= project is null ? null : new ProjectReference { Id = project };
                        break;
                    case "cac:AccountingSupplierParty":
                        _seller = PartyHolder();
                        break;
                    case "cac:AccountingCustomerParty":
                        _buyer = PartyHolder();
                        break;
                    case "cac:PayeeParty":
                        _payee = PayeeValue();
                        break;
                    case "cac:TaxRepresentativeParty":
                        _taxRepresentative = TaxRepresentativeValue();
                        break;
                    case "cac:Delivery":
                        var delivery = DeliveryValue();
                        _delivery ??= delivery;
                        break;
                    case "cac:PaymentMeans":
                        _paymentMeans.Add(PaymentMeansValue());
                        break;
                    case "cac:PaymentTerms":
                        PaymentTermsElement();
                        break;
                    case "cac:PrepaidPayment" when !_creditNote && _customization == XRechnungInvoice.ExtensionSpecificationIdentifier:
                        _thirdPartyPayments.Add(ThirdPartyPaymentValue());
                        break;
                    case "cac:AllowanceCharge":
                        var (isCharge, item) = DocumentAllowanceChargeValue();
                        (isCharge ? _charges : _allowances).Add(item);
                        break;
                    case "cac:TaxTotal":
                        _taxTotals.Add(TaxTotalValue());
                        break;
                    case "cac:LegalMonetaryTotal":
                        _totals = TotalsValue();
                        break;
                    case "cac:InvoiceLine":
                    case "cac:CreditNoteLine":
                        _lines.Add((InvoiceLine)Line(isSubLine: false));
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            if (_customization is not null && deferred is not null)
            {
                ReadDeferred(deferred);
            }

            return BuildInvoice(root);
        }

        private void ReadDeferred(List<XElement> elements)
        {
            foreach (var element in elements)
            {
                using var xml = element.CreateReader();
                xml.MoveToContent();
                var reader = new Reader(xml) { _customization = _customization, _currency = _currency };
                if (element.Name.LocalName == "InvoiceLine")
                {
                    _lines.Add((InvoiceLine)reader.Line(isSubLine: false));
                }
                else if (_customization == XRechnungInvoice.ExtensionSpecificationIdentifier)
                {
                    _thirdPartyPayments.Add(reader.ThirdPartyPaymentValue());
                }
            }
        }

        private Invoice BuildInvoice(Position root)
        {
            var totals = _totals ?? throw Error("cac:LegalMonetaryTotal (BG-22) is missing.", root);
            var currency = _currency ?? throw Error("cbc:DocumentCurrencyCode (BT-5) is missing.", root);
            var seller = _seller ?? throw Error("cac:AccountingSupplierParty/cac:Party (BG-4) is missing.", root);
            var buyer = _buyer ?? throw Error("cac:AccountingCustomerParty/cac:Party (BG-7) is missing.", root);

            // BT-110 is the tax total in the invoice currency; BT-111 the one in the VAT accounting currency (BT-6).
            var vatTotal = _taxTotals.FirstOrDefault(t => t.Currency is null || t.Currency == currency)?.Amount;
            var accountingVatTotal = _taxCurrency is not null && _taxCurrency != currency
                ? _taxTotals.FirstOrDefault(t => t.Currency == _taxCurrency)?.Amount
                : null;

            return new Invoice
            {
                Number = _number ?? throw Error("cbc:ID (BT-1) is missing.", root),
                IssueDate = _issueDate ?? throw Error("cbc:IssueDate (BT-2) is missing.", root),
                TypeCode = _typeCode ?? throw Error(
                    $"cbc:{(_creditNote ? "CreditNoteTypeCode" : "InvoiceTypeCode")} (BT-3) is missing.", root),
                CurrencyCode = currency,
                VatAccountingCurrencyCode = _taxCurrency,
                VatPointDate = _taxPointDate,
                VatPointDateCode = _vatPointDateCode,
                PaymentDueDate = _dueDate ?? _paymentMeans.Select(m => m.DueDate).FirstOrDefault(d => d is not null),
                BuyerReference = _buyerReference,
                Project = _project,
                ContractReference = _contract,
                PurchaseOrderReference = _purchaseOrder,
                SalesOrderReference = _salesOrder,
                ReceivingAdviceReference = _receivingAdvice,
                DespatchAdviceReference = _despatchAdvice,
                TenderOrLotReference = _tenderOrLot,
                InvoicedObjectIdentifier = _invoicedObject,
                AdditionalInvoicedObjectIdentifiers = _additionalObjects.ToValueList(),
                BuyerAccountingReference = _accountingCost,
                PaymentTerms = _paymentTerms,
                Notes = _notes.ToValueList(),
                BusinessProcessType = _profile,
                SpecificationIdentifier = _customization ?? throw Error("cbc:CustomizationID (BT-24) is missing.", root),
                PrecedingInvoices = _preceding.ToValueList(),
                Seller = seller.Party,
                Buyer = buyer.Party,
                Payee = _payee?.Payee,
                TaxRepresentative = _taxRepresentative,
                Delivery = _delivery,
                InvoicingPeriod = _invoicingPeriod,
                PaymentInstructions = BuildPaymentInstructions(),
                ThirdPartyPayments = _thirdPartyPayments
                    .Select(payment => payment.CurrencyCode == currency ? payment with { CurrencyCode = null } : payment)
                    .ToValueList(),
                Allowances = _allowances.ToValueList(),
                Charges = _charges.ToValueList(),
                Totals = new DocumentTotals
                {
                    LineNetTotal = totals.LineExtension ?? throw Error("cbc:LineExtensionAmount (BT-106) is missing.", totals.Position),
                    AllowanceTotal = totals.AllowanceTotal,
                    ChargeTotal = totals.ChargeTotal,
                    TaxExclusiveTotal = totals.TaxExclusive ?? throw Error("cbc:TaxExclusiveAmount (BT-109) is missing.", totals.Position),
                    VatTotal = vatTotal,
                    VatTotalInAccountingCurrency = accountingVatTotal,
                    TaxInclusiveTotal = totals.TaxInclusive ?? throw Error("cbc:TaxInclusiveAmount (BT-112) is missing.", totals.Position),
                    PrepaidAmount = totals.Prepaid,
                    RoundingAmount = totals.Rounding,
                    AmountDue = totals.Payable ?? throw Error("cbc:PayableAmount (BT-115) is missing.", totals.Position),
                },
                VatBreakdown = _taxTotals.SelectMany(t => t.Subtotals).ToValueList(),
                SupportingDocuments = _supportingDocuments.ToValueList(),
                Lines = _lines.ToValueList(),
            };
        }

        // Set only if the writer would choose another place. UBL-SR-29 allows one identifier, so the payee's counts if both have one.
        private CreditorIdentifierParty? CreditorParty() =>
            _payee is { SepaCreditor: null } && !string.IsNullOrWhiteSpace(_seller?.SepaCreditor) ? CreditorIdentifierParty.Seller : null;

        private PaymentInstructions? BuildPaymentInstructions()
        {
            var first = _paymentMeans.Count > 0 ? _paymentMeans[0] : null;
            var mandate = _paymentMeans.Select(m => m.Mandate).FirstOrDefault(m => m is not null);

            // BT-90 is the SEPA identifier of the payee, or of the seller when there is no payee.
            var creditor = _payee?.SepaCreditor ?? _seller?.SepaCreditor;
            DirectDebit? directDebit = mandate is not null || creditor is not null
                ? new DirectDebit
                {
                    MandateReference = mandate?.Id,
                    CreditorIdentifier = creditor,
                    CreditorIdentifierParty = CreditorParty(),
                    DebitedAccountIdentifier = mandate?.DebitedAccount,
                }
                : null;

            if (first is null && directDebit is null)
            {
                return null;
            }

            return new PaymentInstructions
            {
                TypeCode = first?.Code,
                TypeText = _paymentMeans.Select(m => m.Name).FirstOrDefault(n => n is not null),
                RemittanceInformation = _paymentMeans.Select(m => m.PaymentId).FirstOrDefault(p => p is not null),
                CreditTransfers = _paymentMeans.Where(m => m.Transfer is not null).Select(m => m.Transfer!).ToValueList(),
                Card = _paymentMeans.Select(m => m.Card).FirstOrDefault(c => c is not null),
                DirectDebit = directDebit,
            };
        }

        private void InvoicePeriodElement()
        {
            var (period, code) = PeriodValue();
            if (_invoicingPeriod is null && (period.Start is not null || period.End is not null))
            {
                _invoicingPeriod = period;
            }

            if (code is not null)
            {
                _vatPointDateCode ??= UblFormat.VatPointDateCodeFromUbl(code);
            }
        }

        private void OrderReferenceElement()
        {
            string? id = null;
            string? sales = null;
            Children(name =>
            {
                switch (name)
                {
                    case "cbc:ID":
                        id = TextValue();
                        break;
                    case "cbc:SalesOrderID":
                        sales = TextValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            // "NA" stands for "no purchase order" when only the sales order reference (BT-14) is known.
            _purchaseOrder = sales is not null && id?.Trim() == UblWriter.NoPurchaseOrder ? null : id;
            _salesOrder = sales;
        }

        private void BillingReferenceElement() => Children(name =>
        {
            if (name == "cac:InvoiceDocumentReference")
            {
                string? id = null;
                DateOnly? issued = null;
                Children(child =>
                {
                    switch (child)
                    {
                        case "cbc:ID":
                            id = TextValue();
                            break;
                        case "cbc:IssueDate":
                            issued = DateValue();
                            break;
                        default:
                            r.Skip();
                            break;
                    }
                });
                _preceding.Add(new PrecedingInvoiceReference { Number = id, IssueDate = issued });
            }
            else
            {
                r.Skip();
            }
        });

        /// <summary>Reads the <c>cbc:ID</c> of a document reference.</summary>
        private string? DocumentReferenceId()
        {
            string? id = null;
            Children(name =>
            {
                if (name == "cbc:ID")
                {
                    KeepFirst(ref id, TextValue());
                }
                else
                {
                    r.Skip();
                }
            });
            return id;
        }

        private void AdditionalDocumentReference()
        {
            var position = Position();
            Identifier? id = null;
            string? typeCode = null;
            string? description = null;
            string? uri = null;
            Attachment? attachment = null;
            Children(name =>
            {
                switch (name)
                {
                    case "cbc:ID":
                        id = IdValue();
                        break;
                    case "cbc:DocumentTypeCode":
                        typeCode = Token();
                        break;
                    case "cbc:DocumentDescription":
                        KeepFirst(ref description, TextValue());
                        break;
                    case "cac:Attachment":
                        Children(child =>
                        {
                            switch (child)
                            {
                                case "cbc:EmbeddedDocumentBinaryObject":
                                    attachment = AttachmentValue();
                                    break;
                                case "cac:ExternalReference":
                                    Children(grandchild =>
                                    {
                                        if (grandchild == "cbc:URI")
                                        {
                                            uri = Token();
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
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            switch (typeCode)
            {
                case ReferencedDocumentTypeCodes.InvoicedObject:
                    if (_invoicedObject is null)
                    {
                        _invoicedObject = id ?? throw Error("The invoiced object reference has no cbc:ID (BT-18).", position);
                    }
                    else if (id is not null)
                    {
                        _additionalObjects.Add(id);
                    }

                    break;
                case UblWriter.UblProjectDocumentTypeCode:
                    var projectId = id?.Value ?? throw Error("The project reference has no cbc:ID (BT-11).", position);
                    _project ??= new ProjectReference { Id = projectId };
                    break;
                default:
                    _supportingDocuments.Add(new SupportingDocument
                    {
                        Reference = id?.Value,
                        Description = description,
                        ExternalLocation = uri,
                        Attachment = attachment,
                    });
                    break;
            }
        }

        private Attachment AttachmentValue()
        {
            var position = Position();
            var mimeCode = r.GetAttribute("mimeCode")?.Trim() ?? throw Error("cbc:EmbeddedDocumentBinaryObject has no mimeCode.", position);
            var fileName = r.GetAttribute("filename") ?? throw Error("cbc:EmbeddedDocumentBinaryObject has no filename.", position);
            var text = r.ReadElementContentAsString();
            try
            {
                return new Attachment { MimeCode = mimeCode, FileName = fileName, Content = Convert.FromBase64String(text) };
            }
            catch (FormatException exception)
            {
                throw Error($"cbc:EmbeddedDocumentBinaryObject is not valid base64: {exception.Message}", position);
            }
        }

        private PartyData? PartyHolder()
        {
            PartyData? party = null;
            Children(name =>
            {
                if (name == "cac:Party")
                {
                    party = PartyValue();
                }
                else
                {
                    r.Skip();
                }
            });
            return party;
        }

        private PartyData PartyValue()
        {
            Identifier? endpoint = null;
            var identifiers = new List<Identifier>();
            string? sepa = null;
            string? tradingName = null;
            PostalAddress? address = null;
            string? vat = null;
            string? taxNumber = null;
            string? taxScheme = null;
            string? name = null;
            Identifier? legal = null;
            string? legalForm = null;
            Contact? contact = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:EndpointID":
                        endpoint = IdValue();
                        break;
                    case "cac:PartyIdentification":
                        if (PartyIdentificationValue() is { } identifier)
                        {
                            if (IsSepa(identifier))
                            {
                                sepa ??= identifier.Value;
                            }
                            else
                            {
                                identifiers.Add(identifier);
                            }
                        }

                        break;
                    case "cac:PartyName":
                        KeepFirst(ref tradingName, PartyNameValue());
                        break;
                    case "cac:PostalAddress":
                        address = AddressValue();
                        break;
                    case "cac:PartyTaxScheme":
                        var (companyId, scheme) = PartyTaxSchemeValue();
                        if (companyId is not null)
                        {
                            if (string.Equals(scheme?.Trim(), "VAT", StringComparison.OrdinalIgnoreCase))
                            {
                                vat ??= companyId;
                            }
                            else
                            {
                                // The scheme belongs to the registration that is kept, and to no other.
                                taxScheme = taxNumber is null && companyId.Length > 0 ? Supplied(scheme, UblWriter.TaxRegistrationScheme) : taxScheme;
                                taxNumber ??= companyId;
                            }
                        }

                        break;
                    case "cac:PartyLegalEntity":
                        Children(child =>
                        {
                            switch (child)
                            {
                                case "cbc:RegistrationName":
                                    KeepFirst(ref name, TextValue());
                                    break;
                                case "cbc:CompanyID":
                                    KeepFirst(ref legal, IdValue());
                                    break;
                                case "cbc:CompanyLegalForm":
                                    KeepFirst(ref legalForm, TextValue());
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "cac:Contact":
                        contact = ContactValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new PartyData(
                new Party
                {
                    Name = name,
                    TradingName = tradingName,
                    Identifiers = identifiers.ToValueList(),
                    LegalRegistrationIdentifier = legal,
                    VatIdentifier = vat,
                    TaxRegistrationIdentifier = taxNumber,
                    TaxRegistrationSchemeId = taxScheme,
                    AdditionalLegalInformation = legalForm,
                    ElectronicAddress = endpoint,
                    Address = address,
                    Contact = contact,
                },
                sepa);
        }

        private PayeeData PayeeValue()
        {
            Identifier? identifier = null;
            string? sepa = null;
            string? name = null;
            Identifier? legal = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cac:PartyIdentification":
                        if (PartyIdentificationValue() is { } id)
                        {
                            if (IsSepa(id))
                            {
                                sepa ??= id.Value;
                            }
                            else
                            {
                                identifier ??= id;
                            }
                        }

                        break;
                    case "cac:PartyName":
                        KeepFirst(ref name, PartyNameValue());
                        break;
                    case "cac:PartyLegalEntity":
                        Children(child =>
                        {
                            if (child == "cbc:CompanyID")
                            {
                                KeepFirst(ref legal, IdValue());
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
            return new PayeeData(new Payee { Name = name, Identifier = identifier, LegalRegistrationIdentifier = legal }, sepa);
        }

        private TaxRepresentative TaxRepresentativeValue()
        {
            string? name = null;
            PostalAddress? address = null;
            string? vat = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cac:PartyName":
                        KeepFirst(ref name, PartyNameValue());
                        break;
                    case "cac:PostalAddress":
                        address = AddressValue();
                        break;
                    case "cac:PartyTaxScheme":
                        KeepFirst(ref vat, PartyTaxSchemeValue().CompanyId);
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new TaxRepresentative { Name = name, Address = address, VatIdentifier = vat };
        }

        private Identifier? PartyIdentificationValue()
        {
            Identifier? id = null;
            Children(name =>
            {
                if (name == "cbc:ID")
                {
                    var identifier = IdValue();
                    id ??= identifier;
                }
                else
                {
                    r.Skip();
                }
            });
            return id;
        }

        private string? PartyNameValue()
        {
            string? name = null;
            Children(element =>
            {
                if (element == "cbc:Name")
                {
                    KeepFirst(ref name, TextValue());
                }
                else
                {
                    r.Skip();
                }
            });
            return name;
        }

        // A blank code and the one that the writer supplies by itself say nothing.
        private static string? Supplied(string? code, string implied) =>
            string.IsNullOrWhiteSpace(code) || string.Equals(code, implied, StringComparison.OrdinalIgnoreCase) ? null : code;

        private (string? CompanyId, string? Scheme) PartyTaxSchemeValue()
        {
            string? companyId = null;
            string? scheme = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:CompanyID":
                        companyId = Token();
                        break;
                    case "cac:TaxScheme":
                        scheme = TaxSchemeId();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return (companyId, scheme);
        }

        private string? TaxSchemeId()
        {
            string? id = null;
            Children(element =>
            {
                if (element == "cbc:ID")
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

        private Contact ContactValue()
        {
            string? name = null;
            string? telephone = null;
            string? email = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:Name":
                        name = TextValue();
                        break;
                    case "cbc:Telephone":
                        telephone = TextValue();
                        break;
                    case "cbc:ElectronicMail":
                        email = Token();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new Contact { Name = name, Telephone = telephone, Email = email };
        }

        private PostalAddress AddressValue()
        {
            var position = Position();
            string? street = null;
            string? additional = null;
            string? line3 = null;
            string? city = null;
            string? postCode = null;
            string? subdivision = null;
            string? country = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:StreetName":
                        street = TextValue();
                        break;
                    case "cbc:AdditionalStreetName":
                        additional = TextValue();
                        break;
                    case "cbc:CityName":
                        city = TextValue();
                        break;
                    case "cbc:PostalZone":
                        postCode = Token();
                        break;
                    case "cbc:CountrySubentity":
                        subdivision = TextValue();
                        break;
                    case "cac:AddressLine":
                        Children(child =>
                        {
                            if (child == "cbc:Line")
                            {
                                KeepFirst(ref line3, TextValue());
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "cac:Country":
                        Children(child =>
                        {
                            if (child == "cbc:IdentificationCode")
                            {
                                country = Token();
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

            return new PostalAddress
            {
                Line1 = street,
                Line2 = additional,
                Line3 = line3,
                City = city,
                PostCode = postCode,
                CountrySubdivision = subdivision,
                CountryCode = country ?? throw Error("The address has no cac:Country/cbc:IdentificationCode.", position),
            };
        }

        private Delivery? DeliveryValue()
        {
            DateOnly? date = null;
            Identifier? location = null;
            PostalAddress? address = null;
            string? name = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ActualDeliveryDate":
                        date = DateValue();
                        break;
                    case "cac:DeliveryLocation":
                        Children(child =>
                        {
                            switch (child)
                            {
                                case "cbc:ID":
                                    location = IdValue();
                                    break;
                                case "cac:Address":
                                    address = AddressValue();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "cac:DeliveryParty":
                        Children(child =>
                        {
                            if (child == "cac:PartyName")
                            {
                                KeepFirst(ref name, PartyNameValue());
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

            return date is null && location is null && address is null && name is null
                ? null
                : new Delivery { ActualDeliveryDate = date, LocationIdentifier = location, Address = address, Name = name };
        }

        private PaymentMeansData PaymentMeansValue()
        {
            var position = Position();
            string? code = null;
            string? name = null;
            DateOnly? dueDate = null;
            string? paymentId = null;
            PaymentCard? card = null;
            CreditTransfer? transfer = null;
            MandateData? mandate = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:PaymentMeansCode":
                        var text = r.GetAttribute("name");
                        name = string.IsNullOrWhiteSpace(text) ? null : text;
                        code = Token();
                        break;
                    case "cbc:PaymentDueDate":
                        dueDate = DateValue();
                        break;
                    case "cbc:PaymentID":
                        KeepFirst(ref paymentId, TextValue());
                        break;
                    case "cac:CardAccount":
                        card = CardValue();
                        break;
                    case "cac:PayeeFinancialAccount":
                        transfer = CreditTransferValue();
                        break;
                    case "cac:PaymentMandate":
                        mandate = MandateValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new PaymentMeansData(
                code ?? throw Error("cac:PaymentMeans has no cbc:PaymentMeansCode (BT-81).", position),
                name,
                dueDate,
                paymentId,
                card,
                transfer,
                mandate);
        }

        private PaymentCard CardValue()
        {
            var position = Position();
            string? number = null;
            string? holder = null;
            string? network = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:PrimaryAccountNumberID":
                        number = Token();
                        break;
                    case "cbc:NetworkID":
                        network = Token();
                        break;
                    case "cbc:HolderName":
                        holder = TextValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new PaymentCard
            {
                PrimaryAccountNumber = number ?? throw Error("cac:CardAccount has no cbc:PrimaryAccountNumberID (BT-87).", position),
                HolderName = holder,
                NetworkId = Supplied(network, UblWriter.UnknownCardNetwork),
            };
        }

        private CreditTransfer? CreditTransferValue()
        {
            string? id = null;
            string? name = null;
            string? bic = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ID":
                        id = Token();
                        break;
                    case "cbc:Name":
                        name = TextValue();
                        break;
                    case "cac:FinancialInstitutionBranch":
                        Children(child =>
                        {
                            if (child == "cbc:ID")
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

            if (id is null && name is null && bic is null)
            {
                return null;
            }

            var isIban = id is not null && UblFormat.LooksLikeIban(id);
            return new CreditTransfer
            {
                Iban = isIban ? id : null,
                ProprietaryId = isIban ? null : id,
                AccountName = name,
                ServiceProviderIdentifier = bic,
            };
        }

        private MandateData MandateValue()
        {
            string? id = null;
            string? debited = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ID":
                        id = Token();
                        break;
                    case "cac:PayerFinancialAccount":
                        Children(child =>
                        {
                            if (child == "cbc:ID")
                            {
                                debited = Token();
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
            return new MandateData(id, debited);
        }

        private void PaymentTermsElement() => Children(element =>
        {
            if (element == "cbc:Note")
            {
                KeepFirst(ref _paymentTerms, TextValue());
            }
            else
            {
                r.Skip();
            }
        });

        private ThirdPartyPayment ThirdPartyPaymentValue()
        {
            string? type = null;
            decimal? amount = null;
            string? currency = null;
            string? description = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ID":
                        type = Token();
                        break;
                    case "cbc:PaidAmount":
                        currency = NullIfEmpty(r.GetAttribute("currencyID"));
                        amount = DecimalValue();
                        break;
                    case "cbc:InstructionID":
                        description = TextValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new ThirdPartyPayment { Type = type, Amount = amount, CurrencyCode = currency, Description = description };
        }

        private (bool IsCharge, DocumentAllowanceCharge Item) DocumentAllowanceChargeValue()
        {
            var data = AllowanceChargeData();
            return (data.IsCharge, new DocumentAllowanceCharge
            {
                Amount = data.Amount,
                BaseAmount = data.BaseAmount,
                Percentage = data.Percentage,
                VatCategoryCode = data.CategoryCode,
                VatRate = data.Rate,
                Reason = data.Reason,
                ReasonCode = data.ReasonCode,
            });
        }

        private (bool IsCharge, LineAllowanceCharge Item) LineAllowanceChargeValue()
        {
            var data = AllowanceChargeData();
            return (data.IsCharge, new LineAllowanceCharge
            {
                Amount = data.Amount,
                BaseAmount = data.BaseAmount,
                Percentage = data.Percentage,
                Reason = data.Reason,
                ReasonCode = data.ReasonCode,
            });
        }

        private AllowanceChargeRecord AllowanceChargeData()
        {
            var position = Position();
            bool? isCharge = null;
            string? reasonCode = null;
            string? reason = null;
            decimal? percentage = null;
            decimal? amount = null;
            decimal? baseAmount = null;
            string? category = null;
            decimal? rate = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ChargeIndicator":
                        isCharge = IndicatorValue();
                        break;
                    case "cbc:AllowanceChargeReasonCode":
                        reasonCode = Token();
                        break;
                    case "cbc:AllowanceChargeReason":
                        var allowanceReason = TextValue();
                        reason ??= allowanceReason;
                        break;
                    case "cbc:MultiplierFactorNumeric":
                        percentage = DecimalValue();
                        break;
                    case "cbc:Amount":
                        amount = DecimalValue();
                        break;
                    case "cbc:BaseAmount":
                        baseAmount = DecimalValue();
                        break;
                    case "cac:TaxCategory":
                        var tax = TaxCategoryValue();
                        category ??= tax.Id;
                        rate ??= tax.Percent;
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new AllowanceChargeRecord(
                isCharge ?? throw Error("cac:AllowanceCharge has no cbc:ChargeIndicator.", position),
                amount ?? throw Error("cac:AllowanceCharge has no cbc:Amount.", position),
                baseAmount,
                percentage,
                reasonCode,
                reason,
                category,
                rate);
        }

        private TaxCategoryData TaxCategoryValue()
        {
            string? id = null;
            decimal? percent = null;
            string? reasonCode = null;
            string? reason = null;
            string? scheme = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ID":
                        id = Token();
                        break;
                    case "cac:TaxScheme":
                        scheme = TaxSchemeId();
                        break;
                    case "cbc:Percent":
                        percent = DecimalValue();
                        break;
                    case "cbc:TaxExemptionReasonCode":
                        reasonCode = Token();
                        break;
                    case "cbc:TaxExemptionReason":
                        var exemptionReason = TextValue();
                        reason ??= exemptionReason;
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new TaxCategoryData(id, percent, reasonCode, reason, scheme);
        }

        private TaxTotalData TaxTotalValue()
        {
            var position = Position();
            decimal? amount = null;
            string? currency = null;
            var subtotals = new List<VatBreakdown>();
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:TaxAmount":
                        currency = r.GetAttribute("currencyID")?.Trim();
                        amount = DecimalValue();
                        break;
                    case "cac:TaxSubtotal":
                        subtotals.Add(TaxSubtotalValue());
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new TaxTotalData(
                amount ?? throw Error("cac:TaxTotal has no cbc:TaxAmount.", position),
                string.IsNullOrEmpty(currency) ? null : currency,
                subtotals);
        }

        private VatBreakdown TaxSubtotalValue()
        {
            var position = Position();
            decimal? taxable = null;
            decimal? tax = null;
            TaxCategoryData? category = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:TaxableAmount":
                        taxable = DecimalValue();
                        break;
                    case "cbc:TaxAmount":
                        tax = DecimalValue();
                        break;
                    case "cac:TaxCategory":
                        category = TaxCategoryValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return new VatBreakdown
            {
                TaxableAmount = taxable,
                TaxAmount = tax,
                CategoryCode = category?.Id ?? throw Error("cac:TaxSubtotal has no cac:TaxCategory/cbc:ID (BT-118).", position),
                Rate = category.Percent,
                ExemptionReason = category.Reason,
                ExemptionReasonCode = category.ReasonCode,
            };
        }

        private TotalsData TotalsValue()
        {
            var totals = new TotalsData(Position());
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:LineExtensionAmount":
                        totals.LineExtension = DecimalValue();
                        break;
                    case "cbc:TaxExclusiveAmount":
                        totals.TaxExclusive = DecimalValue();
                        break;
                    case "cbc:TaxInclusiveAmount":
                        totals.TaxInclusive = DecimalValue();
                        break;
                    case "cbc:AllowanceTotalAmount":
                        totals.AllowanceTotal = DecimalValue();
                        break;
                    case "cbc:ChargeTotalAmount":
                        totals.ChargeTotal = DecimalValue();
                        break;
                    case "cbc:PrepaidAmount":
                        totals.Prepaid = DecimalValue();
                        break;
                    case "cbc:PayableRoundingAmount":
                        totals.Rounding = DecimalValue();
                        break;
                    case "cbc:PayableAmount":
                        totals.Payable = DecimalValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return totals;
        }

        private InvoiceLineBase Line(bool isSubLine)
        {
            var position = Position();
            string? id = null;
            string? note = null;
            decimal? quantity = null;
            string? unitCode = null;
            decimal? netAmount = null;
            string? netCurrency = null;
            string? accountingCost = null;
            Period? period = null;
            string? orderLine = null;
            var objects = new List<LineObjectReference>();
            var allowances = new List<LineAllowanceCharge>();
            var charges = new List<LineAllowanceCharge>();
            List<SubInvoiceLine>? subLines = null;
            ItemData? item = null;
            PriceDetails? price = null;
            string? priceCurrency = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:ID":
                        id = Token();
                        break;
                    case "cbc:Note":
                        var lineNote = TextValue();
                        note ??= lineNote;
                        break;
                    case "cbc:InvoicedQuantity":
                    case "cbc:CreditedQuantity":
                        unitCode = NullIfEmpty(r.GetAttribute("unitCode"));
                        quantity = DecimalValue();
                        break;
                    case "cbc:LineExtensionAmount":
                        netCurrency = ForeignCurrency();
                        netAmount = DecimalValue();
                        break;
                    case "cbc:AccountingCost":
                        accountingCost = TextValue();
                        break;
                    case "cac:InvoicePeriod":
                        var (linePeriod, _) = PeriodValue();
                        period ??= linePeriod;
                        break;
                    case "cac:OrderLineReference":
                        Children(child =>
                        {
                            if (child == "cbc:LineID")
                            {
                                var reference = TextValue();
                                orderLine ??= reference;
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "cac:DocumentReference":
                        if (LineObject() is { } lineObject)
                        {
                            objects.Add(lineObject);
                        }

                        break;
                    case "cac:AllowanceCharge":
                        var (isCharge, allowanceCharge) = LineAllowanceChargeValue();
                        (isCharge ? charges : allowances).Add(allowanceCharge);
                        break;
                    case "cac:Item":
                        item = ItemValue();
                        break;
                    case "cac:Price":
                        (price, priceCurrency) = PriceValue();
                        break;
                    case "cac:SubInvoiceLine" when !_creditNote && _customization == XRechnungInvoice.ExtensionSpecificationIdentifier:
                        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                        {
                            throw Error("The invoice line hierarchy (BG-DEX-01) is too deeply nested to read.");
                        }

                        (subLines ??= []).Add((SubInvoiceLine)Line(isSubLine: true));
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var lineId = id ?? throw Error("The invoice line has no cbc:ID (BT-126).", position);
            var itemData = item ?? throw Error($"Line '{lineId}' has no cac:Item (BG-31).", position);
            var category = itemData.CategoryCode
                ?? throw Error($"Line '{lineId}' has no cac:ClassifiedTaxCategory/cbc:ID (BT-151).", position);
            var lineItem = itemData.Item ?? throw Error($"Line '{lineId}' has no cac:Item/cbc:Name (BT-153).", position);
            InvoiceLineBase line = isSubLine
                ? new SubInvoiceLine
                {
                    Id = lineId,
                    Item = lineItem,
                    VatCategoryCode = category,
                    Quantity = quantity,
                    Price = price,
                    NetAmountCurrencyCode = netCurrency,
                    PriceCurrencyCode = priceCurrency,
                    TaxSchemeId = itemData.TaxScheme == UblWriter.VatScheme ? null : itemData.TaxScheme,
                }
                : new InvoiceLine
                {
                    Id = lineId,
                    Item = lineItem,
                    VatCategoryCode = category,
                    Quantity = quantity ?? throw Error($"Line '{lineId}' has no invoiced quantity (BT-129).", position),
                    Price = price ?? throw Error($"Line '{lineId}' has no cac:Price (BG-29).", position),
                };
            var firstObject = objects.FirstOrDefault();
            return line with
            {
                Note = note,
                ObjectIdentifier = firstObject?.Identifier,
                ObjectTypeCode = firstObject?.TypeCode ?? ReferencedDocumentTypeCodes.InvoicedObject,
                AdditionalObjects = objects.Skip(1).ToValueList(),
                UnitCode = unitCode,
                NetAmount = netAmount ?? throw Error($"Line '{lineId}' has no cbc:LineExtensionAmount (BT-131).", position),
                PurchaseOrderLineReference = orderLine,
                BuyerAccountingReference = accountingCost,
                Period = period,
                Allowances = allowances.ToValueList(),
                Charges = charges.ToValueList(),
                VatRate = itemData.Rate,
                SubLines = subLines?.ToValueList() ?? [],
            };
        }

        private LineObjectReference? LineObject()
        {
            Identifier? id = null;
            string? typeCode = null;
            Children(child =>
            {
                switch (child)
                {
                    case "cbc:ID":
                        KeepFirst(ref id, IdValue());
                        break;
                    case "cbc:DocumentTypeCode":
                        typeCode = Token();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return id is null ? null : new LineObjectReference
            {
                Identifier = id,
                TypeCode = NullIfEmpty(typeCode) ?? ReferencedDocumentTypeCodes.InvoicedObject,
            };
        }

        private ItemData ItemValue()
        {
            string? description = null;
            string? name = null;
            string? buyerId = null;
            string? sellerId = null;
            Identifier? standardId = null;
            string? origin = null;
            var classifications = new List<ItemClassification>();
            string? category = null;
            decimal? rate = null;
            string? scheme = null;
            var properties = new List<ItemProperty>();
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:Description":
                        var itemDescription = TextValue();
                        description ??= itemDescription;
                        break;
                    case "cbc:Name":
                        name = TextValue();
                        break;
                    case "cac:BuyersItemIdentification":
                        buyerId = PartyIdentificationValue()?.Value;
                        break;
                    case "cac:SellersItemIdentification":
                        sellerId = PartyIdentificationValue()?.Value;
                        break;
                    case "cac:StandardItemIdentification":
                        standardId = PartyIdentificationValue();
                        break;
                    case "cac:OriginCountry":
                        Children(child =>
                        {
                            if (child == "cbc:IdentificationCode")
                            {
                                origin = Token();
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "cac:CommodityClassification":
                        Children(child =>
                        {
                            if (child == "cbc:ItemClassificationCode")
                            {
                                var listId = NullIfEmpty(r.GetAttribute("listID"));
                                var listVersion = NullIfEmpty(r.GetAttribute("listVersionID"));
                                classifications.Add(new ItemClassification { Code = Token(), ListId = listId, ListVersionId = listVersion });
                            }
                            else
                            {
                                r.Skip();
                            }
                        });
                        break;
                    case "cac:ClassifiedTaxCategory":
                        var tax = TaxCategoryValue();
                        scheme = category is null ? tax.Scheme : scheme;
                        category ??= tax.Id;
                        rate ??= tax.Percent;
                        break;
                    case "cac:AdditionalItemProperty":
                        string? propertyName = null;
                        string? propertyValue = null;
                        Children(child =>
                        {
                            switch (child)
                            {
                                case "cbc:Name":
                                    propertyName = TextValue();
                                    break;
                                case "cbc:Value":
                                    propertyValue = TextValue();
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        if (propertyName is not null)
                        {
                            properties.Add(new ItemProperty(propertyName, propertyValue ?? string.Empty));
                        }

                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var item = name is null
                ? null
                : new Item
                {
                    Name = name,
                    Description = description,
                    SellerIdentifier = sellerId,
                    BuyerIdentifier = buyerId,
                    StandardIdentifier = standardId,
                    Classifications = classifications.ToValueList(),
                    OriginCountryCode = origin,
                    Properties = properties.ToValueList(),
                };
            return new ItemData(item, category, rate, scheme);
        }

        /// <summary>The price and its currency. Amounts in different currencies have no common one, so none is given.</summary>
        private (PriceDetails Price, string? Currency) PriceValue()
        {
            var position = Position();
            decimal? amount = null;
            decimal? baseQuantity = null;
            string? baseUnit = null;
            decimal? discount = null;
            decimal? gross = null;
            string? currency = null;
            string? discountCurrency = null;
            string? grossCurrency = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:PriceAmount":
                        currency = ForeignCurrency();
                        amount = DecimalValue();
                        break;
                    case "cbc:BaseQuantity":
                        baseUnit = NullIfEmpty(r.GetAttribute("unitCode"));
                        baseQuantity = DecimalValue();
                        break;
                    case "cac:AllowanceCharge":
                        Children(child =>
                        {
                            switch (child)
                            {
                                case "cbc:Amount":
                                    discountCurrency = ForeignCurrency();
                                    discount = DecimalValue();
                                    break;
                                case "cbc:BaseAmount":
                                    grossCurrency = ForeignCurrency();
                                    gross = DecimalValue();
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

            var price = new PriceDetails
            {
                NetPrice = amount ?? throw Error("cac:Price has no cbc:PriceAmount (BT-146).", position),
                // UBL requires an amount next to the gross price; a zero discount with a gross price is no discount.
                PriceDiscount = discount == 0m && gross is not null ? null : discount,
                GrossPrice = gross,
                BaseQuantity = baseQuantity,
                BaseQuantityUnitCode = baseUnit,
            };
            var common = (price.PriceDiscount is null || discountCurrency == currency) && (gross is null || grossCurrency == currency);
            return (price, common ? currency : null);
        }

        private (Period Period, string? DescriptionCode) PeriodValue()
        {
            DateOnly? start = null;
            DateOnly? end = null;
            string? code = null;
            Children(element =>
            {
                switch (element)
                {
                    case "cbc:StartDate":
                        start = DateValue();
                        break;
                    case "cbc:EndDate":
                        end = DateValue();
                        break;
                    case "cbc:DescriptionCode":
                        var descriptionCode = Token();
                        code ??= descriptionCode;
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return (new Period { Start = start, End = end }, code);
        }

        private bool IndicatorValue()
        {
            var position = Position();
            var text = Token();
            return text switch
            {
                "true" or "1" => true,
                "false" or "0" => false,
                _ => throw Error($"'{text}' is not a boolean indicator.", position),
            };
        }

        private DateOnly DateValue()
        {
            var position = Position();
            var text = r.ReadElementContentAsString();
            return UblFormat.TryParseDate(text, out var date)
                ? date
                : throw Error($"'{text}' is not a date (YYYY-MM-DD).", position);
        }

        private Identifier? IdValue()
        {
            var scheme = NullIfEmpty(r.GetAttribute("schemeID"));
            return Token() is { } value ? new Identifier(value, scheme) : null;
        }

        private decimal DecimalValue()
        {
            var position = Position();
            var text = r.ReadElementContentAsString();
            return ExactDecimal.TryParse(text, out var value)
                ? value
                : throw Error($"'{text}' is not a decimal number the model can store exactly.", position);
        }

        /// <summary>The currency of the current amount, or <see langword="null"/> for the invoice currency (BT-5).</summary>
        private string? ForeignCurrency() => NullIfEmpty(r.GetAttribute("currencyID")) is { } code && code != _currency ? code : null;

        /// <summary>The element's text, trimmed; an element without content counts as absent, as the writer treats it.</summary>
        private string? Token() => NullIfEmpty(r.ReadElementContentAsString());

        /// <summary>The element's text as written; an element with only white space counts as absent.</summary>
        private string? TextValue()
        {
            var text = r.ReadElementContentAsString();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static bool IsSepa(Identifier identifier) =>
            string.Equals(identifier.SchemeId, UblWriter.SepaScheme, StringComparison.OrdinalIgnoreCase);

        // Read every occurrence before selecting the first. Short-circuiting the read leaves
        // Children positioned on the same start element for the next iteration.
        private static void KeepFirst<T>(ref T? target, T? value) where T : class => target ??= value;

        /// <summary>
        /// Calls <paramref name="handle"/> for each child element in the <c>cac</c> or <c>cbc</c> namespace with the key
        /// <c>cac:Name</c> or <c>cbc:Name</c>; the handler must consume the element. Other nodes and elements of other
        /// namespaces (extensions, signatures) are skipped.
        /// </summary>
        /// <exception cref="InvalidOperationException">The handler left its element unread, which would repeat it forever.</exception>
        internal void Children(Action<string> handle)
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
                    var name = r.NamespaceURI switch
                    {
                        UblNamespaces.Cbc => "cbc:" + r.LocalName,
                        UblNamespaces.Cac => "cac:" + r.LocalName,
                        _ => null,
                    };
                    if (name is null)
                    {
                        r.Skip();
                        continue;
                    }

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

        private Position Position() => new(_lineInfo?.LineNumber, _lineInfo?.LinePosition);

        private InvoiceReadException Error(string message) => Error(message, Position());

        private static InvoiceReadException Error(string message, Position position) => new(new ValidationIssue
        {
            Kind = IssueKind.Format,
            Severity = IssueSeverity.Error,
            Message = message,
            LineNumber = position.Line,
            LinePosition = position.Column,
        });
    }

    private readonly record struct Position(int? Line, int? Column);

    private sealed record PartyData(Party Party, string? SepaCreditor);

    private sealed record PayeeData(Payee Payee, string? SepaCreditor);

    private sealed record MandateData(string? Id, string? DebitedAccount);

    private sealed record PaymentMeansData(
        string Code,
        string? Name,
        DateOnly? DueDate,
        string? PaymentId,
        PaymentCard? Card,
        CreditTransfer? Transfer,
        MandateData? Mandate);

    private sealed record AllowanceChargeRecord(
        bool IsCharge,
        decimal Amount,
        decimal? BaseAmount,
        decimal? Percentage,
        string? ReasonCode,
        string? Reason,
        string? CategoryCode,
        decimal? Rate);

    private sealed record TaxCategoryData(string? Id, decimal? Percent, string? ReasonCode, string? Reason, string? Scheme);

    private sealed record TaxTotalData(decimal Amount, string? Currency, List<VatBreakdown> Subtotals);

    private sealed record ItemData(Item? Item, string? CategoryCode, decimal? Rate, string? TaxScheme);

    private sealed class TotalsData(Position position)
    {
        public Position Position { get; } = position;

        public decimal? LineExtension { get; set; }

        public decimal? TaxExclusive { get; set; }

        public decimal? TaxInclusive { get; set; }

        public decimal? AllowanceTotal { get; set; }

        public decimal? ChargeTotal { get; set; }

        public decimal? Prepaid { get; set; }

        public decimal? Rounding { get; set; }

        public decimal? Payable { get; set; }
    }
}
