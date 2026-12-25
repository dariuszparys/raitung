using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_rsm = CiiNamespaces.Rsm;
    private static readonly XNamespace s_udt = CiiNamespaces.Udt;
    private static readonly XNamespace s_qdt = CiiNamespaces.Qdt;

    private void Cii(XElement root)
    {
        var context = One(root, s_rsm + "ExchangedDocumentContext");
        Value(One(context, s_ram + "GuidelineSpecifiedDocumentContextParameter"), s_ram + "ID", invoice.SpecificationIdentifier, "SpecificationIdentifier", "BT-24");
        Value(One(context, s_ram + "BusinessProcessSpecifiedDocumentContextParameter"), s_ram + "ID", invoice.BusinessProcessType, "BusinessProcessType", "BT-23");
        Omitted(context, s_ram + "TestIndicator");

        var header = One(root, s_rsm + "ExchangedDocument");
        Value(header, s_ram + "ID", invoice.Number, "Number", "BT-1");
        Value(header, s_ram + "TypeCode", invoice.TypeCode, "TypeCode", "BT-3");
        Value(One(header, s_ram + "IssueDateTime"), s_udt + "DateTimeString", invoice.IssueDate, "IssueDate", "BT-2");
        Omitted(header, s_ram + "Name");
        Repeated(header?.Elements(s_ram + "IncludedNote") ?? [], invoice.Notes, "Notes", "BG-1", (element, note, path) =>
        {
            Value(element, s_ram + "Content", note.Text, path + ".Text", "BT-22");
            Value(element, s_ram + "SubjectCode", note.SubjectCode, path + ".SubjectCode", "BT-21");
            Omitted(element, s_ram + "ContentCode");
        });

        var transaction = One(root, s_rsm + "SupplyChainTradeTransaction");
        Repeated(transaction?.Elements(s_ram + "IncludedSupplyChainTradeLineItem") ?? [], invoice.Lines, "Lines", "BG-25", CiiLine);
        var agreement = One(transaction, s_ram + "ApplicableHeaderTradeAgreement");
        CiiParty(One(agreement, s_ram + "SellerTradeParty", new("Seller", "BG-4")), invoice.Seller, seller: true);
        CiiParty(One(agreement, s_ram + "BuyerTradeParty", new("Buyer", "BG-7")), invoice.Buyer, seller: false);
        Value(agreement, s_ram + "BuyerReference", invoice.BuyerReference, "BuyerReference", "BT-10");
        var project = One(agreement, s_ram + "SpecifiedProcuringProject");
        Value(project, s_ram + "ID", invoice.Project?.Id, "Project.Id", "BT-11");
        Value(project, s_ram + "Name", invoice.Project?.Name, "Project.Name", null);
        DocumentDescriptions(agreement?.Elements(s_ram + "AdditionalReferencedDocument") ?? []);
        Order("ContractReferencedDocument", invoice.ContractReference, "ContractReference", "BT-12");
        Order("SellerOrderReferencedDocument", invoice.SalesOrderReference, "SalesOrderReference", "BT-14");
        Order("BuyerOrderReferencedDocument", invoice.PurchaseOrderReference, "PurchaseOrderReference", "BT-13");

        var delivery = One(transaction, s_ram + "ApplicableHeaderTradeDelivery", new("Delivery", "BG-13"));
        var ship = One(delivery, s_ram + "ShipToTradeParty", new("Delivery", "BG-13"));
        Value(ship, s_ram + "Name", invoice.Delivery?.Name, "Delivery.Name", "BT-70");
        var ids = (ship?.Elements(s_ram + "ID") ?? []).Concat(ship?.Elements(s_ram + "GlobalID") ?? []);
        var location = Values(ids, invoice.Delivery?.LocationIdentifier?.Value, new("Delivery.LocationIdentifier.Value", "BT-71"), first: true);
        Attribute(location, "schemeID", invoice.Delivery?.LocationIdentifier?.SchemeId, new("Delivery.LocationIdentifier.SchemeId", "BT-71"));
        Address(One(ship, s_ram + "PostalTradeAddress"), invoice.Delivery?.Address, "Delivery.Address", 75, "BT-165");
        Omitted(ship, s_ram + "DefinedTradeContact");
        Value(One(delivery, s_ram + "DespatchAdviceReferencedDocument"), s_ram + "IssuerAssignedID", invoice.DespatchAdviceReference, "DespatchAdviceReference", "BT-16");
        Value(One(delivery, s_ram + "ReceivingAdviceReferencedDocument"), s_ram + "IssuerAssignedID", invoice.ReceivingAdviceReference, "ReceivingAdviceReference", "BT-15");
        var actual = One(delivery, s_ram + "ActualDeliverySupplyChainEvent");
        Value(One(actual, s_ram + "OccurrenceDateTime"), s_udt + "DateTimeString", invoice.Delivery?.ActualDeliveryDate, "Delivery.ActualDeliveryDate", "BT-72");
        Omitted(delivery, s_ram + "DeliveryNoteReferencedDocument");
        Omitted(delivery, s_ram + "UltimateShipToTradeParty");
        CiiSettlement(One(transaction, s_ram + "ApplicableHeaderTradeSettlement"));

        void Order(string name, string? value, string path, string term)
        {
            var order = One(agreement, s_ram + name, new(path, term));
            Value(order, s_ram + "IssuerAssignedID", value, path, term);
            Omitted(order, s_ram + "FormattedIssueDateTime");
        }
    }

    // A supporting document is not assessed, but the reader is known to keep only its last description.
    private void DocumentDescriptions(IEnumerable<XElement> documents)
    {
        string? Last(XElement document, string name) => document.Elements(s_ram + name).LastOrDefault()?.Value.Trim();
        var supporting = documents
            .Where(d => SupportingDocumentReader.IsSupporting(Last(d, "TypeCode"), Last(d, "IssuerAssignedID"), cii: true))
            .ToArray();
        if (supporting.Length != invoice.SupportingDocuments.Count)
        {
            return;
        }

        for (var i = 0; i < supporting.Length; i++)
        {
            var names = supporting[i].Elements(s_ram + "Name").ToArray();
            if (names.Length > 1)
            {
                UnassessedGroup(supporting[i]);
                Discarded(names[..^1], invoice.SupportingDocuments[i].Description, new(At("SupportingDocuments", i) + ".Description", "BT-123"));
            }
        }
    }

    private void CiiParty(XElement? element, Party party, bool seller)
    {
        var path = seller ? "Seller" : "Buyer";
        PartyIdentifiers((element?.Elements(s_ram + "ID") ?? []).Concat(element?.Elements(s_ram + "GlobalID") ?? []), party, path, seller ? "BT-29" : "BT-46");
        Value(element, s_ram + "Name", party.Name, path + ".Name", seller ? "BT-27" : "BT-44");
        Value(element, s_ram + "Description", party.AdditionalLegalInformation, path + ".AdditionalLegalInformation", seller ? "BT-33" : null);
        IdentifierValue(One(element, s_ram + "URIUniversalCommunication"), s_ram + "URIID", party.ElectronicAddress, path + ".ElectronicAddress", seller ? "BT-34" : "BT-49");
        var organization = One(element, s_ram + "SpecifiedLegalOrganization");
        IdentifierValue(organization, s_ram + "ID", party.LegalRegistrationIdentifier, path + ".LegalRegistrationIdentifier", seller ? "BT-30" : "BT-47");
        Value(organization, s_ram + "TradingBusinessName", party.TradingName, path + ".TradingName", seller ? "BT-28" : "BT-45");
        Address(One(element, s_ram + "PostalTradeAddress"), party.Address, path + ".Address", seller ? 35 : 50, seller ? "BT-162" : "BT-163");
        var contact = One(element, s_ram + "DefinedTradeContact", new(path + ".Contact", seller ? "BG-6" : "BG-9"));
        Value(contact, s_ram + "PersonName", party.Contact?.Name, path + ".Contact.Name", seller ? "BT-41" : "BT-56");
        Value(contact, s_ram + "DepartmentName", party.Contact?.DepartmentName, path + ".Contact.DepartmentName", seller ? "BT-41" : "BT-56");
        Value(One(contact, s_ram + "TelephoneUniversalCommunication"), s_ram + "CompleteNumber", party.Contact?.Telephone, path + ".Contact.Telephone", seller ? "BT-42" : "BT-57");
        Value(One(contact, s_ram + "EmailURIUniversalCommunication"), s_ram + "URIID", party.Contact?.Email, path + ".Contact.Email", seller ? "BT-43" : "BT-58");
        var registrations = element?.Elements(s_ram + "SpecifiedTaxRegistration") ?? [];
        foreach (var registration in registrations)
        {
            Group(registration);
        }

        foreach (var scheme in new[] { "VA", "FC" })
        {
            var vat = scheme == "VA";
            var field = vat ? new InvoiceField(path + ".VatIdentifier", seller ? "BT-31" : "BT-48")
                : new InvoiceField(path + ".TaxRegistrationIdentifier", seller ? "BT-32" : null);
            var ids = registrations.Elements(s_ram + "ID").Where(x => x.Attribute("schemeID")?.Value == scheme);
            var source = Values(ids, vat ? party.VatIdentifier : party.TaxRegistrationIdentifier, field);
            Attribute(source, "schemeID", scheme, field);
        }
    }

    private void CiiSettlement(XElement? settlement)
    {
        Value(settlement, s_ram + "InvoiceCurrencyCode", invoice.CurrencyCode, "CurrencyCode", "BT-5");
        Value(settlement, s_ram + "TaxCurrencyCode", invoice.VatAccountingCurrencyCode, "VatAccountingCurrencyCode", "BT-6");
        Omitted(settlement, s_ram + "SpecifiedAdvancePayment");
        Omitted(settlement, s_ram + "InvoiceeTradeParty");
        Adjustments(settlement);
        PeriodFields(One(settlement, s_ram + "BillingSpecifiedPeriod"), invoice.InvoicingPeriod);
        Value(One(settlement, s_ram + "ReceivableSpecifiedTradeAccountingAccount"), s_ram + "ID", invoice.BuyerAccountingReference, "BuyerAccountingReference", "BT-19");
        var payment = invoice.PaymentInstructions;
        Value(settlement, s_ram + "PaymentReference", payment?.RemittanceInformation, "PaymentInstructions.RemittanceInformation", "BT-83");
        var means = settlement?.Elements(s_ram + "SpecifiedTradeSettlementPaymentMeans") ?? [];
        foreach (var method in means)
        {
            Group(method, new("PaymentInstructions", "BG-16"));
        }

        // A payment method keeps its last Information. Only the first method supplies BT-81/82.
        void FirstMethodValue(string name, string? value, InvoiceField field)
        {
            Value(means.FirstOrDefault(), s_ram + name, value, field.Path, field.Term);
            foreach (var other in means.Skip(1).Elements(s_ram + name))
            {
                _assessed[other] = new(field, value is null ? ImportEffect.Omitted : ImportEffect.Collapsed);
            }
        }

        FirstMethodValue("TypeCode", payment?.TypeCode, new("PaymentInstructions.TypeCode", "BT-81"));
        FirstMethodValue("Information", payment?.TypeText, new("PaymentInstructions.TypeText", "BT-82"));
        Repeated(means.Elements(s_ram + "PayeePartyCreditorFinancialAccount"), payment?.CreditTransfers ?? [],
            "PaymentInstructions.CreditTransfers", "BG-17", (element, account, path) =>
            {
                Value(element, s_ram + "IBANID", account.Iban, path + ".Iban", "BT-84");
                Value(element, s_ram + "ProprietaryID", account.ProprietaryId, path + ".ProprietaryId", "BT-84");
                Value(One(element.Parent, s_ram + "PayeeSpecifiedCreditorFinancialInstitution"), s_ram + "BICID", account.ServiceProviderIdentifier, path + ".ServiceProviderIdentifier", "BT-86");
                Value(element, s_ram + "AccountName", account.AccountName, path + ".AccountName", "BT-85");
            });

        PaymentTerms(settlement?.Elements(s_ram + "SpecifiedTradePaymentTerms").ToArray() ?? []);
        var taxes = settlement?.Elements(s_ram + "ApplicableTradeTax") ?? [];
        Values(taxes.Elements(s_ram + "DueDateTypeCode"), invoice.VatPointDateCode, new("VatPointDateCode", "BT-8"), first: true);
        var points = taxes.Elements(s_ram + "TaxPointDate");
        foreach (var point in points)
        {
            Group(point);
        }

        Values(points.Elements(s_udt + "DateString"), invoice.VatPointDate, new("VatPointDate", "BT-7"), first: true);
        Repeated(taxes, invoice.VatBreakdown, "VatBreakdown", "BG-23", Breakdown);
        var totals = One(settlement, s_ram + "SpecifiedTradeSettlementHeaderMonetarySummation", new("Totals", "BG-22"));
        Totals(totals);
        TaxAmounts(totals?.Elements(s_ram + "TaxTotalAmount") ?? []);
        Repeated(settlement?.Elements(s_ram + "InvoiceReferencedDocument") ?? [], invoice.PrecedingInvoices, "PrecedingInvoices", "BG-3", (element, preceding, path) =>
        {
            Value(element, s_ram + "IssuerAssignedID", preceding.Number, path + ".Number", "BT-25");
            Value(One(element, s_ram + "FormattedIssueDateTime"), s_qdt + "DateTimeString", preceding.IssueDate, path + ".IssueDate", "BT-26");
        });
    }

    // The reader takes BT-9 and BT-20 from the net term wherever it stands, or leaves them out when no term is unique.
    private void PaymentTerms(XElement[] terms)
    {
        var text = new InvoiceField("PaymentTerms", "BT-20");
        var due = new InvoiceField("PaymentDueDate", "BT-9");
        XElement[] Descriptions(XElement term) => [.. term.Elements(s_ram + "Description")];
        XElement[] Dates(XElement term) => [.. term.Elements(s_ram + "DueDateDateTime").Elements(s_udt + "DateTimeString")];
        var net = terms.LastOrDefault(t => Same(Descriptions(t).LastOrDefault()?.Value, invoice.PaymentTerms)
            && Same(Dates(t).LastOrDefault()?.Value, invoice.PaymentDueDate)) ?? terms.LastOrDefault();

        foreach (var term in terms)
        {
            Group(term);
            Omitted(term, s_ram + "ApplicableTradePaymentDiscountTerms", text);
            foreach (var date in term.Elements(s_ram + "DueDateDateTime"))
            {
                Group(date);
            }

            if (term == net)
            {
                Values(Descriptions(term), invoice.PaymentTerms, text);
                Values(Dates(term), invoice.PaymentDueDate, due);
            }
            else
            {
                Discarded(Descriptions(term), invoice.PaymentTerms, text);
                Discarded(Dates(term), invoice.PaymentDueDate, due);
            }
        }

        // The reader keeps the last mandate reference of all terms.
        Values(terms.Elements(s_ram + "DirectDebitMandateID"), invoice.PaymentInstructions?.DirectDebit?.MandateReference,
            new("PaymentInstructions.DirectDebit.MandateReference", "BT-89"));
    }

    private void Discarded(XElement[] elements, object? value, InvoiceField field)
    {
        foreach (var element in elements)
        {
            _assessed[element] = new(field, value is null ? ImportEffect.Omitted : ImportEffect.Collapsed);
        }
    }

    private void CiiLine(XElement element, InvoiceLine line, string path)
    {
        var document = One(element, s_ram + "AssociatedDocumentLineDocument");
        Value(document, s_ram + "LineID", line.Id, path + ".Id", "BT-126");
        Value(document, s_ram + "ParentLineID", line.ParentLineId, path + ".ParentLineId", "BT-X-304");
        Value(document, s_ram + "LineStatusReasonCode", line.SubtypeCode, path + ".SubtypeCode", "BT-X-8");
        var note = One(document, s_ram + "IncludedNote", new(path + ".Note", "BT-127"));
        Value(note, s_ram + "Content", line.Note, path + ".Note", "BT-127");
        Omitted(note, s_ram + "SubjectCode");
        var item = One(element, s_ram + "SpecifiedTradeProduct", new(path + ".Item", "BG-31"));
        ItemFields(item, line.Item, path + ".Item");
        Value(item, s_ram + "Name", line.Item.Name, path + ".Item.Name", "BT-153");
        Value(item, s_ram + "Description", line.Item.Description, path + ".Item.Description", "BT-154");
        var agreement = One(element, s_ram + "SpecifiedLineTradeAgreement");
        var order = One(agreement, s_ram + "BuyerOrderReferencedDocument");
        Value(order, s_ram + "LineID", line.PurchaseOrderLineReference, path + ".PurchaseOrderLineReference", "BT-132");
        Omitted(order, s_ram + "IssuerAssignedID");
        Omitted(order, s_ram + "FormattedIssueDateTime");
        // A typed price can be a variation, not a second occurrence of the applied price.
        var gross = agreement?.Elements(s_ram + "GrossPriceProductTradePrice").FirstOrDefault(p => p.Element(s_ram + "TypeCode") is null);
        if (gross is not null)
        {
            Group(gross, new(path + ".Price", "BG-29"));
            Value(gross, s_ram + "ChargeAmount", line.Price.GrossPrice, path + ".Price.GrossPrice", "BT-148");
            var basis = Value(gross, s_ram + "BasisQuantity", line.Price.BaseQuantity, path + ".Price.BaseQuantity", "BT-149");
            Attribute(basis, "unitCode", line.Price.BaseQuantityUnitCode, new(path + ".Price.BaseQuantityUnitCode", "BT-150"));
            if (line.Price.PriceDiscount is not null && gross.Elements(s_ram + "AppliedTradeAllowanceCharge").Count() == 1)
            {
                var discount = One(gross, s_ram + "AppliedTradeAllowanceCharge");
                Value(discount, s_ram + "ActualAmount", line.Price.PriceDiscount, path + ".Price.PriceDiscount", "BT-147");
                Value(One(discount, s_ram + "ChargeIndicator"), s_udt + "Indicator", false, path + ".Price.PriceDiscount", "BT-147");
            }
        }

        var net = agreement?.Elements(s_ram + "NetPriceProductTradePrice").FirstOrDefault(p => p.Element(s_ram + "TypeCode") is null);
        if (net is not null)
        {
            Group(net, new(path + ".Price", "BG-29"));
            Value(net, s_ram + "ChargeAmount", line.Price.NetPrice, path + ".Price.NetPrice", "BT-146");
            var basis = Value(net, s_ram + "BasisQuantity", line.Price.BaseQuantity, path + ".Price.BaseQuantity", "BT-149");
            Attribute(basis, "unitCode", line.Price.BaseQuantityUnitCode, new(path + ".Price.BaseQuantityUnitCode", "BT-150"));
        }

        var delivery = One(element, s_ram + "SpecifiedLineTradeDelivery");
        var quantity = Value(delivery, s_ram + "BilledQuantity", line.Quantity, path + ".Quantity", "BT-129");
        Attribute(quantity, "unitCode", line.UnitCode, new(path + ".UnitCode", "BT-130"));
        foreach (var name in new[] { "ShipToTradeParty", "UltimateShipToTradeParty", "ActualDeliverySupplyChainEvent", "PackageQuantity",
            "ChargeFreeQuantity", "PerPackageUnitQuantity", "DeliveryNoteReferencedDocument", "DespatchAdviceReferencedDocument", "ReceivingAdviceReferencedDocument" })
        {
            Omitted(delivery, s_ram + name);
        }

        var settlement = One(element, s_ram + "SpecifiedLineTradeSettlement");
        Adjustments(settlement, line, path);
        PeriodFields(One(settlement, s_ram + "BillingSpecifiedPeriod"), line.Period, path);
        Value(One(settlement, s_ram + "ReceivableSpecifiedTradeAccountingAccount"), s_ram + "ID", line.BuyerAccountingReference, path + ".BuyerAccountingReference", "BT-133");
        var tax = One(settlement, s_ram + "ApplicableTradeTax", new(path, "BG-30"));
        Tax(tax, line.VatCategoryCode, line.VatRate, path, line: true);
        // The reader takes a line's exemption reason in EXTENDED only (BT-X-96, BT-X-97). Other profiles have no term for
        // it, so the finding names the line VAT information. The reason of the VAT breakdown (BT-120) is a separate value.
        var extended = InvoiceProfiles.Extended.Matches(invoice.SpecificationIdentifier);
        InvoiceField Exemption(string property, string term) => extended ? new(path + "." + property, term) : new(path, "BG-30");
        Values(tax?.Elements(s_ram + "ExemptionReason") ?? [], line.VatExemptionReason, Exemption("VatExemptionReason", "BT-X-96"));
        Values(tax?.Elements(s_ram + "ExemptionReasonCode") ?? [], line.VatExemptionReasonCode, Exemption("VatExemptionReasonCode", "BT-X-97"));
        Omitted(tax, s_ram + "DueDateTypeCode");
        Omitted(settlement, s_ram + "InvoiceReferencedDocument");
        var totals = One(settlement, s_ram + "SpecifiedTradeSettlementLineMonetarySummation");
        Value(totals, s_ram + "LineTotalAmount", line.NetAmount, path + ".NetAmount", "BT-131");
        Value(totals, s_ram + "GrandTotalAmount", line.AmountIncludingVat, path + ".AmountIncludingVat", "BT-X-330");
        Omitted(totals, s_ram + "TotalAllowanceChargeAmount");
    }
}
