namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Writer
    {
        private void AdvancePayment(AdvancePayment advance)
        {
            RequireExtended("BG-X-45");
            Start("SpecifiedAdvancePayment");
            Amount("PaidAmount", advance.Amount);
            if (advance.ReceivedDate is { } received)
            {
                FormattedDate("FormattedReceivedDateTime", received);
            }

            foreach (var tax in advance.Taxes)
            {
                Start("IncludedTradeTax");
                Amount("CalculatedAmount", tax.TaxAmount);
                Text("TypeCode", tax.TypeCode);
                Text("ExemptionReason", tax.ExemptionReason);
                Text("CategoryCode", tax.CategoryCode);
                Text("ExemptionReasonCode", tax.ExemptionReasonCode);
                Decimal("RateApplicablePercent", tax.Rate);
                End();
            }

            if (advance.Invoice is { } invoice)
            {
                Start("InvoiceSpecifiedReferencedDocument");
                Text("IssuerAssignedID", invoice.Number);
                Text("TypeCode", invoice.TypeCode);
                if (invoice.IssueDate is { } issued)
                {
                    FormattedDate("FormattedIssueDateTime", issued);
                }

                End();
            }

            End();
        }

        private void FormattedDate(string name, DateOnly date)
        {
            Start(name);
            Start("qdt", "DateTimeString", Qdt);
            Attribute("format", CiiFormat.DateFormatCode);
            Content(CiiFormat.Date(date));
            End();
            End();
        }
    }
}
