using System.Text;
using System.Xml;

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

        private decimal? OptionalDecimal() => ExactDecimal.TryParse(OptionalText() ?? string.Empty, out var value) ? value : null;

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

        /// <summary>The text of an element, or null if it holds other elements. The strict readers refuse such a document.</summary>
        private string? OptionalText()
        {
            if (r.IsEmptyElement)
            {
                r.Read();
                return string.Empty;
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
            return simple ? text.ToString() : null;
        }
    }
}
