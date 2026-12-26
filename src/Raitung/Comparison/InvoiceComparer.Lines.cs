using Raitung.CodeLists;

namespace Raitung;

public static partial class InvoiceComparer
{
    private static string? LineKey(InvoiceLineBase line) => string.IsNullOrWhiteSpace(line.Id) ? null : line.Id;

    // The usual role 130 says nothing beside the identifier, so a line that comes or goes doesn't list it.
    private static string? OtherRole(InvoiceLineBase? line, InvoiceLineBase? other) =>
        line?.ObjectIdentifier is null || (other?.ObjectIdentifier is null && line.ObjectTypeCode == ReferencedDocumentTypeCodes.InvoicedObject)
            ? null : line.ObjectTypeCode;

    // A value that the line leaves out is absent, not zero.
    private static decimal? Supplied(InvoiceLine? line, OmittedLineValues value, decimal? amount) =>
        line?.Omits(value) == true ? null : amount;

    private static void Line(Scope s, InvoiceLineBase? a, InvoiceLineBase? b, int depth)
    {
        s.Value("Id", "BT-126", a?.Id, b?.Id);
        s.Value("Note", "BT-127", a?.Note, b?.Note);
        s.Value("ObjectIdentifier.Value", "BT-128", a?.ObjectIdentifier?.Value, b?.ObjectIdentifier?.Value);
        s.Value("ObjectIdentifier.SchemeId", "BT-128", a?.ObjectIdentifier?.SchemeId, b?.ObjectIdentifier?.SchemeId);
        s.Value("ObjectTypeCode", "BT-128", OtherRole(a, b), OtherRole(b, a));
        s.Ordered("AdditionalObjects", a?.AdditionalObjects, b?.AdditionalObjects, static (s, a, b) =>
        {
            s.Value("Identifier.Value", "BT-128", a?.Identifier.Value, b?.Identifier.Value);
            s.Value("Identifier.SchemeId", "BT-128", a?.Identifier.SchemeId, b?.Identifier.SchemeId);
            s.Value("TypeCode", "BT-128", a?.TypeCode, b?.TypeCode);
        });
        var left = a as InvoiceLine;
        var right = b as InvoiceLine;
        s.Value("Quotation.Id", "BT-X-310", left?.Quotation?.Id, right?.Quotation?.Id);
        s.Value("Quotation.LineId", "BT-X-311", left?.Quotation?.LineId, right?.Quotation?.LineId);
        s.Value("Quotation.IssueDate", "BT-X-312", left?.Quotation?.IssueDate, right?.Quotation?.IssueDate);
        var leftSub = a as SubInvoiceLine;
        var rightSub = b as SubInvoiceLine;
        s.Value("Quantity", "BT-129", Supplied(left, OmittedLineValues.Quantity, left?.Quantity) ?? leftSub?.Quantity,
            Supplied(right, OmittedLineValues.Quantity, right?.Quantity) ?? rightSub?.Quantity);
        s.Value("UnitCode", "BT-130", a?.UnitCode, b?.UnitCode);
        s.Value("NetAmount", "BT-131", Supplied(left, OmittedLineValues.NetAmount, a?.NetAmount), Supplied(right, OmittedLineValues.NetAmount, b?.NetAmount));
        s.Value("NetAmountCurrencyCode", "BT-131", leftSub?.NetAmountCurrencyCode, rightSub?.NetAmountCurrencyCode);
        s.Value("PurchaseOrderLineReference", "BT-132", a?.PurchaseOrderLineReference, b?.PurchaseOrderLineReference);
        s.Value("BuyerAccountingReference", "BT-133", a?.BuyerAccountingReference, b?.BuyerAccountingReference);
        s.Value("Period.Start", "BT-134", a?.Period?.Start, b?.Period?.Start);
        s.Value("Period.End", "BT-135", a?.Period?.End, b?.Period?.End);
        s.Value("ParentLineId", "BT-X-304", left?.ParentLineId, right?.ParentLineId);
        s.Value("SubtypeCode", "BT-X-8", left?.SubtypeCode, right?.SubtypeCode);
        s.Value("AmountIncludingVat", "BT-X-330", left?.AmountIncludingVat, right?.AmountIncludingVat);
        s.Value("VatExemptionReason", "BT-X-96", left?.VatExemptionReason, right?.VatExemptionReason);
        s.Value("VatExemptionReasonCode", "BT-X-97", left?.VatExemptionReasonCode, right?.VatExemptionReasonCode);
        s.Ordered("Allowances", a?.Allowances, b?.Allowances, static (s, a, b) => LineAdjustment(s, a, b, charge: false));
        s.Ordered("Charges", a?.Charges, b?.Charges, static (s, a, b) => LineAdjustment(s, a, b, charge: true));
        Price(s.Child("Price"), left?.Price ?? leftSub?.Price, right?.Price ?? rightSub?.Price,
            left?.Omits(OmittedLineValues.NetPrice) == true, right?.Omits(OmittedLineValues.NetPrice) == true);
        s.Value("PriceCurrencyCode", "BG-29", leftSub?.PriceCurrencyCode, rightSub?.PriceCurrencyCode);
        s.Value("TaxSchemeId", "BG-30", leftSub?.TaxSchemeId, rightSub?.TaxSchemeId);
        s.Value("VatCategoryCode", "BT-151", left?.Omits(OmittedLineValues.VatCategory) == true ? null : a?.VatCategoryCode,
            right?.Omits(OmittedLineValues.VatCategory) == true ? null : b?.VatCategoryCode);
        s.Value("VatRate", "BT-152", a?.VatRate, b?.VatRate);
        ItemFields(s.Child("Item"), a?.Item, b?.Item);
        if (a?.SubLines.Count > 0 || b?.SubLines.Count > 0)
        {
            if (depth >= 256 || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                throw new InvalidOperationException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to compare.");
            }

            s.Match("SubLines", "BG-DEX-01", a?.SubLines ?? [], b?.SubLines ?? [], LineKey,
                (child, x, y) => Line(child, x, y, depth + 1));
        }
    }

