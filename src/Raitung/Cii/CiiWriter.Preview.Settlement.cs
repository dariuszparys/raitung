namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private void Advances()
        {
            for (var i = 0; i < invoice.AdvancePayments.Count; i++)
            {
                var advance = invoice.AdvancePayments[i];
                var path = At("AdvancePayments", i);
                Extended(advance, path, "BG-X-45");
                var written = 0;
                for (var j = 0; j < advance.Taxes.Count; j++)
                {
                    var tax = advance.Taxes[j];
                    var field = At(path + ".Taxes", j);
                    if (tax.TaxAmount is null && tax.Rate is null && !Populated(tax.TypeCode) && !Populated(tax.CategoryCode)
                        && !Populated(tax.ExemptionReason) && !Populated(tax.ExemptionReasonCode))
                    {
                        Omit(field, "BG-X-46", "An empty tax is omitted. The taxes after it move up.");
                        continue;
                    }

                    var target = At(path + ".Taxes", written++);
                    Trimmed(tax.TypeCode, field, target, ".TypeCode", "BT-X-294");
                    Blank(tax.ExemptionReason, field + ".ExemptionReason", "BT-X-295");
                    Trimmed(tax.CategoryCode, field, target, ".CategoryCode", "BT-X-296");
                    Trimmed(tax.ExemptionReasonCode, field, target, ".ExemptionReasonCode", "BT-X-297");
                }

                var reference = path + ".Invoice";
                if (advance.Invoice is { IssueDate: null, Number: null, TypeCode: null })
                {
                    Omit(reference, "BG-X-45", "An empty invoice reference is omitted.");
                }

                Trimmed(advance.Invoice?.Number, reference, reference, ".Number", "BT-X-558");
                Trimmed(advance.Invoice?.TypeCode, reference, reference, ".TypeCode", "BT-X-559");
            }
        }

        /// <summary>Reports a value that is written blank or read back without its outer spaces.</summary>
        private void Trimmed(string? value, string path, string target, string property, string term)
        {
            Blank(value, path + property, term);
            if (Populated(value) && value != value!.Trim())
            {
                Normalize(path + property, term, target + property, "Reading trims the value.");
            }
        }
    }
}
