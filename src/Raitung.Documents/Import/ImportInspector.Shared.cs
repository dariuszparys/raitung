using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private void Repeated<T>(IEnumerable<XElement> elements, ValueList<T> items, string path, string group, Action<XElement, T, string> inspect)
    {
        var sources = elements.ToArray();
        if (sources.Length != items.Count)
        {
            // No safe positional correspondence. Leave the section unassessed.
            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var occurrence = At(path, i);
            Group(sources[i], new(occurrence, group));
            inspect(sources[i], items[i], occurrence);
        }
    }

    private void Address(XElement? element, PostalAddress? address, string path, int first, string third)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        string Term(int offset) => FormattableString.Invariant($"BT-{first + offset}");

        Value(element, cii ? s_ram + "LineOne" : s_cbc + "StreetName", address?.Line1, path + ".Line1", Term(0));
        Value(element, cii ? s_ram + "LineTwo" : s_cbc + "AdditionalStreetName", address?.Line2, path + ".Line2", Term(1));
        if (cii)
        {
            Value(element, s_ram + "LineThree", address?.Line3, path + ".Line3", third);
        }
        else
        {
            var lines = element?.Elements(s_cac + "AddressLine") ?? [];
            foreach (var line in lines)
            {
                Group(line);
            }

            Values(lines.Elements(s_cbc + "Line"), address?.Line3, new(path + ".Line3", third), first: true);
        }

        Value(element, cii ? s_ram + "CityName" : s_cbc + "CityName", address?.City, path + ".City", Term(2));
        Value(element, cii ? s_ram + "PostcodeCode" : s_cbc + "PostalZone", address?.PostCode, path + ".PostCode", Term(3));
        Value(element, cii ? s_ram + "CountrySubDivisionName" : s_cbc + "CountrySubentity", address?.CountrySubdivision, path + ".CountrySubdivision", Term(4));
        Value(cii ? element : One(element, s_cac + "Country"), cii ? s_ram + "CountryID" : s_cbc + "IdentificationCode",
            address?.CountryCode, path + ".CountryCode", Term(5));
    }

    private void Totals(XElement? element)
    {
        var t = invoice.Totals;
        var cii = syntax == InvoiceXmlSyntax.Cii;
        void Amount(string ciiName, string ublName, decimal? amount, string property, string term) =>
            Value(element, cii ? s_ram + ciiName : s_cbc + ublName, amount, "Totals." + property, term);

        Amount("LineTotalAmount", "LineExtensionAmount", t.LineNetTotal, "LineNetTotal", "BT-106");
        Amount("AllowanceTotalAmount", "AllowanceTotalAmount", t.AllowanceTotal, "AllowanceTotal", "BT-107");
        Amount("ChargeTotalAmount", "ChargeTotalAmount", t.ChargeTotal, "ChargeTotal", "BT-108");
        Amount("TaxBasisTotalAmount", "TaxExclusiveAmount", t.TaxExclusiveTotal, "TaxExclusiveTotal", "BT-109");
        Amount("GrandTotalAmount", "TaxInclusiveAmount", t.TaxInclusiveTotal, "TaxInclusiveTotal", "BT-112");
        Amount("TotalPrepaidAmount", "PrepaidAmount", t.PrepaidAmount, "PrepaidAmount", "BT-113");
        Amount("RoundingAmount", "PayableRoundingAmount", t.RoundingAmount, "RoundingAmount", "BT-114");
        Amount("DuePayableAmount", "PayableAmount", t.AmountDue, "AmountDue", "BT-115");
    }

    private void TaxAmounts(IEnumerable<XElement> amounts)
    {
        Values(amounts.Where(x => x.Attribute("currencyID") is null || x.Attribute("currencyID")?.Value == invoice.CurrencyCode),
            invoice.Totals.VatTotal, new("Totals.VatTotal", "BT-110"), first: true);
        if (invoice.VatAccountingCurrencyCode is { } currency && currency != invoice.CurrencyCode)
        {
            Values(amounts.Where(x => x.Attribute("currencyID")?.Value == currency),
                invoice.Totals.VatTotalInAccountingCurrency, new("Totals.VatTotalInAccountingCurrency", "BT-111"), first: true);
        }
    }

    private void Breakdown(XElement element, VatBreakdown vat, string path)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        Value(element, cii ? s_ram + "BasisAmount" : s_cbc + "TaxableAmount", vat.TaxableAmount, path + ".TaxableAmount", "BT-116");
        Value(element, cii ? s_ram + "CalculatedAmount" : s_cbc + "TaxAmount", vat.TaxAmount, path + ".TaxAmount", "BT-117");
        var category = cii ? element : One(element, s_cac + "TaxCategory");
        Tax(category, vat.CategoryCode, vat.Rate, path, line: false);
        Value(category, cii ? s_ram + "ExemptionReason" : s_cbc + "TaxExemptionReason", vat.ExemptionReason, path + ".ExemptionReason", "BT-120", first: !cii);
        Value(category, cii ? s_ram + "ExemptionReasonCode" : s_cbc + "TaxExemptionReasonCode", vat.ExemptionReasonCode, path + ".ExemptionReasonCode", "BT-121");
        if (cii)
        {
            Value(element, s_ram + "GrandTotalAmount", vat.TaxableAmountIncludingVat, path + ".TaxableAmountIncludingVat", "BT-X-629");
            Omitted(element, s_ram + "LineTotalBasisAmount");
            Omitted(element, s_ram + "AllowanceChargeBasisAmount");
        }
    }

    private void Tax(XElement? category, string? code, decimal? rate, string path, bool line)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        Value(category, cii ? s_ram + "CategoryCode" : s_cbc + "ID", code, path + (line ? ".VatCategoryCode" : ".CategoryCode"), line ? "BT-151" : "BT-118");
        Value(category, cii ? s_ram + "RateApplicablePercent" : s_cbc + "Percent", rate, path + (line ? ".VatRate" : ".Rate"), line ? "BT-152" : "BT-119");
        var scheme = cii ? category : One(category, s_cac + "TaxScheme");
        Value(scheme, cii ? s_ram + "TypeCode" : s_cbc + "ID", "VAT", path, line ? "BG-30" : "BG-23");
    }

    private void PeriodFields(XElement? element, Period? period, string? line = null)
    {
        var path = line is null ? "InvoicingPeriod" : line + ".Period";
        if (syntax == InvoiceXmlSyntax.Cii)
        {
            Value(One(element, s_ram + "StartDateTime"), s_udt + "DateTimeString", period?.Start, path + ".Start", line is null ? "BT-73" : "BT-134");
            Value(One(element, s_ram + "EndDateTime"), s_udt + "DateTimeString", period?.End, path + ".End", line is null ? "BT-74" : "BT-135");
        }
        else
        {
            Value(element, s_cbc + "StartDate", period?.Start, path + ".Start", line is null ? "BT-73" : "BT-134");
            Value(element, s_cbc + "EndDate", period?.End, path + ".End", line is null ? "BT-74" : "BT-135");
        }
    }

    private void ItemFields(XElement? element, Item item, string path)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        Value(cii ? element : One(element, s_cac + "SellersItemIdentification"), cii ? s_ram + "SellerAssignedID" : s_cbc + "ID",
            item.SellerIdentifier, path + ".SellerIdentifier", "BT-155");
        Value(cii ? element : One(element, s_cac + "BuyersItemIdentification"), cii ? s_ram + "BuyerAssignedID" : s_cbc + "ID",
            item.BuyerIdentifier, path + ".BuyerIdentifier", "BT-156");
        IdentifierValue(cii ? element : One(element, s_cac + "StandardItemIdentification"), cii ? s_ram + "GlobalID" : s_cbc + "ID",
            item.StandardIdentifier, path + ".StandardIdentifier", "BT-157");
        Value(One(element, cii ? s_ram + "OriginTradeCountry" : s_cac + "OriginCountry"), cii ? s_ram + "ID" : s_cbc + "IdentificationCode",
            item.OriginCountryCode, path + ".OriginCountryCode", "BT-159");
        Repeated(element?.Elements(cii ? s_ram + "ApplicableProductCharacteristic" : s_cac + "AdditionalItemProperty") ?? [],
            item.Properties, path + ".Properties", "BG-32", (source, property, prefix) =>
            {
                Value(source, cii ? s_ram + "Description" : s_cbc + "Name", property.Name, prefix + ".Name", "BT-160");
                Value(source, cii ? s_ram + "Value" : s_cbc + "Value", property.Value, prefix + ".Value", "BT-161");
                if (cii)
                {
                    var code = Value(source, s_ram + "TypeCode", property.TypeCode, prefix + ".TypeCode", "BT-X-11");
                    Attribute(code, "listID", property.TypeCodeListId, new(prefix + ".TypeCodeListId", "BT-X-11-1"));
                    Attribute(code, "listVersionID", null, new(prefix + ".TypeCode", "BT-X-11"));
                    var measure = Value(source, s_ram + "ValueMeasure", property.Measure, prefix + ".Measure", "BT-X-12");
                    Attribute(measure, "unitCode", property.MeasureUnitCode, new(prefix + ".MeasureUnitCode", "BT-X-12-0"));
                }
            });
        Repeated(element?.Elements(cii ? s_ram + "DesignatedProductClassification" : s_cac + "CommodityClassification") ?? [],
            item.Classifications, path + ".Classifications", "BT-158", (source, classification, prefix) =>
            {
                var code = Value(source, cii ? s_ram + "ClassCode" : s_cbc + "ItemClassificationCode", classification.Code, prefix + ".Code", "BT-158");
                Attribute(code, "listID", classification.ListId, new(prefix + ".ListId", "BT-158-1"));
                Attribute(code, "listVersionID", classification.ListVersionId, new(prefix + ".ListVersionId", "BT-158-2"));
                if (cii)
                {
                    Omitted(source, s_ram + "ClassName");
                }
            });
    }

    private void PartyIdentifiers(IEnumerable<XElement> sources, Party party, string path, string term)
    {
        Repeated(sources, party.Identifiers, path + ".Identifiers", term, (element, id, prefix) =>
        {
            var source = Values([element], id.Value, new(prefix + ".Value", term));
            Attribute(source, "schemeID", id.SchemeId, new(prefix + ".SchemeId", term));
        });
    }

    private void Adjustments(XElement? parent, InvoiceLineBase? line = null, string? linePath = null)
    {
        var cii = syntax == InvoiceXmlSyntax.Cii;
        var entries = parent?.Elements(cii ? s_ram + "SpecifiedTradeAllowanceCharge" : s_cac + "AllowanceCharge") ?? [];
        var charges = 0;
        var allowances = 0;
        foreach (var entry in entries)
        {
            var indicator = cii ? Indicator(entry) : entry.Elements(s_cbc + "ChargeIndicator").LastOrDefault();
            if (indicator?.Value.Trim() is not ("true" or "1" or "false" or "0"))
            {
                return;
            }

            var charge = indicator.Value.Trim() is "true" or "1";
            var index = charge ? charges++ : allowances++;
            var property = charge ? "Charges" : "Allowances";
            var path = At(linePath is null ? property : linePath + "." + property, index);
            var field = new InvoiceField(path, line is null ? (charge ? "BG-21" : "BG-20") : (charge ? "BG-28" : "BG-27"));
            var documents = charge ? invoice.Charges : invoice.Allowances;
            var lines = charge ? line?.Charges : line?.Allowances;
            var documentItem = line is null && index < documents.Count ? documents[index] : null;
            var lineItem = lines is not null && index < lines.Count ? lines[index] : null;
            if (documentItem is null && lineItem is null)
            {
                return;
            }

            Group(entry, field);
            if (cii)
            {
                Group(indicator.Parent!);
            }

            _assessed[indicator] = new(field);
            var first = line is null ? (charge ? 99 : 92) : (charge ? 141 : 136);
            XElement? Check(string ram, string cbc, object? value, string name, int offset)
            {
                return Value(entry, cii ? s_ram + ram : s_cbc + cbc, value, path + "." + name,
                    FormattableString.Invariant($"BT-{first + offset}"), first: !cii && name == "Reason");
            }

            Check("ActualAmount", "Amount", lineItem?.Amount ?? documentItem?.Amount, "Amount", 0);
            Check("BasisAmount", "BaseAmount", lineItem?.BaseAmount ?? documentItem?.BaseAmount, "BaseAmount", 1);
            Check("CalculationPercent", "MultiplierFactorNumeric", lineItem?.Percentage ?? documentItem?.Percentage, "Percentage", 2);
            Check("Reason", "AllowanceChargeReason", lineItem?.Reason ?? documentItem?.Reason, "Reason", line is null ? 5 : 3);
            if (lineItem?.NonVatTaxCode is null && documentItem?.NonVatTaxCode is null)
            {
                var code = Check("ReasonCode", "AllowanceChargeReasonCode", lineItem?.ReasonCode ?? documentItem?.ReasonCode, "ReasonCode", line is null ? 6 : 4);
                if (cii)
                {
                    ReasonCodeList(code, charge, null);
                }
            }
            else if (cii)
            {
                NonVatTax(entry, (lineItem?.NonVatTaxCode ?? documentItem?.NonVatTaxCode)!, new(path + ".NonVatTaxCode", line is null ? "BT-177" : "BT-193"));
            }

            if (cii)
            {
                LostParts(entry, s_adjustmentParts, field);
            }

            if (cii && lineItem is not null)
            {
                IncludedTax(entry, "CategoryTradeTax", lineItem.AmountIncludingVat, new(path + ".AmountIncludingVat", charge ? "BT-X-626" : "BT-X-625"));
            }

            if (documentItem is not null)
            {
                var codeTerm = charge ? "BT-102" : "BT-95";
                var rateTerm = charge ? "BT-103" : "BT-96";
                if (cii)
                {
                    var tax = One(entry, s_ram + "CategoryTradeTax");
                    Value(tax, s_ram + "CategoryCode", documentItem.VatCategoryCode, path + ".VatCategoryCode", codeTerm);
                    Value(tax, s_ram + "RateApplicablePercent", documentItem.VatRate, path + ".VatRate", rateTerm);
                    VatType(tax, path, field.Term);
                    if (Extended)
                    {
                        Value(tax, s_ram + "ExemptionReason", documentItem.VatExemptionReason, path + ".VatExemptionReason", charge ? "BT-175" : "BT-173");
                        Value(tax, s_ram + "ExemptionReasonCode", documentItem.VatExemptionReasonCode, path + ".VatExemptionReasonCode", charge ? "BT-176" : "BT-174");
                        Value(tax, s_ram + "GrandTotalAmount", documentItem.AmountIncludingVat, path + ".AmountIncludingVat", charge ? "BT-X-628" : "BT-X-627");
                    }

                    // Other profiles have no terms for the exemption and the amount including VAT, and the reader drops them.
                    LostParts(tax, s_allTaxParts, field);
                }
                else
                {
                    UblCategories(entry.Elements(s_cac + "TaxCategory"), documentItem.VatCategoryCode, documentItem.VatRate, field, codeTerm, rateTerm);
                }
            }
        }
    }
}