    private static void LineAdjustment(Scope s, LineAllowanceCharge? a, LineAllowanceCharge? b, bool charge)
    {
        s.Value("Amount", charge ? "BT-141" : "BT-136", a?.Amount, b?.Amount);
        s.Value("BaseAmount", charge ? "BT-142" : "BT-137", a?.BaseAmount, b?.BaseAmount);
        s.Value("Percentage", charge ? "BT-143" : "BT-138", a?.Percentage, b?.Percentage);
        s.Value("Reason", charge ? "BT-144" : "BT-139", a?.Reason, b?.Reason);
        s.Value("ReasonCode", charge ? "BT-145" : "BT-140", a?.ReasonCode, b?.ReasonCode);
        s.Value("AmountIncludingVat", charge ? "BT-X-626" : "BT-X-625", a?.AmountIncludingVat, b?.AmountIncludingVat);
        s.Value("NonVatTaxCode", "BT-193", a?.NonVatTaxCode, b?.NonVatTaxCode);
    }

    private static void ItemFields(Scope s, Item? a, Item? b)
    {
        s.Value("Name", "BT-153", a?.Name, b?.Name);
        s.Value("Description", "BT-154", a?.Description, b?.Description);
        s.Value("SellerIdentifier", "BT-155", a?.SellerIdentifier, b?.SellerIdentifier);
        s.Value("BuyerIdentifier", "BT-156", a?.BuyerIdentifier, b?.BuyerIdentifier);
        s.Value("StandardIdentifier.Value", "BT-157", a?.StandardIdentifier?.Value, b?.StandardIdentifier?.Value);
        s.Value("StandardIdentifier.SchemeId", "BT-157", a?.StandardIdentifier?.SchemeId, b?.StandardIdentifier?.SchemeId);
        s.Value("OriginCountryCode", "BT-159", a?.OriginCountryCode, b?.OriginCountryCode);
        s.Ordered("Classifications", a?.Classifications, b?.Classifications, static (s, a, b) =>
        {
            s.Value("Code", "BT-158", a?.Code, b?.Code);
            s.Value("ListId", "BT-158-1", a?.ListId, b?.ListId);
            s.Value("ListVersionId", "BT-158-2", a?.ListVersionId, b?.ListVersionId);
        });
        s.Ordered("Properties", a?.Properties, b?.Properties, static (s, a, b) =>
        {
            // An empty name or value stands for a missing one, which a code or a measure can replace.
            s.Value("Name", "BT-160", a?.Name is "" ? null : a?.Name, b?.Name is "" ? null : b?.Name);
            s.Value("Value", "BT-161", a?.Value is "" ? null : a?.Value, b?.Value is "" ? null : b?.Value);
            s.Value("TypeCode", "BT-X-11", a?.TypeCode, b?.TypeCode);
            s.Value("TypeCodeListId", "BT-X-11-1", a?.TypeCodeListId, b?.TypeCodeListId);
            s.Value("Measure", "BT-X-12", a?.Measure, b?.Measure);
            s.Value("MeasureUnitCode", "BT-X-12-0", a?.MeasureUnitCode, b?.MeasureUnitCode);
        });
        s.Ordered("Instances", a?.Instances, b?.Instances, static (s, a, b) =>
        {
            s.Value("BatchId", "BT-X-306", a?.BatchId, b?.BatchId);
            s.Value("SerialNumber", "BT-X-307", a?.SerialNumber, b?.SerialNumber);
        });
        s.Ordered("Components", a?.Components, b?.Components, static (s, a, b) =>
        {
            s.Value("Id", "BT-X-308", a?.Id, b?.Id);
            s.Ordered("StandardIdentifiers", a?.StandardIdentifiers, b?.StandardIdentifiers, static (s, a, b) =>
            {
                s.Value("Value", "BT-X-15", a?.Value, b?.Value);
                s.Value("SchemeId", "BT-X-15", a?.SchemeId, b?.SchemeId);
            });
            s.Value("SellerIdentifier", "BT-X-16", a?.SellerIdentifier, b?.SellerIdentifier);
            s.Value("BuyerIdentifier", "BT-X-17", a?.BuyerIdentifier, b?.BuyerIdentifier);
            s.Value("IndustryIdentifier", "BT-X-309", a?.IndustryIdentifier, b?.IndustryIdentifier);
            s.Value("Name", "BT-X-18", a?.Name, b?.Name);
            s.Value("Description", "BT-X-19", a?.Description, b?.Description);
            s.Value("Quantity", "BT-X-20", a?.Quantity, b?.Quantity);
            s.Value("UnitCode", "BT-X-20-1", a?.UnitCode, b?.UnitCode);
        });
    }

