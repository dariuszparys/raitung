using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly string[] s_advanceDocumentParts = ["URIID", "LineID", "Name", "AttachmentBinaryObject", "ReferenceTypeCode"];

    // The reader takes the advances of EXTENDED that have an amount. The paid amount (BT-113) is a separate value.
    private void AdvancePayments(XElement? settlement)
    {
        if (!Extended)
        {
            Omitted(settlement, s_ram + "SpecifiedAdvancePayment");
            return;
        }

        var readable = (settlement?.Elements(s_ram + "SpecifiedAdvancePayment") ?? [])
            .ToLookup(e => e.Elements(s_ram + "PaidAmount").LastOrDefault() is { HasElements: false } paid && ExactDecimal.TryParse(paid.Value, out _));
        foreach (var element in readable[false])
        {
            _assessed[element] = new(new("AdvancePayments", "BG-X-45"), ImportEffect.Omitted);
        }

        Repeated(readable[true], invoice.AdvancePayments, "AdvancePayments", "BG-X-45", (element, advance, path) =>
        {
            Value(element, s_ram + "PaidAmount", advance.Amount, path + ".Amount", "BT-X-291");
            FormattedDate(element, "FormattedReceivedDateTime", advance.ReceivedDate, path + ".ReceivedDate", "BT-X-292");
            Repeated(element.Elements(s_ram + "IncludedTradeTax"), advance.Taxes, path + ".Taxes", "BG-X-46", (source, tax, prefix) =>
            {
                Value(source, s_ram + "CalculatedAmount", tax.TaxAmount, prefix + ".TaxAmount", "BT-X-293");
                Value(source, s_ram + "TypeCode", tax.TypeCode, prefix + ".TypeCode", "BT-X-294");
                Value(source, s_ram + "ExemptionReason", tax.ExemptionReason, prefix + ".ExemptionReason", "BT-X-295");
                Value(source, s_ram + "CategoryCode", tax.CategoryCode, prefix + ".CategoryCode", "BT-X-296");
                Value(source, s_ram + "ExemptionReasonCode", tax.ExemptionReasonCode, prefix + ".ExemptionReasonCode", "BT-X-297");
                Value(source, s_ram + "RateApplicablePercent", tax.Rate, prefix + ".Rate", "BT-X-298");
                LostParts(source, s_allTaxParts, new(prefix, "BG-X-46"));
            });
            var document = One(element, s_ram + "InvoiceSpecifiedReferencedDocument", new(path + ".Invoice", null));
            Value(document, s_ram + "IssuerAssignedID", advance.Invoice?.Number, path + ".Invoice.Number", "BT-X-558");
            Value(document, s_ram + "TypeCode", advance.Invoice?.TypeCode, path + ".Invoice.TypeCode", "BT-X-559");
            FormattedDate(document, "FormattedIssueDateTime", advance.Invoice?.IssueDate, path + ".Invoice.IssueDate", "BT-X-560");
            LostParts(document, s_advanceDocumentParts, new(path + ".Invoice", null));
        });
    }

    // The reader takes the record in EXTENDED only. Any other profile loses it.
    private void Exchange(XElement? settlement)
    {
        const string name = "TaxApplicableTradeCurrencyExchange";
        if (invoice.CurrencyExchange is not { } exchange)
        {
            LostParts(settlement, [name], null);
            return;
        }

        const string path = "CurrencyExchange";
        var group = new InvoiceField(path, "BG-X-41");
        var element = One(settlement, s_ram + name, group);
        Value(element, s_ram + "SourceCurrencyCode", exchange.SourceCurrencyCode, path + ".SourceCurrencyCode", "BT-X-258");
        Value(element, s_ram + "TargetCurrencyCode", exchange.TargetCurrencyCode, path + ".TargetCurrencyCode", "BT-X-259");
        Value(element, s_ram + "ConversionRate", exchange.Rate, path + ".Rate", "BT-X-260");
        Value(One(element, s_ram + "ConversionRateDateTime", new(path + ".Date", "BT-X-261")), s_udt + "DateTimeString", exchange.Date, path + ".Date", "BT-X-261");
        LostParts(element, s_exchangeParts, group);
    }

    private void FormattedDate(XElement? parent, string name, DateOnly? date, string path, string term) =>
        Value(One(parent, s_ram + name, new(path, term)), s_qdt + "DateTimeString", date, path, term);
}
