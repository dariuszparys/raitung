using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Raitung.Cii;

public static partial class CiiReader
{
    // EXTENDED settlement details that earlier versions skipped. A value that the model cannot hold stays null and the
    // import report names it, so an invoice that could be read before can still be read.
    internal sealed partial class Reader
    {
        private void AdvancePaymentElement()
        {
            decimal? amount = null;
            DateOnly? received = null;
            List<AdvancePaymentTax> taxes = [];
            AdvancePaymentInvoice? invoice = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "PaidAmount":
                        amount = OptionalDecimal();
                        break;
                    case "FormattedReceivedDateTime":
                        received = OptionalDate(Qdt, "DateTimeString");
                        break;
                    case "IncludedTradeTax":
                        taxes.Add(AdvancePaymentTaxValue());
                        break;
                    case "InvoiceSpecifiedReferencedDocument":
                        invoice = AdvancePaymentInvoiceValue();
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            if (amount is { } paid)
            {
                _advancePayments.Add(new AdvancePayment { Amount = paid, ReceivedDate = received, Taxes = taxes.ToValueList(), Invoice = invoice });
            }
        }

        private AdvancePaymentTax AdvancePaymentTaxValue()
        {
            var tax = new AdvancePaymentTax { TypeCode = null };
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "CalculatedAmount":
                        tax = tax with { TaxAmount = OptionalDecimal() };
                        break;
                    case "TypeCode":
                        tax = tax with { TypeCode = OptionalText()?.Trim() };
                        break;
                    case "ExemptionReason":
                        tax = tax with { ExemptionReason = OptionalText() };
                        break;
                    case "CategoryCode":
                        tax = tax with { CategoryCode = OptionalText()?.Trim() };
                        break;
                    case "ExemptionReasonCode":
                        tax = tax with { ExemptionReasonCode = OptionalText()?.Trim() };
                        break;
                    case "RateApplicablePercent":
                        tax = tax with { Rate = OptionalDecimal() };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return tax;
        }

        private AdvancePaymentInvoice AdvancePaymentInvoiceValue()
        {
            var invoice = new AdvancePaymentInvoice();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "IssuerAssignedID":
                        invoice = invoice with { Number = OptionalText()?.Trim() };
                        break;
                    case "TypeCode":
                        invoice = invoice with { TypeCode = OptionalText()?.Trim() };
                        break;
                    case "FormattedIssueDateTime":
                        invoice = invoice with { IssueDate = OptionalDate(Qdt, "DateTimeString") };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return invoice;
        }

        // Both currencies and the rate are mandatory. A record without one of them would be invalid when written, and a rate for
        // 100 units, which only D16B can express, would be wrong. The import report names each value of a dropped record.
        private CurrencyExchange? CurrencyExchangeValue()
        {
            string? source = null;
            string? target = null;
            decimal? rate = null;
            DateOnly? date = null;
            var perUnit = true;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "SourceCurrencyCode":
                        source = OptionalText()?.Trim();
                        break;
                    case "TargetCurrencyCode":
                        target = OptionalText()?.Trim();
                        break;
                    case "SourceUnitBasisNumeric" or "TargetUnitBaseNumeric":
                        perUnit &= OptionalDecimal() == 1m;
                        break;
                    case "ConversionRate":
                        rate = OptionalDecimal();
                        break;
                    case "ConversionRateDateTime":
                        date = OptionalDate(Udt, "DateTimeString");
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return source is not null && target is not null && rate is { } value && perUnit
                ? new CurrencyExchange { SourceCurrencyCode = source, TargetCurrencyCode = target, Rate = value, Date = date }
                : null;
        }

        /// <summary>
        /// Reads a party of EN 16931 and, in EXTENDED, everything else that it holds. The first reading is as strict as in every
        /// profile, the second one never fails.
        /// </summary>
        private (Party Party, ExtendedParty? Details) PartyWithDetails()
        {
            if (!_extended)
            {
                return (PartyValue(), null);
            }

            XElement element;
            using (var subtree = r.ReadSubtree())
            {
                element = XElement.Load(subtree, LoadOptions.SetLineInfo);
            }

            var document = r;
            var result = (Replay(PartyValue), Replay(ExtendedPartyValue));
            r.Read();
            return result;

            T Replay<T>(Func<T> read)
            {
                using var reader = element.CreateReader();
                r = reader;
                r.MoveToContent();
                try
                {
                    return read();
                }
                finally
                {
                    r = document;
                }
            }
        }

