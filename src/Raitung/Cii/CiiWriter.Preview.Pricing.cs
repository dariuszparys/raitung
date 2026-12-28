using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private void Extended(object? value, string path, string term, bool requires110 = false)
        {
            if (value is null || (_profile == InvoiceProfiles.Extended && (!requires110 || release == FacturXRelease.V110)))
            {
                return;
            }

            var reason = requires110 ? "The writer requires Factur-X 1.10 EXTENDED." : "The writer requires the EXTENDED profile.";
            Reject(path, term, reason);
            // The broad D16B schema and an unknown profile cannot establish this restriction.
            if (_profile is not null && _profile != InvoiceProfiles.XRechnung && requires110)
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, term), "This field requires the Factur-X 1.10 EXTENDED binding."));
            }
        }

        private void Line(InvoiceLine line, string path)
        {
            for (var i = 0; i < line.SubLines.Count; i++)
            {
                Reject(At(path + ".SubLines", i), "BG-DEX-01", "XRechnung sub invoice lines require UBL Invoice.");
            }

            Blank(line.ObjectIdentifier?.Value, path + ".ObjectIdentifier", "BT-128");
            Objects(line, path);
            Blank(line.Item.Description, path + ".Item.Description", "BT-154");
            Blank(line.Item.SellerIdentifier, path + ".Item.SellerIdentifier", "BT-155");
            Blank(line.Item.BuyerIdentifier, path + ".Item.BuyerIdentifier", "BT-156");
            ItemParts(line.Item, path + ".Item");
            Extended(line.ParentLineId, path + ".ParentLineId", "BT-X-304");
            Extended(line.SubtypeCode, path + ".SubtypeCode", "BT-X-8");
            Extended(line.AmountIncludingVat, path + ".AmountIncludingVat", "BT-X-330");
            if (LineOmissions.Permitted(line.SubtypeCode))
            {
                Blank(line.VatCategoryCode, path + ".VatCategoryCode", "BT-151");
            }

            foreach (var problem in LineOmissions.Problems(line))
            {
                Invalid($"{path}.{problem.Path}", problem.Term, problem.Reason);
            }

            LineExemption(line.VatExemptionReason, path + ".VatExemptionReason", "BT-X-96");
            LineExemption(line.VatExemptionReasonCode, path + ".VatExemptionReasonCode", "BT-X-97");
            LineAdjustments(line.Allowances, path + ".Allowances", charge: false);
            LineAdjustments(line.Charges, path + ".Charges", charge: true);
            Price(line.Price, path + ".Price", line.Price.NetPrice is null ? 3 : 2);
        }

        private void LineExemption(string? value, string path, string term)
        {
            if (value is not null && !CiiFormat.CarriesLineExemption(invoice.SpecificationIdentifier))
            {
                Reject(path, term, "The writer requires the EXTENDED profile or XRechnung 3.0.");
            }
        }

        private void Price(PriceDetails price, string path, int netVariations)
        {
            Basis(price.BaseQuantity, price.BaseQuantityUnitCode, path, "BT-150");
            if (price.GrossPrice is null)
            {
                const string reason = "The CII writer needs the applied gross price (BT-148) to carry this value.";
                if (price.PriceDiscount is not null)
                {
                    Reject(path + ".PriceDiscount", "BT-147", reason);
                }

                for (var i = 0; i < price.Adjustments.Count; i++)
                {
                    Reject(At(path + ".Adjustments", i) + ".Amount", price.Adjustments[i].IsCharge ? "BT-X-302" : "BT-147", reason);
                }

                if (price.GrossPriceIncludingVat is not null)
                {
                    Reject(path + ".GrossPriceIncludingVat", "BT-X-621", reason);
                }
            }
            else
            {
                if (price.PriceDiscount is not null && price.Adjustments.Count != 0)
                {
                    Invalid(path + ".PriceDiscount", "BT-147", "Supply the single price discount or the list of adjustments.");
                }

                PriceAdjustments(price.Adjustments, path + ".Adjustments");
                Extended(price.GrossPriceIncludingVat, path + ".GrossPriceIncludingVat", "BT-X-621", requires110: true);
                if (_profile == InvoiceProfiles.Extended && price.PriceDiscount is null &&
                    price.Adjustments is [{ IsCharge: false, Percentage: null, BaseAmount: null, NonVatTaxCode: null, AmountIncludingVat: null } single]
                    && string.IsNullOrWhiteSpace(single.ReasonCode) && string.IsNullOrWhiteSpace(single.Reason))
                {
                    Normalize(path + ".Adjustments[0].Amount", "BT-147", path + ".PriceDiscount",
                        "The CII reader maps one simple applied discount to the single discount field.");
                }
            }

            PriceTax(price.NetPriceVat, path + ".NetPriceVat");
            for (var i = 0; i < price.GrossPriceVariations.Count; i++)
            {
                var variation = price.GrossPriceVariations[i];
                var field = At(path + ".GrossPriceVariations", i);
                Variation(variation.TypeCode, field, "BT-X-617", i >= (price.GrossPrice.HasValue ? 2 : 3));
                Basis(variation.BaseQuantity, variation.BaseQuantityUnitCode, field, "BT-150-1");
                PriceAdjustments(variation.Adjustments, field + ".Adjustments");
                Extended(variation.PriceIncludingVat, field + ".PriceIncludingVat", "BT-X-621", requires110: true);
            }

            for (var i = 0; i < price.NetPriceVariations.Count; i++)
            {
                var variation = price.NetPriceVariations[i];
                var field = At(path + ".NetPriceVariations", i);
                Variation(variation.TypeCode, field, "BT-X-618", i >= netVariations);
                Basis(variation.BaseQuantity, variation.BaseQuantityUnitCode, field, "BT-150");
                PriceTax(variation.Vat, field + ".Vat");
            }

            if (price.EffectiveNetPrice is { } effective)
            {
                Extended(effective.Amount, path + ".EffectiveNetPrice.Amount", "BT-X-623", requires110: true);
                Basis(effective.BaseQuantity, effective.BaseQuantityUnitCode, path + ".EffectiveNetPrice", "BT-X-624-1");
            }
        }

        private void Basis(decimal? quantity, string? unit, string path, string term)
        {
            if (unit is not null && quantity is null)
            {
                Invalid(path + ".BaseQuantityUnitCode", term, "A price unit requires a base quantity.");
            }
        }

        private void Variation(string type, string path, string term, bool excess)
        {
            Extended(type, path + ".TypeCode", term, requires110: true);
            if (type is not (PriceTypeCodes.NewPrice or PriceTypeCodes.OldPrice))
            {
                Invalid(path + ".TypeCode", term, "A price variation requires an old or new price type.");
            }

            if (excess)
            {
                Invalid(path + ".TypeCode", term, "CII permits at most three prices of this kind including the applied price.");
            }
        }

        private void PriceTax(PriceVat? vat, string path)
        {
            if (vat is not null)
            {
                Extended(vat, path, "BG-X-4", vat.TaxAmount is null || string.IsNullOrWhiteSpace(vat.CategoryCode) || vat.Rate is null);
                Extended(vat.PriceIncludingVat, path + ".PriceIncludingVat", "BT-X-619", requires110: true);
            }
        }

        private void PriceAdjustments(ValueList<PriceAdjustment> items, string prefix)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var path = At(prefix, i);
                Extended(item.Amount, path + ".Amount", item.IsCharge ? "BT-X-302" : "BT-147");
                TaxCode(item.IsCharge, item.ReasonCode, item.NonVatTaxCode, path, "BT-X-616");
                Extended(item.AmountIncludingVat, path + ".AmountIncludingVat", item.IsCharge ? "BT-X-622" : "BT-X-620", requires110: true);
            }
        }

        private void TaxCode(bool charge, string? reason, string? code, string path, string term)
        {
            if (code is not null)
            {
                Extended(code, path + ".NonVatTaxCode", term);
                if (!charge || reason is not null || string.IsNullOrWhiteSpace(code))
                {
                    Invalid(path + ".NonVatTaxCode", term, "Use a nonblank non-VAT tax code on a charge without another reason code.");
                }
            }
        }

        private void LineAdjustments(ValueList<LineAllowanceCharge> items, string prefix, bool charge)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var path = At(prefix, i);
                if (items[i].Amount is null)
                {
                    Invalid(path + ".Amount", AdjustmentAmounts.LineTerm(charge), AdjustmentAmounts.MissingReason);
                }

                TaxCode(charge, items[i].ReasonCode, items[i].NonVatTaxCode, path, "BT-193");
                Extended(items[i].AmountIncludingVat, path + ".AmountIncludingVat", charge ? "BT-X-626" : "BT-X-625", requires110: true);
            }
        }

        private void Adjustments(ValueList<DocumentAllowanceCharge> items, bool charge)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var path = At(charge ? "Charges" : "Allowances", i);
                if (item.Amount is null)
                {
                    Invalid(path + ".Amount", AdjustmentAmounts.DocumentTerm(charge), AdjustmentAmounts.MissingReason);
                }

                Extended(item.AmountIncludingVat, path + ".AmountIncludingVat", charge ? "BT-X-628" : "BT-X-627", requires110: true);
                Extended(item.VatExemptionReason, path + ".VatExemptionReason", charge ? "BT-175" : "BT-173");
                Extended(item.VatExemptionReasonCode, path + ".VatExemptionReasonCode", charge ? "BT-176" : "BT-174");
                TaxCode(charge, item.ReasonCode, item.NonVatTaxCode, path, "BT-177");
                var requiresCategory = item.AmountIncludingVat is not null || item.VatExemptionReason is not null || item.VatExemptionReasonCode is not null;
                if ((requiresCategory && string.IsNullOrWhiteSpace(item.VatCategoryCode)) || (item.VatRate is not null && item.VatCategoryCode is null))
                {
                    Invalid(path + ".VatCategoryCode", charge ? "BT-102" : "BT-95", "The adjustment requires a VAT category.");
                }
            }
        }

        private void Logistics()
        {
            for (var i = 0; i < invoice.LogisticsServiceCharges.Count; i++)
            {
                var fee = invoice.LogisticsServiceCharges[i];
                var path = At("LogisticsServiceCharges", i);
                Extended(fee, path, "BG-X-42");
                if (string.IsNullOrWhiteSpace(fee.Description))
                {
                    Invalid(path + ".Description", "BT-X-271", "A logistics charge requires a description.");
                }

                if (fee.Taxes.Count == 0)
                {
                    Invalid(path + ".Taxes", "BT-X-273-00", "A logistics charge requires tax information.");
                }

                for (var j = 0; j < fee.Taxes.Count; j++)
                {
                    var tax = fee.Taxes[j];
                    var field = At(path + ".Taxes", j);
                    if (string.IsNullOrWhiteSpace(tax.CategoryCode))
                    {
                        Invalid(field + ".CategoryCode", "BT-X-273", "A logistics tax requires a VAT category.");
                    }

                    Extended(tax.AmountIncludingVat, field + ".AmountIncludingVat", "BT-X-630", requires110: true);
                }
            }
        }
    }
}