    private static void Price(Scope s, PriceDetails? a, PriceDetails? b, bool omittedA, bool omittedB)
    {
        s.Value("NetPrice", "BT-146", omittedA ? null : a?.NetPrice, omittedB ? null : b?.NetPrice);
        s.Value("PriceDiscount", "BT-147", a?.PriceDiscount, b?.PriceDiscount);
        s.Value("GrossPrice", "BT-148", a?.GrossPrice, b?.GrossPrice);
        s.Value("BaseQuantity", "BT-149", a?.BaseQuantity, b?.BaseQuantity);
        s.Value("BaseQuantityUnitCode", "BT-150", a?.BaseQuantityUnitCode, b?.BaseQuantityUnitCode);
        s.Value("GrossPriceIncludingVat", "BT-X-621", a?.GrossPriceIncludingVat, b?.GrossPriceIncludingVat);
        s.Ordered("Adjustments", a?.Adjustments, b?.Adjustments, PriceChange);
        PriceTax(s.Child("NetPriceVat"), a?.NetPriceVat, b?.NetPriceVat);
        s.Ordered("GrossPriceVariations", a?.GrossPriceVariations, b?.GrossPriceVariations, static (s, a, b) =>
        {
            s.Value("TypeCode", "BT-X-617", a?.TypeCode, b?.TypeCode);
            s.Value("Amount", "BT-148", a?.Amount, b?.Amount);
            s.Value("BaseQuantity", "BT-149-1", a?.BaseQuantity, b?.BaseQuantity);
            s.Value("BaseQuantityUnitCode", "BT-150-1", a?.BaseQuantityUnitCode, b?.BaseQuantityUnitCode);
            s.Value("PriceIncludingVat", "BT-X-621", a?.PriceIncludingVat, b?.PriceIncludingVat);
            s.Ordered("Adjustments", a?.Adjustments, b?.Adjustments, PriceChange);
        });
        s.Ordered("NetPriceVariations", a?.NetPriceVariations, b?.NetPriceVariations, static (s, a, b) =>
        {
            s.Value("TypeCode", "BT-X-618", a?.TypeCode, b?.TypeCode);
            s.Value("Amount", "BT-146", a?.Amount, b?.Amount);
            s.Value("BaseQuantity", "BT-149", a?.BaseQuantity, b?.BaseQuantity);
            s.Value("BaseQuantityUnitCode", "BT-150", a?.BaseQuantityUnitCode, b?.BaseQuantityUnitCode);
            PriceTax(s.Child("Vat"), a?.Vat, b?.Vat);
        });
        s.Value("EffectiveNetPrice.Amount", "BT-X-623", a?.EffectiveNetPrice?.Amount, b?.EffectiveNetPrice?.Amount);
        s.Value("EffectiveNetPrice.BaseQuantity", "BT-X-624", a?.EffectiveNetPrice?.BaseQuantity, b?.EffectiveNetPrice?.BaseQuantity);
        s.Value("EffectiveNetPrice.BaseQuantityUnitCode", "BT-X-624-1", a?.EffectiveNetPrice?.BaseQuantityUnitCode, b?.EffectiveNetPrice?.BaseQuantityUnitCode);
    }