        private ExtendedParty? ExtendedPartyValue()
        {
            List<Identifier> ids = [];
            List<Identifier> globalIds = [];
            List<Identifier> taxes = [];
            List<ExtendedContact> contacts = [];
            var party = new ExtendedParty();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "ID":
                        // Factur-X has no scheme here. Keeping one would write the value as a GlobalID with an unknown scheme.
                        ids.Add(OptionalId() with { SchemeId = null });
                        break;
                    case "GlobalID":
                        globalIds.Add(OptionalId());
                        break;
                    case "Name":
                        party = party with { Name = OptionalText() };
                        break;
                    case "RoleCode":
                        party = party with { RoleCode = OptionalText()?.Trim() };
                        break;
                    case "SpecifiedLegalOrganization":
                        Children(Ram, child =>
                        {
                            switch (child)
                            {
                                case "ID":
                                    party = party with { LegalRegistrationIdentifier = OptionalId() };
                                    break;
                                case "TradingBusinessName":
                                    party = party with { TradingName = OptionalText() };
                                    break;
                                case "PostalTradeAddress":
                                    party = party with { LegalAddress = OptionalAddress() };
                                    break;
                                default:
                                    r.Skip();
                                    break;
                            }
                        });
                        break;
                    case "DefinedTradeContact":
                        contacts.Add(ExtendedContactValue());
                        break;
                    case "PostalTradeAddress":
                        party = party with { Address = OptionalAddress() };
                        break;
                    case "URIUniversalCommunication":
                        Only("URIID", () => party = party with { ElectronicAddress = OptionalId() });
                        break;
                    case "SpecifiedTaxRegistration":
                        Identifier? registration = null;
                        Only("ID", () => registration = OptionalId());
                        if (registration is not null)
                        {
                            taxes.Add(registration);
                        }

                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            party = party with
            {
                Identifiers = UnlessBlank(ids.Concat(globalIds), id => id.Value.Length == 0),
                TaxRegistrations = UnlessBlank(taxes, id => id.Value.Length == 0),
                Contacts = UnlessBlank(contacts, contact => contact == new ExtendedContact()),
            };
            return party == new ExtendedParty() ? null : party;

            // Empty elements must not make a party that no other format can carry. Beside others they keep the positions.
            static ValueList<T> UnlessBlank<T>(IEnumerable<T> items, Func<T, bool> blank) => items.All(blank) ? [] : items.ToValueList();
        }

        private ExtendedContact ExtendedContactValue()
        {
            var contact = new ExtendedContact();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "PersonName":
                        contact = contact with { Name = OptionalText() };
                        break;
                    case "DepartmentName":
                        contact = contact with { DepartmentName = OptionalText() };
                        break;
                    case "TypeCode":
                        contact = contact with { TypeCode = OptionalText()?.Trim() };
                        break;
                    case "TelephoneUniversalCommunication":
                        Only("CompleteNumber", () => contact = contact with { Telephone = OptionalText() });
                        break;
                    case "FaxUniversalCommunication":
                        Only("CompleteNumber", () => contact = contact with { Fax = OptionalText() });
                        break;
                    case "EmailURIUniversalCommunication":
                        Only("URIID", () => contact = contact with { Email = OptionalText()?.Trim() });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return contact;
        }

        private PostalAddress? OptionalAddress()
        {
            var empty = new PostalAddress { CountryCode = string.Empty };
            var address = empty;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "PostcodeCode":
                        address = address with { PostCode = OptionalText()?.Trim() };
                        break;
                    case "LineOne":
                        address = address with { Line1 = OptionalText() };
                        break;
                    case "LineTwo":
                        address = address with { Line2 = OptionalText() };
                        break;
                    case "LineThree":
                        address = address with { Line3 = OptionalText() };
                        break;
                    case "CityName":
                        address = address with { City = OptionalText() };
                        break;
                    case "CountryID":
                        address = address with { CountryCode = OptionalText()?.Trim() ?? string.Empty };
                        break;
                    case "CountrySubDivisionName":
                        address = address with { CountrySubdivision = OptionalText() };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return address == empty ? null : address;
        }

        /// <summary>Reads one kind of child and skips the others.</summary>
        private void Only(string child, Action read) => Children(Ram, name =>
        {
            if (name == child)
            {
                read();
            }
            else
            {
                r.Skip();
            }
        });

        private Identifier OptionalId()
        {
            var scheme = r.GetAttribute("schemeID")?.Trim();
            return new Identifier(OptionalText()?.Trim() ?? string.Empty, string.IsNullOrEmpty(scheme) ? null : scheme);
        }

        private decimal? OptionalDecimal() => ExactDecimal.TryParse(OptionalText() ?? string.Empty, out var value) ? value : null;

        private (string? Id, string? LineId, DateOnly? IssueDate) QuotationValue()
        {
            string? id = null;
            string? lineId = null;
            DateOnly? date = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "IssuerAssignedID":
                        id = OptionalText()?.Trim();
                        break;
                    case "LineID":
                        lineId = OptionalText()?.Trim();
                        break;
                    case "FormattedIssueDateTime":
                        date = OptionalDate(Qdt, "DateTimeString");
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return (id, lineId, date);
        }

        /// <summary>A date in format 102. EXTENDED also permits format 205, a time with an offset.</summary>
        private DateOnly? OptionalDate(string childNamespace, string childName)
        {
            DateOnly? value = null;
            Children(childNamespace, name =>
            {
                if (name != childName)
                {
                    r.Skip();
                    return;
                }

                var format = r.GetAttribute("format")?.Trim();
                value = CiiFormat.TryParseDate(OptionalText() ?? string.Empty, out var date) && format == CiiFormat.DateFormatCode ? date : null;
            });
            return value;
        }

        /// <summary>The text of an element, or null if it is blank or holds other elements. The strict readers refuse the latter.</summary>
        private string? OptionalText()
        {
            if (r.IsEmptyElement)
            {
                r.Read();
                return null;
            }

            var text = new StringBuilder();
            var simple = true;
            var depth = r.Depth;
            r.Read();
            while (r.NodeType != XmlNodeType.EndElement || r.Depth != depth)
            {
                if (r.NodeType == XmlNodeType.Element)
                {
                    simple = false;
                    r.Skip();
                    continue;
                }

                if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    text.Append(r.Value);
                }

                r.Read();
            }

            r.Read();
            return simple && !string.IsNullOrWhiteSpace(text.ToString()) ? text.ToString() : null;
        }
    }
}
