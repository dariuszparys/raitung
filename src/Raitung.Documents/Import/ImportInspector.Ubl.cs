using System.Xml.Linq;
using Raitung.Ubl;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;
    private static readonly XNamespace s_cac = UblNamespaces.Cac;

    private void Ubl(XElement root)
    {
        var credit = syntax == InvoiceXmlSyntax.UblCreditNote;
        Value(root, s_cbc + "CustomizationID", invoice.SpecificationIdentifier, "SpecificationIdentifier", "BT-24");
        Value(root, s_cbc + "ProfileID", invoice.BusinessProcessType, "BusinessProcessType", "BT-23");
        Value(root, s_cbc + "ID", invoice.Number, "Number", "BT-1");
        Value(root, s_cbc + "IssueDate", invoice.IssueDate, "IssueDate", "BT-2");
        Value(root, s_cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"), invoice.TypeCode, "TypeCode", "BT-3");
        Value(root, s_cbc + "DocumentCurrencyCode", invoice.CurrencyCode, "CurrencyCode", "BT-5");
        Value(root, s_cbc + "TaxCurrencyCode", invoice.VatAccountingCurrencyCode, "VatAccountingCurrencyCode", "BT-6");
        Value(root, s_cbc + "TaxPointDate", invoice.VatPointDate, "VatPointDate", "BT-7");
        Value(root, s_cbc + "BuyerReference", invoice.BuyerReference, "BuyerReference", "BT-10");
        Value(root, s_cbc + "AccountingCost", invoice.BuyerAccountingReference, "BuyerAccountingReference", "BT-19");
        PeriodFields(One(root, s_cac + "InvoicePeriod"), invoice.InvoicingPeriod);
        var order = One(root, s_cac + "OrderReference");
        Value(order, s_cbc + "SalesOrderID", invoice.SalesOrderReference, "SalesOrderReference", "BT-14");
        Value(One(root, s_cac + "ProjectReference", new("Project.Id", "BT-11"), first: true), s_cbc + "ID", invoice.Project?.Id, "Project.Id", "BT-11", first: true);
        Value(One(root, s_cac + "ContractDocumentReference", new("ContractReference", "BT-12"), first: true), s_cbc + "ID", invoice.ContractReference, "ContractReference", "BT-12", first: true);
        Value(order, s_cbc + "ID", invoice.PurchaseOrderReference, "PurchaseOrderReference", "BT-13");
        Repeated(root.Elements(s_cac + "BillingReference"), invoice.PrecedingInvoices, "PrecedingInvoices", "BG-3", (element, preceding, path) =>
        {
            var reference = One(element, s_cac + "InvoiceDocumentReference");
            Value(reference, s_cbc + "ID", preceding.Number, path + ".Number", "BT-25");
            Value(reference, s_cbc + "IssueDate", preceding.IssueDate, path + ".IssueDate", "BT-26");
        });
        UblParty(One(root, s_cac + "AccountingSupplierParty", new("Seller", "BG-4")), invoice.Seller, seller: true);
        UblParty(One(root, s_cac + "AccountingCustomerParty", new("Buyer", "BG-7")), invoice.Buyer, seller: false);
        var delivery = One(root, s_cac + "Delivery", new("Delivery", "BG-13"), first: true);
        Value(delivery, s_cbc + "ActualDeliveryDate", invoice.Delivery?.ActualDeliveryDate, "Delivery.ActualDeliveryDate", "BT-72");
        var location = One(delivery, s_cac + "DeliveryLocation");
        Address(One(location, s_cac + "Address"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        var party = One(delivery, s_cac + "DeliveryParty");
        Value(One(party, s_cac + "PartyName", new("Delivery.Name", "BT-70"), first: true), s_cbc + "Name", invoice.Delivery?.Name, "Delivery.Name", "BT-70", first: true);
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

        PartyIdentifiers(identifiers.Elements(s_cbc + "ID").Where(x => !string.Equals(x.Attribute("schemeID")?.Value, "SEPA", StringComparison.OrdinalIgnoreCase)),
            party, path, seller ? "BT-29" : "BT-46");
        var trading = One(element, s_cac + "PartyName", new(path + ".TradingName", seller ? "BT-28" : "BT-45"), first: true);
        Value(trading, s_cbc + "Name", party.TradingName, path + ".TradingName", seller ? "BT-28" : "BT-45", first: true);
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

        var schemes = element?.Elements(s_cac + "PartyTaxScheme") ?? [];
        foreach (var scheme in schemes)
        {
            Group(scheme);
            var tax = One(scheme, s_cac + "TaxScheme");
            if (string.Equals(tax?.Element(s_cbc + "ID")?.Value, "VAT", StringComparison.OrdinalIgnoreCase))
            {
                Value(tax, s_cbc + "ID", "VAT", path + ".VatIdentifier", seller ? "BT-31" : "BT-48");
            }
        }

        var vat = schemes.Where(x => string.Equals(x.Element(s_cac + "TaxScheme")?.Element(s_cbc + "ID")?.Value, "VAT", StringComparison.OrdinalIgnoreCase));
        Values(vat.Elements(s_cbc + "CompanyID"), party.VatIdentifier, new(path + ".VatIdentifier", seller ? "BT-31" : "BT-48"), first: true);
        var contact = One(element, s_cac + "Contact", new(path + ".Contact", seller ? "BG-6" : "BG-9"));
        Value(contact, s_cbc + "Name", party.Contact?.Name, path + ".Contact.Name", seller ? "BT-41" : "BT-56");
        Value(contact, s_cbc + "Telephone", party.Contact?.Telephone, path + ".Contact.Telephone", seller ? "BT-42" : "BT-57");
        Value(contact, s_cbc + "ElectronicMail", party.Contact?.Email, path + ".Contact.Email", seller ? "BT-43" : "BT-58");
    }

    private void UblPayment(XElement root)
    {
        var methods = root.Elements(s_cac + "PaymentMeans");
        foreach (var method in methods)
        {
            Group(method, new("PaymentInstructions", "BG-16"));
        }

        var payment = invoice.PaymentInstructions;
        var code = Values(methods.Elements(s_cbc + "PaymentMeansCode"), payment?.TypeCode, new("PaymentInstructions.TypeCode", "BT-81"), first: true);
        Attribute(code, "name", payment?.TypeText, new("PaymentInstructions.TypeText", "BT-82"));
        Values(methods.Elements(s_cbc + "PaymentID"), payment?.RemittanceInformation, new("PaymentInstructions.RemittanceInformation", "BT-83"), first: true);
        Values(root.Elements(s_cbc + "DueDate").Concat(methods.Elements(s_cbc + "PaymentDueDate")), invoice.PaymentDueDate, new("PaymentDueDate", "BT-9"), first: true);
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

    private void UblLine(XElement element, InvoiceLine line, string path)
    {
        Value(element, s_cbc + "ID", line.Id, path + ".Id", "BT-126");
        Value(element, s_cbc + "Note", line.Note, path + ".Note", "BT-127", first: true);
        var quantityName = syntax == InvoiceXmlSyntax.UblCreditNote ? "CreditedQuantity" : "InvoicedQuantity";
        var quantity = Value(element, s_cbc + quantityName, line.Quantity, path + ".Quantity", "BT-129");
        Attribute(quantity, "unitCode", line.UnitCode, new(path + ".UnitCode", "BT-130"));
        Value(element, s_cbc + "LineExtensionAmount", line.NetAmount, path + ".NetAmount", "BT-131");
        PeriodFields(One(element, s_cac + "InvoicePeriod"), line.Period, path);
        Value(One(element, s_cac + "OrderLineReference"), s_cbc + "LineID", line.PurchaseOrderLineReference, path + ".PurchaseOrderLineReference", "BT-132", first: true);
        Value(element, s_cbc + "AccountingCost", line.BuyerAccountingReference, path + ".BuyerAccountingReference", "BT-133");
        Adjustments(element, line, path);
        var item = One(element, s_cac + "Item", new(path + ".Item", "BG-31"));
        ItemFields(item, line.Item, path + ".Item");
        Value(item, s_cbc + "Name", line.Item.Name, path + ".Item.Name", "BT-153");
        Value(item, s_cbc + "Description", line.Item.Description, path + ".Item.Description", "BT-154", first: true);
        Tax(One(item, s_cac + "ClassifiedTaxCategory"), line.VatCategoryCode, line.VatRate, path, line: true);
        var price = One(element, s_cac + "Price", new(path + ".Price", "BG-29"));
        Value(price, s_cbc + "PriceAmount", line.Price.NetPrice, path + ".Price.NetPrice", "BT-146");
        var basis = Value(price, s_cbc + "BaseQuantity", line.Price.BaseQuantity, path + ".Price.BaseQuantity", "BT-149");
        Attribute(basis, "unitCode", line.Price.BaseQuantityUnitCode, new(path + ".Price.BaseQuantityUnitCode", "BT-150"));
        var adjustment = One(price, s_cac + "AllowanceCharge");
        Value(adjustment, s_cbc + "Amount", line.Price.PriceDiscount, path + ".Price.PriceDiscount", "BT-147");
        Value(adjustment, s_cbc + "BaseAmount", line.Price.GrossPrice, path + ".Price.GrossPrice", "BT-148");
        Value(adjustment, s_cbc + "ChargeIndicator", "false", path + ".Price.PriceDiscount", "BT-147");
    }
}
