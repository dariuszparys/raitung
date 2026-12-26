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
                        tax = tax with { TypeCode = Token() };
                        break;
                    case "ExemptionReason":
                        tax = tax with { ExemptionReason = TextValue() };
                        break;
                    case "CategoryCode":
                        tax = tax with { CategoryCode = Token() };
                        break;
                    case "ExemptionReasonCode":
                        tax = tax with { ExemptionReasonCode = Token() };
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
                        invoice = invoice with { Number = Token() };
                        break;
                    case "TypeCode":
                        invoice = invoice with { TypeCode = Token() };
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

        private decimal? OptionalDecimal() => ExactDecimal.TryParse(TextValue(), out var value) ? value : null;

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
                value = CiiFormat.TryParseDate(TextValue(), out var date) && format == CiiFormat.DateFormatCode ? date : null;
            });
            return value;
        }
    }
}
