using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Writer
    {
        private void RequireExtended(string term, bool requires110 = false)
        {
            if (requires110 && release != FacturXRelease.V110)
            {
                throw new InvalidOperationException($"{term} requires Factur-X 1.10 EXTENDED. Select FacturXRelease.V110 explicitly.");
            }

            if (profile != InvoiceProfiles.Extended)
            {
                throw new InvalidOperationException($"{term} requires the Factur-X EXTENDED profile (BT-24).");
            }
        }

        private void Prices(InvoiceLine line)
        {
            var price = line.Price;
            var omitted = line.Omits(OmittedLineValues.NetPrice);
            if (price.GrossPriceVariations.Count > (price.GrossPrice.HasValue ? 2 : 3) || price.NetPriceVariations.Count > (omitted ? 3 : 2))
            {
                throw new InvalidOperationException($"Line '{line.Id}' exceeds three gross or three net prices (BT-X-617 / BT-X-618).");
            }

            // All gross groups precede all net groups. Within each set, put the applied price first so that
            // consumers which use the first group for arithmetic also see the right price.
            if (price.GrossPrice is { } gross)
            {
                if (price.PriceDiscount is not null && price.Adjustments.Count != 0)
                {
                    throw new InvalidOperationException($"Line '{line.Id}' supplies both PriceDiscount and Adjustments (BT-147).");
                }

                GrossPrice(null, gross, price.BaseQuantity, price.BaseQuantityUnitCode, price.PriceDiscount, price.Adjustments, price.GrossPriceIncludingVat);
            }
            else if (price.PriceDiscount is not null || price.Adjustments.Count != 0 || price.GrossPriceIncludingVat is not null)
            {
                throw new InvalidOperationException(
                    $"Line '{line.Id}' needs an applied gross price (BT-148) for BT-147, BT-X-302 or BT-X-621.");
            }

            foreach (var variation in price.GrossPriceVariations)
            {
                var type = PriceType(variation.TypeCode, "BT-X-617");
                GrossPrice(type, variation.Amount, variation.BaseQuantity, variation.BaseQuantityUnitCode,
                    null, variation.Adjustments, variation.PriceIncludingVat);
            }

            if (!omitted)
            {
                NetPrice(null, price.NetPrice, price.BaseQuantity, price.BaseQuantityUnitCode, price.NetPriceVat);
            }

            foreach (var variation in price.NetPriceVariations)
            {
                var type = PriceType(variation.TypeCode, "BT-X-618");
                NetPrice(type, variation.Amount, variation.BaseQuantity, variation.BaseQuantityUnitCode, variation.Vat);
            }

            if (price.EffectiveNetPrice is { } effective)
            {
                RequireExtended("BT-X-623", requires110: true);
                Start("EffectiveNetProductTradePrice");
                Amount("ChargeAmount", effective.Amount);
                PriceBasis(effective.BaseQuantity, effective.BaseQuantityUnitCode, "BT-X-624");
                End();
            }
        }

        private string PriceType(string code, string term)
        {
            CheckCharacters(code, term);
            RequireExtended(term, requires110: true);
            return code is PriceTypeCodes.NewPrice or PriceTypeCodes.OldPrice
                ? code
                : throw new InvalidOperationException($"{term} must be AAK (new price) or AAL (old price).");
        }

        private void GrossPrice(string? type, decimal amount, decimal? basis, string? unit, decimal? discount,
            ValueList<PriceAdjustment> adjustments, decimal? includingVat)
        {
            Start("GrossPriceProductTradePrice");
            if (type is not null)
            {
                Text("TypeCode", type);
            }

            Amount("ChargeAmount", amount);
            PriceBasis(basis, unit, "BT-149-1 / BT-150-1");
            if (discount is not null)
            {
                Start("AppliedTradeAllowanceCharge");
                Indicator("ChargeIndicator", false);
                Amount("ActualAmount", discount);
                End();
            }

            foreach (var item in adjustments)
            {
                RequireExtended("BT-147-00 / BT-X-302-00");
                Start("AppliedTradeAllowanceCharge");
                Indicator("ChargeIndicator", item.IsCharge);
                Decimal("CalculationPercent", item.Percentage);
                Amount("BasisAmount", item.BaseAmount);
                Amount("ActualAmount", item.Amount);
                AdjustmentCode(item.ReasonCode, item.NonVatTaxCode, item.IsCharge, "BT-X-616");
                Text("Reason", item.Reason);
                InclusiveTax("CategoryTradeTax", item.AmountIncludingVat, item.IsCharge ? "BT-X-622" : "BT-X-620");
                End();
            }

            InclusiveTax("IncludedTradeTax", includingVat, "BT-X-621");
            End();
        }

        private void NetPrice(string? type, decimal amount, decimal? basis, string? unit, PriceVat? vat)
        {
            Start("NetPriceProductTradePrice");
            if (type is not null)
            {
                Text("TypeCode", type);
            }

            Amount("ChargeAmount", amount);
            PriceBasis(basis, unit, "BT-149 / BT-150");
            if (vat is not null)
            {
                RequireExtended("BG-X-4", requires110: vat.TaxAmount is null || string.IsNullOrWhiteSpace(vat.CategoryCode) || vat.Rate is null);
                Start("IncludedTradeTax");
                Amount("CalculatedAmount", vat.TaxAmount);
                Text("TypeCode", "VAT");
                Text("ExemptionReason", vat.ExemptionReason);
                Text("CategoryCode", vat.CategoryCode);
                Text("ExemptionReasonCode", vat.ExemptionReasonCode);
                Decimal("RateApplicablePercent", vat.Rate);
                InclusiveAmount(vat.PriceIncludingVat, "BT-X-619");
                End();
            }

            End();
        }

        private void PriceBasis(decimal? basis, string? unit, string term)
        {
            if (basis is { } quantity)
            {
                Quantity("BasisQuantity", quantity, unit);
            }
            else if (unit is not null)
            {
                throw new InvalidOperationException($"An item price unit needs a base quantity ({term}).");
            }
        }

        private void AdjustmentCode(string? reason, string? tax, bool isCharge, string term)
        {
            if (tax is null)
            {
                Text("ReasonCode", reason);
                return;
            }

            RequireExtended(term);
            CheckCharacters(tax, term);
            if (!isCharge || reason is not null || string.IsNullOrWhiteSpace(tax))
            {
                throw new InvalidOperationException($"{term} needs a non-VAT tax code on a charge without another reason code.");
            }

            Start("ReasonCode");
            Attribute("listID", CiiFormat.NonVatTaxList);
            Content(tax);
            End();
        }

        private void InclusiveTax(string element, decimal? value, string term)
        {
            if (value is not null)
            {
                Start(element);
                Text("TypeCode", "VAT");
                InclusiveAmount(value, term);
                End();
            }
        }

        private void InclusiveAmount(decimal? value, string term)
        {
            if (value is not null)
            {
                RequireExtended(term, requires110: true);
                Amount("GrandTotalAmount", value);
            }
        }

        private void LogisticsCharge(LogisticsServiceCharge fee)
        {
            RequireExtended("BG-X-42");
            if (fee.Taxes.Count == 0)
            {
                throw new InvalidOperationException("A logistics charge (BG-X-42) needs tax information (BT-X-273-00).");
            }

            Start("SpecifiedLogisticsServiceCharge");
            RequireValue(fee.Description, "BT-X-271");
            Text("Description", fee.Description);
            Amount("AppliedAmount", fee.Amount);
            foreach (var tax in fee.Taxes)
            {
                RequireValue(tax.CategoryCode, "BT-X-273");
                Start("AppliedTradeTax");
                Text("TypeCode", "VAT");
                Text("ExemptionReason", tax.ExemptionReason);
                Text("CategoryCode", tax.CategoryCode);
                Text("ExemptionReasonCode", tax.ExemptionReasonCode);
                Decimal("RateApplicablePercent", tax.Rate);
                InclusiveAmount(tax.AmountIncludingVat, "BT-X-630");
                End();
            }

            End();
        }

        private void RequireValue(string? value, string term)
        {
            CheckCharacters(value, term);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException($"A non-empty value is required for {term}.");
            }
        }
    }
}