    private static void PriceChange(Scope s, PriceAdjustment? a, PriceAdjustment? b)
    {
        if (a is not null && b is not null && a.IsCharge != b.IsCharge)
        {
            // Different business terms occupy this slot. Preserve the term of each side.
            PriceChange(s, a, null);
            PriceChange(s, null, b);
            return;
        }

        var charge = (a ?? b)!.IsCharge;
        s.Value("IsCharge", charge ? "BT-X-302-02" : "BT-147-02", a?.IsCharge, b?.IsCharge);
        s.Value("Amount", charge ? "BT-X-302" : "BT-147", a?.Amount, b?.Amount);
        s.Value("Percentage", charge ? "BT-X-300" : "BT-X-34", a?.Percentage, b?.Percentage);
        s.Value("BaseAmount", charge ? "BT-X-301" : "BT-X-35", a?.BaseAmount, b?.BaseAmount);
        s.Value("ReasonCode", charge ? "BT-X-314" : "BT-X-313", a?.ReasonCode, b?.ReasonCode);
        s.Value("Reason", charge ? "BT-X-303" : "BT-X-36", a?.Reason, b?.Reason);
        s.Value("AmountIncludingVat", charge ? "BT-X-622" : "BT-X-620", a?.AmountIncludingVat, b?.AmountIncludingVat);
        s.Value("NonVatTaxCode", "BT-X-616", a?.NonVatTaxCode, b?.NonVatTaxCode);
    }

    private static void PriceTax(Scope s, PriceVat? a, PriceVat? b)
    {
        s.Value("TaxAmount", "BT-X-37", a?.TaxAmount, b?.TaxAmount);
        s.Value("ExemptionReason", "BT-X-39", a?.ExemptionReason, b?.ExemptionReason);
        s.Value("CategoryCode", "BT-X-40", a?.CategoryCode, b?.CategoryCode);
        s.Value("ExemptionReasonCode", "BT-X-41", a?.ExemptionReasonCode, b?.ExemptionReasonCode);
        s.Value("Rate", "BT-X-42", a?.Rate, b?.Rate);
        s.Value("PriceIncludingVat", "BT-X-619", a?.PriceIncludingVat, b?.PriceIncludingVat);
    }
}
