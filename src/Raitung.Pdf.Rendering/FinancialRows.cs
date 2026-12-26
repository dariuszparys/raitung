using Raitung.CodeLists;

namespace Raitung.Pdf.Rendering;

internal static partial class InvoiceDisplayMapper
{
    private static void AddFinancialRows(DisplayBuilder root, Invoice invoice)
    {
        var currency = invoice.CurrencyCode;
        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            AddLine(root.GroupAt("Lines", i, "Position", "Line"), invoice.Lines[i], currency);
        }

        for (var i = 0; i < invoice.Allowances.Count; i++)
        {
            AddDocumentAdjustment(root.GroupAt("Allowances", i, "Nachlass", "Allowance"), invoice.Allowances[i], currency);
        }

        for (var i = 0; i < invoice.Charges.Count; i++)
        {
            AddDocumentAdjustment(root.GroupAt("Charges", i, "Zuschlag", "Charge"), invoice.Charges[i], currency);
        }

        for (var i = 0; i < invoice.VatBreakdown.Count; i++)
        {
            AddVatRow(root.GroupAt("VatBreakdown", i, "Umsatzsteueraufschlüsselung", "VAT breakdown"), invoice.VatBreakdown[i], currency);
        }

        AddTotals(root, invoice);
    }

    // 130, an invoiced object, is what the label of the identifier says. Any other role needs its code.
    private static void ObjectType(DisplayBuilder row, string property, string code)
    {
        if (code != ReferencedDocumentTypeCodes.InvoicedObject)
        {
            row.Text(property, "Dokumententypcode", "Document type code", code);
        }
    }

    private static void AddLine(DisplayBuilder row, InvoiceLine line, string currency)
    {
        row.Text("Id", "Positionsnummer", "Line ID", line.Id, required: true);
        row.Text("Item.Name", "Artikelname", "Item name", line.Item?.Name, required: true);
        if (line.Item is { } item)
        {
            AddItemDetails(row, item);
        }

        row.Text("Note", "Positionshinweis", "Line note", line.Note);
        row.Identifier("ObjectIdentifier", "Positionsobjekt", "Line object identifier", line.ObjectIdentifier);
        if (line.ObjectIdentifier is not null)
        {
            ObjectType(row, "ObjectTypeCode", line.ObjectTypeCode);
        }

        for (var i = 0; i < line.AdditionalObjects.Count; i++)
        {
            var place = FormattableString.Invariant($"AdditionalObjects[{i}]");
            row.Identifier(place + ".Identifier", "Positionsobjekt", "Line object identifier", line.AdditionalObjects[i].Identifier);
            ObjectType(row, place + ".TypeCode", line.AdditionalObjects[i].TypeCode);
        }

        if (line.Quotation is not null)
        {
            row.Unsupported("Quotation");
        }

        if (line.OmittedValues != OmittedLineValues.None)
        {
            row.Unsupported("OmittedValues");
        }

        row.Text("PurchaseOrderLineReference", "Bestellposition", "Purchase order line", line.PurchaseOrderLineReference);
        row.Text("BuyerAccountingReference", "Buchungsreferenz", "Buyer accounting reference", line.BuyerAccountingReference);
        if (line.Period is { } period)
        {
            row.Date("Period.Start", "Leistungsbeginn", "Period start", period.Start, required: period.End is null);
            row.Date("Period.End", "Leistungsende", "Period end", period.End);
        }

        row.Number("Quantity", "Menge", "Quantity", line.Quantity);
        row.Text("UnitCode", "Einheit", "Unit", line.UnitCode, required: true);
        row.Price("Price.NetPrice", "Einzelpreis (netto)", "Net unit price", line.Price?.NetPrice, currency, required: true);
        if (line.Price is { } price)
        {
            row.Price("Price.GrossPrice", "Einzelpreis vor Rabatt", "Unit price before discount", price.GrossPrice, currency,
                required: price.PriceDiscount is not null);
            row.Price("Price.PriceDiscount", "Preisrabatt", "Unit price discount", price.PriceDiscount, currency);
            row.Number("Price.BaseQuantity", "Preisbasis", "Price base quantity", price.BaseQuantity,
                required: price.BaseQuantityUnitCode is not null);
            row.Text("Price.BaseQuantityUnitCode", "Einheit der Preisbasis", "Price base unit", price.BaseQuantityUnitCode);
        }

        for (var i = 0; i < line.Allowances.Count; i++)
        {
            AddLineAdjustment(row.GroupAt("Allowances", i, "Positionsnachlass", "Line allowance"), line.Allowances[i], currency);
        }

        for (var i = 0; i < line.Charges.Count; i++)
        {
            AddLineAdjustment(row.GroupAt("Charges", i, "Positionszuschlag", "Line charge"), line.Charges[i], currency);
        }

        row.Text("VatCategoryCode", "USt.-Kategorie", "VAT category", line.VatCategoryCode, required: true);
        row.Percent("VatRate", "USt.-Satz", "VAT rate", line.VatRate, required: line.VatCategoryCode != VatCategoryCodes.OutsideScope);
        row.Money("NetAmount", "Positionsnettobetrag", "Line net amount", line.NetAmount, currency);
        if (line.SubLines.Count > 0)
        {
            row.Unsupported("SubLines");
        }
    }

    private static void AddItemDetails(DisplayBuilder row, Item item)
    {
        row.Text("Item.Description", "Beschreibung", "Description", item.Description);
        row.Text("Item.SellerIdentifier", "Artikelnummer des Verkäufers", "Seller item ID", item.SellerIdentifier);
        row.Text("Item.BuyerIdentifier", "Artikelnummer des Käufers", "Buyer item ID", item.BuyerIdentifier);
        row.Identifier("Item.StandardIdentifier", "Standardartikelnummer", "Standard item ID", item.StandardIdentifier);
        if (item.StandardIdentifier is { } standard && string.IsNullOrWhiteSpace(standard.SchemeId))
        {
            row.Missing("Item.StandardIdentifier.SchemeId");
        }

        if (item.Instances.Count != 0)
        {
            row.Unsupported("Item.Instances");
        }

        if (item.Components.Count != 0)
        {
            row.Unsupported("Item.Components");
        }

        row.Text("Item.OriginCountryCode", "Ursprungsland", "Country of origin", item.OriginCountryCode);
        for (var i = 0; i < item.Classifications.Count; i++)
        {
            var classification = item.Classifications[i];
            var group = row.GroupAt("Item.Classifications", i, "Artikelklassifizierung", "Item classification");
            group.Text("Code", "Klassifizierungscode", "Classification code", classification.Code, required: true);
            group.Text("ListId", "Kennung der Codeliste", "List ID", classification.ListId, required: true);
            group.Text("ListVersionId", "Version der Codeliste", "List version", classification.ListVersionId);
        }

        for (var i = 0; i < item.Properties.Count; i++)
        {
            var attribute = item.Properties[i];
            var group = row.GroupAt("Item.Properties", i, "Artikelmerkmal", "Item attribute");
            group.Text("Name", "Merkmal", "Name", attribute.Name, required: true);
            group.Text("Value", "Wert", "Value", attribute.Value, required: true);
            foreach (var (property, value) in new (string, object?)[] { ("TypeCode", attribute.TypeCode), ("TypeCodeListId", attribute.TypeCodeListId),
                ("Measure", attribute.Measure), ("MeasureUnitCode", attribute.MeasureUnitCode) })
            {
                if (value is not null)
                {
                    group.Unsupported(property);
                }
            }
        }
    }

    private static void AddLineAdjustment(DisplayBuilder row, LineAllowanceCharge adjustment, string currency) =>
        AddAdjustment(row, adjustment.Amount, adjustment.BaseAmount, adjustment.Percentage, adjustment.Reason, adjustment.ReasonCode, currency);

    private static void AddDocumentAdjustment(DisplayBuilder row, DocumentAllowanceCharge adjustment, string currency)
    {
        AddAdjustment(row, adjustment.Amount, adjustment.BaseAmount, adjustment.Percentage, adjustment.Reason, adjustment.ReasonCode, currency);
        row.Text("VatCategoryCode", "USt.-Kategorie", "VAT category", adjustment.VatCategoryCode, required: true);
        row.Percent("VatRate", "USt.-Satz", "VAT rate", adjustment.VatRate, required: adjustment.VatCategoryCode != VatCategoryCodes.OutsideScope);
    }

    private static void AddAdjustment(DisplayBuilder row, decimal amount, decimal? basis, decimal? percentage, string? reason,
        string? reasonCode, string currency)
    {
        row.Money("Amount", "Betrag", "Amount", amount, currency);
        row.Money("BaseAmount", "Grundbetrag", "Base amount", basis, currency);
        row.Percent("Percentage", "Prozentsatz", "Percentage", percentage);
        row.Text("Reason", "Grund", "Reason", reason, required: string.IsNullOrWhiteSpace(reasonCode));
        row.Text("ReasonCode", "Begründungscode", "Reason code", reasonCode);
    }

    private static void AddVatRow(DisplayBuilder row, VatBreakdown vat, string currency)
    {
        row.Text("CategoryCode", "USt.-Kategorie", "VAT category", vat.CategoryCode, required: true);
        row.Percent("Rate", "USt.-Satz", "VAT rate", vat.Rate, required: vat.CategoryCode != VatCategoryCodes.OutsideScope);
        row.Money("TaxableAmount", "Bemessungsgrundlage", "Taxable amount", vat.TaxableAmount, currency, required: true);
        row.Money("TaxAmount", "Steuerbetrag", "Tax amount", vat.TaxAmount, currency, required: true);
        var exemptionRequired = vat.CategoryCode is VatCategoryCodes.Exempt or VatCategoryCodes.ReverseCharge
            or VatCategoryCodes.IntraCommunitySupply or VatCategoryCodes.Export or VatCategoryCodes.OutsideScope;
        row.Text("ExemptionReason", "Steuerbefreiungsgrund", "Exemption reason", vat.ExemptionReason,
            required: exemptionRequired && string.IsNullOrWhiteSpace(vat.ExemptionReasonCode));
        row.Text("ExemptionReasonCode", "Steuerbefreiungscode", "Exemption reason code", vat.ExemptionReasonCode);
    }

    private static void AddTotals(DisplayBuilder root, Invoice invoice)
    {
        if (invoice.Totals is not { } totals)
        {
            root.Missing("Totals");
            return;
        }

        var row = root.Group("Totals", "Summen", "Totals");
        var currency = invoice.CurrencyCode;
        row.Money("LineNetTotal", "Summe der Positionsnettobeträge", "Sum of line net amounts", totals.LineNetTotal, currency, required: true);
        row.Money("AllowanceTotal", "Summe der Nachlässe", "Total allowances", totals.AllowanceTotal, currency, required: invoice.Allowances.Count > 0);
        row.Money("ChargeTotal", "Summe der Zuschläge", "Total charges", totals.ChargeTotal, currency, required: invoice.Charges.Count > 0);
        row.Money("TaxExclusiveTotal", "Nettobetrag", "Net total", totals.TaxExclusiveTotal, currency);
        row.Money("VatTotal", "Umsatzsteuer", "VAT total", totals.VatTotal, currency, required: true);
        if (!string.IsNullOrWhiteSpace(invoice.VatAccountingCurrencyCode))
        {
            row.Money("VatTotalInAccountingCurrency", "Umsatzsteuer in Abrechnungswährung", "VAT total in accounting currency",
                totals.VatTotalInAccountingCurrency, invoice.VatAccountingCurrencyCode, required: true);
        }
        else if (totals.VatTotalInAccountingCurrency is not null)
        {
            root.Missing("VatAccountingCurrencyCode");
        }

        row.Money("TaxInclusiveTotal", "Bruttobetrag", "Gross total", totals.TaxInclusiveTotal, currency);
        row.Money("PrepaidAmount", "Bereits gezahlt", "Prepaid amount", totals.PrepaidAmount, currency);
        row.Money("RoundingAmount", "Rundungsbetrag", "Rounding amount", totals.RoundingAmount, currency);
        row.Money("AmountDue", "Zahlbetrag", "Amount due", totals.AmountDue, currency);
    }
}
