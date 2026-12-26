using System.Xml.Linq;
using Raitung.CodeLists;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    // The reader skips these in every allowance, charge and price adjustment.
    private static readonly string[] s_adjustmentParts = ["SequenceNumeric", "BasisQuantity"];

    private static readonly string[] s_discountParts = [.. s_adjustmentParts, "CalculationPercent", "BasisAmount", "ReasonCode", "Reason", "CategoryTradeTax"];

    private bool Extended => InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier);

    // A price without a type is the applied one, a typed price a variation. Outside EXTENDED a single typed price is
    // read as the applied price, and its type is lost.
    private void CiiPrices(XElement? agreement, PriceDetails price, string linePath)
    {
        var path = linePath + ".Price";
        var group = new InvoiceField(path, "BG-29");
        var (gross, grossVariations) = Split("GrossPriceProductTradePrice");
        var (net, netVariations) = Split("NetPriceProductTradePrice");
        if (gross is not null)
        {
            Group(gross, group);
            Value(gross, s_ram + "ChargeAmount", price.GrossPrice, path + ".GrossPrice", "BT-148");
            Basis(gross, price.BaseQuantity, price.BaseQuantityUnitCode, path, "BT-149", "BT-150");
            Discarded([.. gross.Elements(s_ram + "TypeCode")], null, group);
            if (price.Adjustments.Count > 0)
            {
                PriceAdjustments(gross, price.Adjustments, path);
            }
            else
            {
                PriceDiscount(gross, price.PriceDiscount, new(path + ".PriceDiscount", "BT-147"));
            }

            IncludedTax(gross, "IncludedTradeTax", price.GrossPriceIncludingVat, new(path + ".GrossPriceIncludingVat", "BT-X-621"));
        }

        if (net is not null)
        {
            Group(net, group);
            Value(net, s_ram + "ChargeAmount", price.NetPrice, path + ".NetPrice", "BT-146");
            Basis(net, price.BaseQuantity, price.BaseQuantityUnitCode, path, "BT-149", "BT-150");
            Discarded([.. net.Elements(s_ram + "TypeCode")], null, group);
            NetPriceVat(net, price.NetPriceVat, path + ".NetPriceVat");
        }

        Repeated(grossVariations, price.GrossPriceVariations, path + ".GrossPriceVariations", "BT-148-00", (element, variation, prefix) =>
        {
            Value(element, s_ram + "TypeCode", variation.TypeCode, prefix + ".TypeCode", "BT-X-617");
            Value(element, s_ram + "ChargeAmount", variation.Amount, prefix + ".Amount", "BT-148");
            Basis(element, variation.BaseQuantity, variation.BaseQuantityUnitCode, prefix, "BT-149-1", "BT-150-1");
            PriceAdjustments(element, variation.Adjustments, prefix);
            IncludedTax(element, "IncludedTradeTax", variation.PriceIncludingVat, new(prefix + ".PriceIncludingVat", "BT-X-621"));
        });
        Repeated(netVariations, price.NetPriceVariations, path + ".NetPriceVariations", "BT-146-00", (element, variation, prefix) =>
        {
            Value(element, s_ram + "TypeCode", variation.TypeCode, prefix + ".TypeCode", "BT-X-618");
            Value(element, s_ram + "ChargeAmount", variation.Amount, prefix + ".Amount", "BT-146");
            Basis(element, variation.BaseQuantity, variation.BaseQuantityUnitCode, prefix, "BT-149", "BT-150");
            NetPriceVat(element, variation.Vat, prefix + ".Vat");
        });
        if (!Extended)
        {
            LostParts(agreement, ["EffectiveNetProductTradePrice"], group);
        }
        else if (price.EffectiveNetPrice is { } effective)
        {
            var element = One(agreement, s_ram + "EffectiveNetProductTradePrice", new(path + ".EffectiveNetPrice", "BT-X-623-00"));
            Value(element, s_ram + "ChargeAmount", effective.Amount, path + ".EffectiveNetPrice.Amount", "BT-X-623");
            Basis(element, effective.BaseQuantity, effective.BaseQuantityUnitCode, path + ".EffectiveNetPrice", "BT-X-624", "BT-X-624-1");
        }

        (XElement? Applied, XElement[] Variations) Split(string name)
        {
            XElement[] prices = [.. agreement?.Elements(s_ram + name) ?? []];
            var typed = prices.Where(p => p.Element(s_ram + "TypeCode") is not null).ToArray();
            return !Extended && prices is [var single] ? (single, []) : (prices.Except(typed).FirstOrDefault(), typed);
        }
    }

    private void Basis(XElement? price, decimal? quantity, string? unit, string path, string term, string unitTerm)
    {
        var basis = Value(price, s_ram + "BasisQuantity", quantity, path + ".BaseQuantity", term);
        Attribute(basis, "unitCode", unit, new(path + ".BaseQuantityUnitCode", unitTerm));
    }

    // Outside EXTENDED, and for one plain discount in EXTENDED, the reader keeps the amount of the last discount alone.
    private void PriceDiscount(XElement gross, decimal? amount, InvoiceField field)
    {
        XElement[] entries = [.. gross.Elements(s_ram + "AppliedTradeAllowanceCharge")];
        var kept = entries.LastOrDefault(e => Indicator(e)?.Value.Trim() is "false" or "0");
        foreach (var entry in entries)
        {
            var indicator = Indicator(entry);
            if (indicator?.Value.Trim() is not ("true" or "1" or "false" or "0"))
            {
                return;
            }

            Group(entry, field);
            Group(indicator.Parent!);
            _assessed[indicator] = new(field);
            if (entry == kept)
            {
                Value(entry, s_ram + "ActualAmount", amount, field.Path, field.Term);
                LostParts(entry, s_discountParts, field);
                continue;
            }

            // One finding covers the known values of a dropped entry. Anything else inside it still gets its own.
            _assessed[entry] = new(field, indicator.Value.Trim() is "true" or "1" ? ImportEffect.Omitted : ImportEffect.Collapsed, Group: true);
            foreach (var part in entry.Elements().Where(e => !e.HasElements && e.Name.Namespace == s_ram
                && (e.Name.LocalName == "ActualAmount" || s_discountParts.Contains(e.Name.LocalName))))
            {
                _assessed[part] = new(field);
                CoverAttributes(part);
            }

            LostParts(entry, ["CategoryTradeTax"], field);
        }
    }

    private void PriceAdjustments(XElement gross, ValueList<PriceAdjustment> adjustments, string pricePath) =>
        Repeated(gross.Elements(s_ram + "AppliedTradeAllowanceCharge"), adjustments, pricePath + ".Adjustments", "BT-147-00", (element, item, path) =>
        {
            string Term(string discount, string charge) => item.IsCharge ? charge : discount;

            Group(element, new(path, Term("BT-147-00", "BT-X-302-00")));
            Value(One(element, s_ram + "ChargeIndicator"), s_udt + "Indicator", item.IsCharge, path + ".IsCharge", Term("BT-147-02", "BT-X-302-02"));
            Value(element, s_ram + "ActualAmount", item.Amount, path + ".Amount", Term("BT-147", "BT-X-302"));
            Value(element, s_ram + "CalculationPercent", item.Percentage, path + ".Percentage", Term("BT-X-34", "BT-X-300"));
            Value(element, s_ram + "BasisAmount", item.BaseAmount, path + ".BaseAmount", Term("BT-X-35", "BT-X-301"));
            Value(element, s_ram + "Reason", item.Reason, path + ".Reason", Term("BT-X-36", "BT-X-303"));
            if (item.NonVatTaxCode is null)
            {
                var code = Value(element, s_ram + "ReasonCode", item.ReasonCode, path + ".ReasonCode", Term("BT-X-313", "BT-X-314"));
                ReasonCodeList(code, item.IsCharge, new(path + ".ReasonCode", Term("BT-X-313", "BT-X-314")));
            }
            else
            {
                NonVatTax(element, item.NonVatTaxCode, new(path + ".NonVatTaxCode", "BT-X-616"));
            }

            IncludedTax(element, "CategoryTradeTax", item.AmountIncludingVat, new(path + ".AmountIncludingVat", Term("BT-X-620", "BT-X-622")));
            LostParts(element, s_adjustmentParts, new(path, Term("BT-147-00", "BT-X-302-00")));
        });

    // The model has no list for a reason code, because its term implies one: 5189 for allowances, 7161 for charges.
    // The schemas fix or default the attribute to their own name for these lists. Losing any other list is a loss.
    // Outside EXTENDED that includes 5153, the mark of a non-VAT tax. An empty code loses no list.
    private void ReasonCodeList(XElement? code, bool charge, InvoiceField? field)
    {
        var list = code?.Attribute("listID")?.Value;
        var lossless = string.IsNullOrWhiteSpace(code?.Value) || list?.Trim() is "4465_AllowanceChargeReasonCode"
            || list?.Trim() == (charge ? "7161" : "5189");
        Attribute(code, "listID", lossless ? list : null, field);
        if (lossless && list is not null)
        {
            StandardAgency(code, field);
        }
    }

    // The type of a tax is always VAT, a code of list 5153.
    private void VatType(XElement? tax, string path, string? term)
    {
        var type = Value(tax, s_ram + "TypeCode", "VAT", path, term);
        if (type?.Attribute("listID") is { } list && list.Value.Trim() == "5153")
        {
            _assessed[list] = new(new(path, term));
            StandardAgency(type, new(path, term));
        }
    }

    // Agency 6 is UN/CEFACT, which publishes the code lists that the model implies.
    private void StandardAgency(XElement? code, InvoiceField? field)
    {
        if (code?.Attribute("listAgencyID") is { } agency && agency.Value.Trim() == "6")
        {
            _assessed[agency] = new(field);
        }
    }

    // The list of the code is what tells the reader that this is a tax and not a reason.
    private void NonVatTax(XElement entry, string code, InvoiceField field)
    {
        var source = Value(entry, s_ram + "ReasonCode", code, field.Path, field.Term);
        if (source?.Attribute("listID") is { } list)
        {
            _assessed[list] = new(field);
            StandardAgency(source, field);
        }
    }

    // A tax group that only states the amount including VAT. The reader drops it outside EXTENDED.
    private void IncludedTax(XElement parent, string name, decimal? amount, InvoiceField field)
    {
        if (Extended)
        {
            var tax = One(parent, s_ram + name, field);
            VatType(tax, field.Path, field.Term);
            Value(tax, s_ram + "GrandTotalAmount", amount, field.Path, field.Term);
            LostParts(tax, s_taxParts, field);
        }
        else
        {
            LostParts(parent, [name], null);
        }
    }

    private void NetPriceVat(XElement price, PriceVat? vat, string path)
    {
        if (Extended)
        {
            var group = new InvoiceField(path, "BG-X-4");
            var tax = One(price, s_ram + "IncludedTradeTax", group);
            VatType(tax, path, "BT-X-38");
            Value(tax, s_ram + "CalculatedAmount", vat?.TaxAmount, path + ".TaxAmount", "BT-X-37");
            Value(tax, s_ram + "ExemptionReason", vat?.ExemptionReason, path + ".ExemptionReason", "BT-X-39");
            Value(tax, s_ram + "CategoryCode", vat?.CategoryCode, path + ".CategoryCode", "BT-X-40");
            Value(tax, s_ram + "ExemptionReasonCode", vat?.ExemptionReasonCode, path + ".ExemptionReasonCode", "BT-X-41");
            Value(tax, s_ram + "RateApplicablePercent", vat?.Rate, path + ".Rate", "BT-X-42");
            Value(tax, s_ram + "GrandTotalAmount", vat?.PriceIncludingVat, path + ".PriceIncludingVat", "BT-X-619");
            LostParts(tax, s_taxParts, group);
        }
        else
        {
            LostParts(price, ["IncludedTradeTax"], null);
        }
    }

    // Only EXTENDED reads logistics charges. Any other profile has no field for what is lost.
    private void LogisticsCharges(XElement? settlement)
    {
        if (!Extended)
        {
            LostParts(settlement, ["SpecifiedLogisticsServiceCharge"], null);
            return;
        }

        Repeated(settlement?.Elements(s_ram + "SpecifiedLogisticsServiceCharge") ?? [], invoice.LogisticsServiceCharges, "LogisticsServiceCharges", "BG-X-42",
            (element, charge, path) =>
            {
                Value(element, s_ram + "Description", charge.Description, path + ".Description", "BT-X-271");
                Value(element, s_ram + "AppliedAmount", charge.Amount, path + ".Amount", "BT-X-272");
                Repeated(element.Elements(s_ram + "AppliedTradeTax"), charge.Taxes, path + ".Taxes", "BT-X-273-00", (tax, vat, prefix) =>
                {
                    VatType(tax, prefix, "BT-X-273-0");
                    Value(tax, s_ram + "CategoryCode", vat.CategoryCode, prefix + ".CategoryCode", "BT-X-273");
                    Value(tax, s_ram + "RateApplicablePercent", vat.Rate, prefix + ".Rate", "BT-X-274");
                    Value(tax, s_ram + "ExemptionReason", vat.ExemptionReason, prefix + ".ExemptionReason", "BT-X-591");
                    Value(tax, s_ram + "ExemptionReasonCode", vat.ExemptionReasonCode, prefix + ".ExemptionReasonCode", "BT-X-592");
                    Value(tax, s_ram + "GrandTotalAmount", vat.AmountIncludingVat, prefix + ".AmountIncludingVat", "BT-X-630");
                    LostParts(tax, s_taxParts, new(prefix, "BT-X-273-00"));
                });
            });
    }

    private static XElement? Indicator(XElement entry) => entry.Elements(s_ram + "ChargeIndicator").Elements(s_udt + "Indicator").LastOrDefault();
}
