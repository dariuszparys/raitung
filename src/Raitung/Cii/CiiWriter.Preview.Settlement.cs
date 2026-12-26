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

                    Blank(tax.TypeCode, field + ".TypeCode", "BT-X-294");
                    Blank(tax.ExemptionReason, field + ".ExemptionReason", "BT-X-295");
                    Blank(tax.CategoryCode, field + ".CategoryCode", "BT-X-296");
                    Blank(tax.ExemptionReasonCode, field + ".ExemptionReasonCode", "BT-X-297");
                }

                Blank(advance.Invoice?.Number, path + ".Invoice.Number", "BT-X-558");
                Blank(advance.Invoice?.TypeCode, path + ".Invoice.TypeCode", "BT-X-559");
            }
        }
    }
}
