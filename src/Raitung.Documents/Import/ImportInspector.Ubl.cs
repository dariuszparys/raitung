using System.Xml.Linq;
using Raitung.Ubl;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    // Every checked field holds its full path, so deep nesting multiplies the memory for a small document. Counts the
    // path length of a sub-line's parent once for each element and attribute of the sub-line.
    private const long MaximumSubLinePathLength = 20_000_000;

    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;
    private static readonly XNamespace s_cac = UblNamespaces.Cac;
    private long _subLinePathLength;

    private void Ubl(XElement root)
    {
        var credit = syntax == InvoiceXmlSyntax.UblCreditNote;
        Value(root, s_cbc + "CustomizationID", invoice.SpecificationIdentifier, "SpecificationIdentifier", "BT-24");
        Value(root, s_cbc + "ProfileID", invoice.BusinessProcessType, "BusinessProcessType", "BT-23");
        Value(root, s_cbc + "ID", invoice.Number, "Number", "BT-1");
        Value(root, s_cbc + "IssueDate", invoice.IssueDate, "IssueDate", "BT-2");
        Value(root, s_cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"), invoice.TypeCode, "TypeCode", "BT-3");
        Repeated(root.Elements(s_cbc + "Note"), invoice.Notes, "Notes", "BG-1", (element, note, path) =>
        {
            var text = note.SubjectCode is null ? note.Text : "#" + note.SubjectCode + "#" + note.Text;
            Values([element], text, new(path + ".Text", "BT-22"));
        });
        Value(root, s_cbc + "DocumentCurrencyCode", invoice.CurrencyCode, "CurrencyCode", "BT-5");
        Value(root, s_cbc + "TaxCurrencyCode", invoice.VatAccountingCurrencyCode, "VatAccountingCurrencyCode", "BT-6");
        Value(root, s_cbc + "TaxPointDate", invoice.VatPointDate, "VatPointDate", "BT-7");
        Value(root, s_cbc + "BuyerReference", invoice.BuyerReference, "BuyerReference", "BT-10");
        Value(root, s_cbc + "AccountingCost", invoice.BuyerAccountingReference, "BuyerAccountingReference", "BT-19");
        PeriodFields(FirstGroup(root, "InvoicePeriod", new("InvoicingPeriod", "BG-14"),
            e => e.Element(s_cbc + "StartDate") is not null || e.Element(s_cbc + "EndDate") is not null), invoice.InvoicingPeriod);
        // A period that another one displaces can still supply the VAT point code.
        foreach (var period in root.Elements(s_cac + "InvoicePeriod"))
        {
            if (_assessed.TryGetValue(period, out var displaced) && displaced.Effect == ImportEffect.Collapsed)
            {
                _assessed[period] = displaced with { Group = true };
                foreach (var child in period.Elements().Where(e => e.Name.Namespace == s_cbc))
                {
                    _assessed[child] = new(displaced.Field);
                    CoverAttributes(child);
                }
            }
        }

        UblVatPointCode(root.Elements(s_cac + "InvoicePeriod").Elements(s_cbc + "DescriptionCode"));
        var order = One(root, s_cac + "OrderReference");
        Value(order, s_cbc + "SalesOrderID", invoice.SalesOrderReference, "SalesOrderReference", "BT-14");
        UblReferences(root);
        // UBL requires an order number. Beside a sales order the reader takes the placeholder as "no purchase order".
        var number = order?.Elements(s_cbc + "ID").LastOrDefault()?.Value;
        var noOrder = invoice is { PurchaseOrderReference: null, SalesOrderReference: not null } && number?.Trim() == UblWriter.NoPurchaseOrder;
        Value(order, s_cbc + "ID", noOrder ? number : invoice.PurchaseOrderReference, "PurchaseOrderReference", "BT-13");
        Repeated(root.Elements(s_cac + "BillingReference"), invoice.PrecedingInvoices, "PrecedingInvoices", "BG-3", (element, preceding, path) =>
        {
            var reference = One(element, s_cac + "InvoiceDocumentReference");
            Value(reference, s_cbc + "ID", preceding.Number, path + ".Number", "BT-25");
            Value(reference, s_cbc + "IssueDate", preceding.IssueDate, path + ".IssueDate", "BT-26");
        });
        UblParty(One(root, s_cac + "AccountingSupplierParty", new("Seller", "BG-4")), invoice.Seller, seller: true);
        UblParty(One(root, s_cac + "AccountingCustomerParty", new("Buyer", "BG-7")), invoice.Buyer, seller: false);
        UblPayee(root);
        UblTaxRepresentative(root);
        var delivery = FirstGroup(root, "Delivery", s_delivery, e =>
            e.Element(s_cbc + "ActualDeliveryDate") is not null ||
            e.Elements(s_cac + "DeliveryLocation").Any(l => l.Element(s_cac + "Address") is not null ||
                l.Elements(s_cbc + "ID").Any(id => !string.IsNullOrWhiteSpace(id.Value))) ||
            e.Elements(s_cac + "DeliveryParty").Elements(s_cac + "PartyName").Elements(s_cbc + "Name").Any(n => !string.IsNullOrWhiteSpace(n.Value)));
        Value(delivery, s_cbc + "ActualDeliveryDate", invoice.Delivery?.ActualDeliveryDate, "Delivery.ActualDeliveryDate", "BT-72");
        var location = One(delivery, s_cac + "DeliveryLocation");
        Address(One(location, s_cac + "Address"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        var party = One(delivery, s_cac + "DeliveryParty");
        FirstValue(party, "PartyName", "Name", invoice.Delivery?.Name, new("Delivery.Name", "BT-70"));
        IdentifierValue(location, s_cbc + "ID", invoice.Delivery?.LocationIdentifier, "Delivery.LocationIdentifier", "BT-71");
        UblPayment(root);
        Adjustments(root);
        var taxes = root.Elements(s_cac + "TaxTotal");
        foreach (var tax in taxes)
        {
            Group(tax);
        }

        TaxAmounts(taxes.Elements(s_cbc + "TaxAmount"));
        Repeated(taxes.Elements(s_cac + "TaxSubtotal"), invoice.VatBreakdown, "VatBreakdown", "BG-23", Breakdown);
        Totals(One(root, s_cac + "LegalMonetaryTotal", new("Totals", "BG-22")));
        Repeated(root.Elements(s_cac + (credit ? "CreditNoteLine" : "InvoiceLine")), invoice.Lines, "Lines", "BG-25", UblLine);
    }

    // The UBL reader selects the first populated value across all wrappers, even if an earlier
    // wrapper has children. Keep other children visible to the coverage check.
    private void FirstValue(XElement? parent, string wrapper, string name, string? value, InvoiceField field)
    {
        var groups = parent?.Elements(s_cac + wrapper) ?? [];
        foreach (var group in groups)
        {
            Group(group, field);
        }

        Values(groups.Elements(s_cbc + name), value, field, first: true);
    }

    private XElement? FirstGroup(XElement parent, string name, InvoiceField field, Func<XElement, bool> populated)
    {
        XElement? selected = null;
        foreach (var group in parent.Elements(s_cac + name))
        {
            Group(group, field);
            if (populated(group))
            {
                if (selected is null)
                {
                    selected = group;
                }
                else
                {
                    _assessed[group] = new(field, ImportEffect.Collapsed);
                }
            }
        }

        return selected;
    }

    // Each category supplies its last ID and percent. The first populated values can come
    // from different categories, so selecting one category for both would lose provenance.
    private void UblCategories(IEnumerable<XElement> categories, string? code, decimal? rate, InvoiceField field, string codeTerm, string rateTerm, string? scheme = null)
    {
        // The reader keeps the scheme of the category that supplies the code.
        var kept = categories.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Elements(s_cbc + "ID").LastOrDefault()?.Value));
        foreach (var category in categories)
        {
            Group(category, field);
            Value(One(category, s_cac + "TaxScheme"), s_cbc + "ID", category == kept ? scheme ?? "VAT" : "VAT", field.Path, field.Term);
        }

        IEnumerable<XElement> Last(string name) => categories.Select(e => e.Elements(s_cbc + name).LastOrDefault()).OfType<XElement>();
        Values(Last("ID"), code, new(field.Path + ".VatCategoryCode", codeTerm), first: true);
        Values(Last("Percent"), rate, new(field.Path + ".VatRate", rateTerm), first: true);
    }

    private void UblParty(XElement? holder, Party party, bool seller)
    {
        var path = seller ? "Seller" : "Buyer";
        var element = One(holder, s_cac + "Party");
        IdentifierValue(element, s_cbc + "EndpointID", party.ElectronicAddress, path + ".ElectronicAddress", seller ? "BT-34" : "BT-49");
        Address(One(element, s_cac + "PostalAddress"), party.Address, path + ".Address", seller ? 35 : 50, seller ? "BT-162" : "BT-163");
        var identifiers = element?.Elements(s_cac + "PartyIdentification") ?? [];
        foreach (var identifier in identifiers)
        {
            Group(identifier);
        }

        PartyIdentifiers(identifiers.Elements(s_cbc + "ID").Where(id => !IsSepa(id)),
            party, path, seller ? "BT-29" : "BT-46");
        FirstValue(element, "PartyName", "Name", party.TradingName, new(path + ".TradingName", seller ? "BT-28" : "BT-45"));
        var legal = element?.Elements(s_cac + "PartyLegalEntity") ?? [];
        foreach (var entity in legal)
        {
            Group(entity);
        }

        Values(legal.Elements(s_cbc + "RegistrationName"), party.Name, new(path + ".Name", seller ? "BT-27" : "BT-44"), first: true);
        Values(legal.Elements(s_cbc + "CompanyLegalForm"), party.AdditionalLegalInformation, new(path + ".AdditionalLegalInformation", seller ? "BT-33" : null), first: true);
        var id = path + ".LegalRegistrationIdentifier";
        var term = seller ? "BT-30" : "BT-47";
        var company = Values(legal.Elements(s_cbc + "CompanyID"), party.LegalRegistrationIdentifier?.Value, new(id + ".Value", term), first: true);
        Attribute(company, "schemeID", party.LegalRegistrationIdentifier?.SchemeId, new(id + ".SchemeId", term));

        var registrations = Groups(element, "PartyTaxScheme").ToLookup(IsVat);
        UblRegistrations(registrations[true], party.VatIdentifier, null, new(path + ".VatIdentifier", seller ? "BT-31" : "BT-48"), vat: true);
        UblRegistrations(registrations[false], party.TaxRegistrationIdentifier, party.TaxRegistrationSchemeId, new(path + ".TaxRegistrationIdentifier", seller ? "BT-32" : null), vat: false);

        static bool IsVat(XElement registration) => string.Equals(registration.Elements(s_cac + "TaxScheme").LastOrDefault()?
            .Elements(s_cbc + "ID").LastOrDefault()?.Value.Trim(), "VAT", StringComparison.OrdinalIgnoreCase);
        var contact = One(element, s_cac + "Contact", new(path + ".Contact", seller ? "BG-6" : "BG-9"));
        Value(contact, s_cbc + "Name", party.Contact?.Name, path + ".Contact.Name", seller ? "BT-41" : "BT-56");
        Value(contact, s_cbc + "Telephone", party.Contact?.Telephone, path + ".Contact.Telephone", seller ? "BT-42" : "BT-57");
        Value(contact, s_cbc + "ElectronicMail", party.Contact?.Email, path + ".Contact.Email", seller ? "BT-43" : "BT-58");
    }

    // The reader takes the first identifier, and of several in one registration the last. A VAT identifier is written with
    // VAT, so any other scheme or none is a change. The scheme of the kept tax registration is in the model, and null stands
    // for FC there. Of several schemes the reader takes the last. The scheme of a registration that is not kept is lost with it.
    private void UblRegistrations(IEnumerable<XElement> registrations, string? value, string? code, InvoiceField field, bool vat)
    {
        // The reader takes the last ID of each registration, even a blank one, and keeps the first of these.
        var ids = registrations.Select(r => LastOf(r.Elements(s_cbc + "CompanyID"), NullIfBlank(value), field)).OfType<XElement>().ToArray();
        var kept = Values(ids, value, field, first: true)?.Parent;
        foreach (var registration in registrations)
        {
            var schemes = Groups(registration, "TaxScheme");
            if (vat && registration == kept && schemes.Length == 0)
            {
                _assessed[registration] = new(field, ImportEffect.Changed, Group: true);
            }

            foreach (var scheme in schemes)
            {
                if (vat && registration == kept)
                {
                    Role(scheme, s_cbc + "ID", "VAT", field, expected: true);
                }
                else if (registration == kept && scheme == schemes[^1])
                {
                    Code(scheme, s_cbc + "ID", code, "FC", field with { Path = field.Path.Replace("Identifier", "SchemeId", StringComparison.Ordinal) });
                }
                else
                {
                    DiscardedRole(scheme, s_cbc + "ID", vat ? "VAT" : "FC", field);
                }
            }
        }
    }

    // The reader takes the last code. Null in the model stands for a missing code and for the one that the writer supplies.
    private void Code(XElement parent, XName name, string? kept, string implied, InvoiceField field)
    {
        DiscardedRole(parent, name, implied, field);
        if (kept is not null && parent.Elements(name).LastOrDefault() is { } source)
        {
            _assessed[source] = new(field, source.Value.Trim() == kept ? null : ImportEffect.Changed);
        }
    }

    // UBL states BT-8 with other codes than CII and the model. The reader keeps a code that it cannot map, so a supplied
    // model code gets a meaning that it does not have in UBL.
    private void UblVatPointCode(IEnumerable<XElement> codes)
    {
        var field = new InvoiceField("VatPointDateCode", "BT-8");
        var source = Values(codes, invoice.VatPointDateCode, field, first: true);
        var code = source?.Value.Trim() switch { "3" => "5", "35" => "29", "432" => "72", "5" or "29" or "72" => null, var other => other };
        if (source is not null)
        {
            _assessed[source] = new(field, code == invoice.VatPointDateCode ? null : ImportEffect.Changed);
        }
    }

    private void UblPayment(XElement root)
    {
        var methods = root.Elements(s_cac + "PaymentMeans");
        foreach (var method in methods)
        {
            Group(method, new("PaymentInstructions", "BG-16"));
        }

        var payment = invoice.PaymentInstructions;
        UblPaymentFields(root, methods);
        Card(methods);
        UblDirectDebit(root, methods);
        UblThirdPartyPayments(root);
        Values(methods.Elements(s_cbc + "PaymentID"), payment?.RemittanceInformation, new("PaymentInstructions.RemittanceInformation", "BT-83"), first: true);
        Repeated(methods.Elements(s_cac + "PayeeFinancialAccount"), payment?.CreditTransfers ?? [], "PaymentInstructions.CreditTransfers", "BG-17",
            (element, account, path) =>
            {
                Value(element, s_cbc + "ID", account.Iban ?? account.ProprietaryId, path + (account.Iban is null ? ".ProprietaryId" : ".Iban"), "BT-84");
                Value(element, s_cbc + "Name", account.AccountName, path + ".AccountName", "BT-85");
                Value(One(element, s_cac + "FinancialInstitutionBranch"), s_cbc + "ID", account.ServiceProviderIdentifier, path + ".ServiceProviderIdentifier", "BT-86");
            });

        var terms = root.Elements(s_cac + "PaymentTerms");
        foreach (var term in terms)
        {
            Group(term);
        }

        Values(terms.Elements(s_cbc + "Note"), invoice.PaymentTerms, new("PaymentTerms", "BT-20"), first: true);
    }

    // Each method supplies its last code and due date. Across methods the first code, first
    // populated name and first available date are independent. A root due date takes priority.
    private void UblPaymentFields(XElement root, IEnumerable<XElement> methods)
    {
        IEnumerable<XElement> LastPerMethod(XName name, InvoiceField field) =>
            methods.Select(method => Select(method.Elements(name), field, first: false)).OfType<XElement>();

        var payment = invoice.PaymentInstructions;
        var codeField = new InvoiceField("PaymentInstructions.TypeCode", "BT-81");
        var nameField = new InvoiceField("PaymentInstructions.TypeText", "BT-82");
        var codeName = s_cbc + "PaymentMeansCode";
        var codes = LastPerMethod(codeName, codeField).ToArray();
        Values(codes, payment?.TypeCode, codeField, first: true);
        var named = codes.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Attribute("name")?.Value));
        Attribute(named, "name", payment?.TypeText, nameField);
        foreach (var code in methods.Elements(codeName))
        {
            if (code != named && code.Attribute("name") is { } name)
            {
                _assessed[name] = new(nameField, string.IsNullOrWhiteSpace(name.Value) ? ImportEffect.Omitted : ImportEffect.Collapsed);
            }
        }

        var due = new InvoiceField("PaymentDueDate", "BT-9");
        var dates = root.Elements(s_cbc + "DueDate").Reverse().Concat(LastPerMethod(s_cbc + "PaymentDueDate", due));
        Values(dates, invoice.PaymentDueDate, due, first: true);
    }

    // Sub-lines (BG-DEX-01) carry the terms of an invoice line and are reported with them, but their quantity and price are optional.
    private void UblLine(XElement element, InvoiceLineBase line, string path)
    {
        var sub = line as SubInvoiceLine;
        var detail = line as InvoiceLine;
        var prices = detail?.Price ?? sub?.Price;
        Value(element, s_cbc + "ID", line.Id, path + ".Id", "BT-126");
        Value(element, s_cbc + "Note", line.Note, path + ".Note", "BT-127", first: true);
        var quantityName = syntax == InvoiceXmlSyntax.UblCreditNote ? "CreditedQuantity" : "InvoicedQuantity";
        var quantity = Value(element, s_cbc + quantityName, detail?.Quantity ?? sub?.Quantity, path + ".Quantity", "BT-129");
        Attribute(quantity, "unitCode", line.UnitCode, new(path + ".UnitCode", "BT-130"));
        Value(element, s_cbc + "LineExtensionAmount", line.NetAmount, path + ".NetAmount", "BT-131", currency: sub?.NetAmountCurrencyCode);
        PeriodFields(FirstGroup(element, "InvoicePeriod", new(path + ".Period", "BG-26"), _ => true), line.Period, path);
        FirstValue(element, "OrderLineReference", "LineID", line.PurchaseOrderLineReference, new(path + ".PurchaseOrderLineReference", "BT-132"));
        UblLineReferences(element, line, path);
        Value(element, s_cbc + "AccountingCost", line.BuyerAccountingReference, path + ".BuyerAccountingReference", "BT-133");
        Adjustments(element, line, path);
        var item = One(element, s_cac + "Item", new(path + ".Item", "BG-31"));
        ItemFields(item, line.Item, path + ".Item");
        Value(item, s_cbc + "Name", line.Item.Name, path + ".Item.Name", "BT-153");
        Value(item, s_cbc + "Description", line.Item.Description, path + ".Item.Description", "BT-154", first: true);
        UblCategories(item?.Elements(s_cac + "ClassifiedTaxCategory") ?? [], line.VatCategoryCode, line.VatRate, new(path, "BG-30"), "BT-151", "BT-152", sub?.TaxSchemeId);
        var price = One(element, s_cac + "Price", new(path + ".Price", "BG-29"));
        Value(price, s_cbc + "PriceAmount", prices?.NetPrice, path + ".Price.NetPrice", "BT-146", currency: sub?.PriceCurrencyCode);
        var basis = Value(price, s_cbc + "BaseQuantity", prices?.BaseQuantity, path + ".Price.BaseQuantity", "BT-149");
        Attribute(basis, "unitCode", prices?.BaseQuantityUnitCode, new(path + ".Price.BaseQuantityUnitCode", "BT-150"));
        var adjustment = One(price, s_cac + "AllowanceCharge");
        // UBL requires an amount beside a gross price. The reader takes a zero there as "no discount".
        var noDiscount = prices is { PriceDiscount: null, GrossPrice: not null } && Same(adjustment?.Elements(s_cbc + "Amount").LastOrDefault()?.Value, 0m);
        Value(adjustment, s_cbc + "Amount", noDiscount ? 0m : prices?.PriceDiscount, path + ".Price.PriceDiscount", "BT-147", currency: sub?.PriceCurrencyCode);
        Value(adjustment, s_cbc + "BaseAmount", prices?.GrossPrice, path + ".Price.GrossPrice", "BT-148", currency: sub?.PriceCurrencyCode);
        Value(adjustment, s_cbc + "ChargeIndicator", false, path + ".Price.PriceDiscount", "BT-147");

        // The reader takes sub-lines from an XRechnung extension invoice only. Elsewhere they stay unassessed, and so
        // do those that exceed the limit.
        if (line.SubLines.Count > 0)
        {
            var children = element.Elements(s_cac + "SubInvoiceLine");
            var nodes = children.Elements().Where(e => e.Name != s_cac + "SubInvoiceLine").DescendantsAndSelf().Sum(e => 1L + e.Attributes().Count());
            var cost = nodes * path.Length;
            if (_subLinePathLength + cost <= MaximumSubLinePathLength)
            {
                _subLinePathLength += cost;
                Repeated(children, line.SubLines, path + ".SubLines", "BG-DEX-01", UblLine);
            }
        }
    }
}
