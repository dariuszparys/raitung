using System.Runtime.CompilerServices;
using Raitung.CodeLists;
using Raitung.Ubl.Internal;
using Raitung.XRechnung;

namespace Raitung.Ubl;

public static partial class UblWriter
{
    /// <summary>Previews known changes and structural write failures for UBL Invoice or CreditNote.</summary>
    /// <param name="invoice">The model that would be passed to <see cref="ToBytes"/>.</param>
    /// <returns>Predictions for the selected binding, without writing XML or recalculating amounts.</returns>
    /// <remarks>Checks contact and project names, account classification, discounts, selected empty fields,
    /// extensions, specification identifiers that exist only in CII and the writer's structural requirements. Does not check validity, arbitrary text or XML
    /// characters. If writing is blocked, other predictions describe the individual fields in isolation.</remarks>
    /// <exception cref="InvalidOperationException">The line hierarchy exceeds 256 levels or the available stack.</exception>
    public static InvoiceExportReport Preview(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new Previewer(invoice).Inspect();
    }

    /// <summary>Returns a copy without the values that <see cref="ToBytes"/> refuses because UBL has no place for them.</summary>
    /// <param name="invoice">The invoice. It doesn't change.</param>
    /// <returns>The copy. No amount in it is recalculated, and its specification identifier (BT-24) stays.</returns>
    /// <remarks>
    /// <para>Call <see cref="Preview"/> first to see what will go: the findings with <see cref="ExportEffect.RejectedByWriter"/>.
    /// <c>GROUP</c> and <c>INFORMATION</c> lines go as a whole, because UBL would bill them. Price adjustments take the gross
    /// price with them, and the net price stays. Sub invoice lines (BG-DEX-01) stay only in an XRechnung extension invoice.</para>
    /// <para>What decides the amount due stays, and the writer still refuses it: logistics service charges, third party
    /// payments outside an XRechnung extension invoice, advance payments whose sum the paid amount (BT-113) doesn't cover and lines
    /// with an unknown subtype. The same applies to a creditor
    /// identifier of a missing payee and to invalid input, such as a price with both a
    /// discount and adjustments or a billed line without a net price. Validate the written XML, because a removed value can be one
    /// that a rule asks for.</para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The line hierarchy exceeds the available stack.</exception>
    public static Invoice WithoutRejectedValues(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return RejectedValues.Remove(invoice, new(Extended: false, Extended110: false, LineExemption: false, SubLines: CarriesSubLines(invoice), LoneDiscount: true));
    }

    // The writer selects a credit note by the type code, except for type 81 in the XRechnung extension.
    private static bool CarriesSubLines(Invoice invoice) =>
        invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier
        && (!UblDocumentTypes.IsCreditNote(invoice.TypeCode) || invoice.TypeCode.Trim() == "81");

    private sealed class Previewer(Invoice invoice)
    {
        private readonly List<ExportFinding> _findings = [];
        private readonly bool _extension = invoice.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier;

        private static string At(string path, int i) => FormattableString.Invariant($"{path}[{i}]");
        private void Omit(string path, string? term, string reason) => _findings.Add(new(ExportEffect.Omitted, new(path, term), reason));
        private void Normalize(string path, string? term, string target, string reason) =>
            _findings.Add(new(ExportEffect.Normalized, new(path, term), reason, new(target, term)));
        private void Invalid(string path, string? term, string reason) => _findings.Add(new(ExportEffect.InvalidInput, new(path, term), reason));
        private void Reject(string path, string term, string reason) => _findings.Add(new(ExportEffect.RejectedByWriter, new(path, term), reason));

        private void Extended(object? value, string path, string term)
        {
            if (value is not null)
            {
                Reject(path, term, "The UBL writer cannot represent this Factur-X EXTENDED term.");
            }
        }

        // CEN rules UBL-CR-600 and UBL-CR-601 ask for no exemption reason in cac:ClassifiedTaxCategory.
        private void LineExemption(string? value, string path, string term)
        {
            if (value is not null)
            {
                Reject(path, term, "The EN 16931 UBL binding has no VAT exemption reason on a line. Only the VAT breakdown (BT-120, BT-121) has one.");
            }
        }

        private void Blank(string? value, string path, string term)
        {
            if (value is not null && string.IsNullOrWhiteSpace(value))
            {
                Omit(path, term, "The writer treats blank text as absent.");
            }
        }

        public InvoiceExportReport Inspect()
        {
            var credit = UblDocumentTypes.IsCreditNote(invoice.TypeCode) && !(_extension && invoice.TypeCode.Trim() == "81");
            var allowExtension = _extension && !credit;
            if (invoice.Project is { } project)
            {
                if (string.IsNullOrWhiteSpace(project.Id))
                {
                    Omit("Project.Id", "BT-11", "The writer omits a blank project identifier. A credit note then cannot be read back.");
                    Omit("Project.Name", null, "UBL cannot carry the project name without an identifier.");
                }
                else
                {
                    if (project.Id.Contains('\r') || (credit && project.Id != project.Id.Trim()))
                    {
                        Normalize("Project.Id", "BT-11", "Project.Id", "XML normalizes line endings. A credit note also trims the document identifier.");
                    }

                    if (project.Name != ProjectReference.DefaultName)
                    {
                        Normalize("Project.Name", null, "Project.Name", "UBL carries only the project identifier. Reading restores the default name.");
                    }
                }
            }

            if (invoice.PurchaseOrderReference is { } order)
            {
                if (!string.IsNullOrWhiteSpace(invoice.SalesOrderReference) && (order.Trim() == NoPurchaseOrder || string.IsNullOrWhiteSpace(order)))
                {
                    Omit("PurchaseOrderReference", "BT-13", "The sales order makes the placeholder stand for an absent purchase order.");
                }
                else if (string.IsNullOrWhiteSpace(order))
                {
                    Normalize("PurchaseOrderReference", "BT-13", "PurchaseOrderReference", "The writer substitutes the purchase order placeholder.");
                }
            }

            for (var i = 0; i < invoice.PrecedingInvoices.Count; i++)
            {
                if (invoice.PrecedingInvoices[i].Number is null)
                {
                    Invalid(At("PrecedingInvoices", i) + ".Number", "BT-25", "UBL requires the preceding invoice number.");
                }
            }

            for (var i = 0; i < invoice.SupportingDocuments.Count; i++)
            {
                var document = invoice.SupportingDocuments[i];
                var path = At("SupportingDocuments", i);
                if (document.Reference is null)
                {
                    Invalid(path + ".Reference", "BT-122", "UBL requires a supporting document reference.");
                }

                if (document.Attachment?.Content.IsEmpty == true)
                {
                    Omit(path + ".Attachment", "BT-125", "An attachment without content is omitted with its metadata.");
                }
            }

            Party(invoice.Seller, "Seller", "BT-41", "BT-36");
            Party(invoice.Buyer, "Buyer", "BT-56", "BT-51");
            Payments(credit);
            for (var i = 0; i < invoice.ThirdPartyPayments.Count; i++)
            {
                var item = invoice.ThirdPartyPayments[i];
                var path = At("ThirdPartyPayments", i);
                if (!allowExtension)
                {
                    Reject(path, "BG-DEX-09", "Third party payments require an XRechnung extension UBL Invoice.");
                }
                else if (item.CurrencyCode is not null && item.Amount is null)
                {
                    Invalid(path + ".CurrencyCode", "BT-DEX-002", "A third party payment currency requires an amount.");
                }
                else if (item.CurrencyCode is { } currency)
                {
                    var value = currency.Trim();
                    if (value.Length == 0 || value == invoice.CurrencyCode.Trim())
                    {
                        Omit(path + ".CurrencyCode", "BT-DEX-002", "Blank currency is omitted and reading makes the invoice currency implicit.");
                    }
                    else if (value != currency)
                    {
                        Normalize(path + ".CurrencyCode", "BT-DEX-002", path + ".CurrencyCode", "The reader trims the currency code.");
                    }
                }
            }

            for (var i = 0; i < invoice.LogisticsServiceCharges.Count; i++)
            {
                Reject(At("LogisticsServiceCharges", i), "BG-X-42", "UBL cannot carry EXTENDED logistics charges.");
            }

            if (invoice.Payee is null && invoice.PaymentInstructions?.DirectDebit is { CreditorIdentifierParty: CreditorIdentifierParty.Payee } debit
                && !string.IsNullOrWhiteSpace(debit.CreditorIdentifier))
            {
                Reject("PaymentInstructions.DirectDebit.CreditorIdentifierParty", "BT-90", "The creditor identifier belongs to the payee, but the invoice has no payee.");
            }

            if (invoice.Invoicee is not null)
            {
                Reject("Invoicee", "BG-X-36", "UBL has no invoicee of its own. The writer never puts one party in the place of another.");
            }

            if (invoice.Payer is not null)
            {
                Reject("Payer", "BG-X-73", "UBL has no payer of its own. The writer never puts one party in the place of another.");
            }

            if (invoice.Quotation is not null)
            {
                Reject("Quotation", "BG-X-61", "The UBL binding of EN 16931 has no quotation reference.");
            }

            Blank(invoice.InvoicedObjectIdentifier?.Value, "InvoicedObjectIdentifier", "BT-18");
            for (var i = 0; i < invoice.AdditionalInvoicedObjectIdentifiers.Count; i++)
            {
                AdditionalObject(invoice.AdditionalInvoicedObjectIdentifiers[i], At("AdditionalInvoicedObjectIdentifiers", i), "BT-18");
            }

            if (string.IsNullOrWhiteSpace(invoice.InvoicedObjectIdentifier?.Value))
            {
                Promoted([.. invoice.AdditionalInvoicedObjectIdentifiers], "AdditionalInvoicedObjectIdentifiers", "InvoicedObjectIdentifier", "BT-18");
            }

            if (invoice.CurrencyExchange is not null)
            {
                Reject("CurrencyExchange", "BG-X-41", "The UBL binding of EN 16931 has no exchange rate.");
            }

            if (invoice.InvoiceIssuerReference is not null)
            {
                Reject("InvoiceIssuerReference", "BT-X-204", "UBL has no place for the reference of the issuer. It is not the remittance information (BT-83).");
            }

            if (invoice.Payee?.Details is not null)
            {
                Reject("Payee.Details", "BG-10", "The UBL binding has no place for the EXTENDED details of the payee.");
            }

            if (invoice.Delivery?.Details is not null)
            {
                Reject("Delivery.Details", "BG-13", "The UBL binding has no place for the EXTENDED details of the delivery party.");
            }

            for (var i = 0; i < invoice.AdvancePayments.Count; i++)
            {
                Reject(At("AdvancePayments", i), "BG-X-45", "UBL cannot carry EXTENDED advance payments. The paid amount (BT-113) remains.");
            }

            Adjustments(invoice.Allowances, charge: false);
            Adjustments(invoice.Charges, charge: true);
            VatAndTotals();
            for (var i = 0; i < invoice.Lines.Count; i++)
            {
                Line(invoice.Lines[i], At("Lines", i), allowExtension, 1);
            }

            // The writer accepts every identifier, but the other Factur-X profiles are defined for CII only.
            if (InvoiceProfiles.Find(invoice.SpecificationIdentifier) is { } profile
                && profile != InvoiceProfiles.En16931 && profile != InvoiceProfiles.XRechnung)
            {
                _findings.Add(new(ExportEffect.UnsupportedByProfile, new("SpecificationIdentifier", "BT-24"),
                    $"The profile {profile.Name} exists only in CII. Select EN 16931 or XRechnung for UBL."));
            }

            return new(invoice.SpecificationIdentifier, _findings.ToValueList());
        }

        private void Party(Party party, string path, string term, string secondLineTerm)
        {
            Blank(party.Address?.Line2, path + ".Address.Line2", secondLineTerm);
            var scheme = path + ".TaxRegistrationSchemeId";
            if (!string.IsNullOrWhiteSpace(party.TaxRegistrationIdentifier) && string.Equals(party.TaxRegistrationSchemeId?.Trim(), VatScheme, StringComparison.OrdinalIgnoreCase))
            {
                Invalid(scheme, TaxRegistrationTerm(path), "A tax registration with the scheme VAT would be read as the VAT identifier.");
            }
            else
            {
                Label(party.TaxRegistrationSchemeId, TaxRegistrationScheme, party.TaxRegistrationIdentifier, scheme, TaxRegistrationTerm(path));
            }

            if (party.Contact is not { } contact)
            {
                return;
            }

            var name = path + ".Contact.Name";
            var department = path + ".Contact.DepartmentName";
            if (!string.IsNullOrWhiteSpace(contact.DepartmentName) && string.IsNullOrWhiteSpace(contact.Name))
            {
                Normalize(department, term, name, "The contact department becomes the contact name.");
            }
            else
            {
                Blank(contact.Name, name, term);
                if (!string.IsNullOrWhiteSpace(contact.Name) && contact.Name.Contains('\r'))
                {
                    Normalize(name, term, name, "XML normalizes line endings in the contact name.");
                }

                if (contact.DepartmentName is not null)
                {
                    Omit(department, term, "UBL has only one contact name and no separate department.");
                }
            }
        }

        private static string? TaxRegistrationTerm(string path) => path == "Seller" ? "BT-32" : null;

        // A code beside an identifier. Without the identifier the writer leaves out both.
        private void Label(string? code, string implied, string? identifier, string path, string? term)
        {
            if (code is not null && string.IsNullOrWhiteSpace(identifier))
            {
                Omit(path, term, "The code is only written with its identifier.");
            }
            else if (string.Equals(code?.Trim(), implied, StringComparison.OrdinalIgnoreCase))
            {
                Omit(path, term, "Reading makes the usual code implicit.");
            }
            else if (code is not null && code.Trim().Contains('\r'))
            {
                Normalize(path, term, path, "The reader trims the code, and XML normalizes its line endings.");
            }
            else
            {
                Qualifier(code, implied, path, term, "Reading makes the usual code implicit.");
            }
        }

        private void Payments(bool credit)
        {
            var payment = invoice.PaymentInstructions;
            var needsCode = payment is not null && (payment.CreditTransfers.Count > 0 || payment.Card is not null ||
                payment.DirectDebit?.MandateReference is not null || payment.DirectDebit?.DebitedAccountIdentifier is not null ||
                payment.RemittanceInformation is not null || payment.TypeText is not null);
            if (payment?.TypeCode is null && (needsCode || (credit && invoice.PaymentDueDate is not null)))
            {
                Invalid("PaymentInstructions.TypeCode", "BT-81", "UBL requires a payment means code for payment details or a credit note due date.");
            }

            if (payment is null)
            {
                return;
            }

            Label(payment.Card?.NetworkId, UnknownCardNetwork, payment.Card?.PrimaryAccountNumber, "PaymentInstructions.Card.NetworkId", "BG-18");
            if (payment.Card is { } card && string.IsNullOrWhiteSpace(card.PrimaryAccountNumber) && !string.IsNullOrWhiteSpace(card.HolderName))
            {
                Invalid("PaymentInstructions.Card.PrimaryAccountNumber", "BT-87", "UBL requires the number of a payment card with a holder name.");
            }

            var returned = 0;
            for (var i = 0; i < payment.CreditTransfers.Count; i++)
            {
                var transfer = payment.CreditTransfers[i];
                var path = At("PaymentInstructions.CreditTransfers", i);
                if (transfer.Iban is not null && transfer.ProprietaryId is not null)
                {
                    Invalid(path + ".ProprietaryId", "BT-84", "Specify either an IBAN or a proprietary account identifier. UBL has one slot.");
                    continue;
                }

                var identifier = transfer.Iban ?? transfer.ProprietaryId;
                var source = path + (transfer.Iban is null ? ".ProprietaryId" : ".Iban");
                Blank(transfer.ServiceProviderIdentifier, path + ".ServiceProviderIdentifier", "BT-86");
                Blank(transfer.AccountName, path + ".AccountName", "BT-85");
                if (string.IsNullOrWhiteSpace(identifier))
                {
                    Blank(identifier, source, "BT-84");
                    if (string.IsNullOrWhiteSpace(transfer.ServiceProviderIdentifier) && string.IsNullOrWhiteSpace(transfer.AccountName))
                    {
                        continue;
                    }
                }
                else
                {
                    var value = identifier.Trim();
                    var iban = UblFormat.LooksLikeIban(value);
                    if (iban != (transfer.Iban is not null) || value != identifier || value.Contains('\r'))
                    {
                        var target = At("PaymentInstructions.CreditTransfers", returned) + (iban ? ".Iban" : ".ProprietaryId");
                        Normalize(source, "BT-84", target, "XML normalizes line endings. The reader trims and classifies the account identifier by its form.");
                    }
                }

                returned++;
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
                    Invalid(path + ".Amount", charge ? "BT-99" : "BT-92", MissingAdjustmentAmount);
                }

                Extended(item.AmountIncludingVat, path + ".AmountIncludingVat", charge ? "BT-X-628" : "BT-X-627");
                Extended(item.NonVatTaxCode, path + ".NonVatTaxCode", "BT-177");
                Extended(item.VatExemptionReason, path + ".VatExemptionReason", charge ? "BT-175" : "BT-173");
                Extended(item.VatExemptionReasonCode, path + ".VatExemptionReasonCode", charge ? "BT-176" : "BT-174");
            }
        }

        private void VatAndTotals()
        {
            var totals = invoice.Totals;
            if (totals.LineNetTotal is null)
            {
                Invalid("Totals.LineNetTotal", "BT-106", "UBL requires a line net total.");
            }

            if (totals.VatTotal is null && invoice.VatBreakdown.Count != 0)
            {
                Invalid("Totals.VatTotal", "BT-110", "A VAT breakdown requires an invoice VAT amount.");
            }

            if (totals.VatTotalInAccountingCurrency is not null && invoice.VatAccountingCurrencyCode is null)
            {
                Invalid("VatAccountingCurrencyCode", "BT-6", "An accounting VAT total requires its currency code.");
            }

            for (var i = 0; i < invoice.VatBreakdown.Count; i++)
            {
                var item = invoice.VatBreakdown[i];
                var path = At("VatBreakdown", i);
                if (item.TaxAmount is null)
                {
                    Invalid(path + ".TaxAmount", "BT-117", "UBL requires a tax amount in each VAT group.");
                }

                Extended(item.TaxableAmountIncludingVat, path + ".TaxableAmountIncludingVat", "BT-X-629");
            }
        }

        private void Objects(InvoiceLineBase line, string path)
        {
            var single = !string.IsNullOrWhiteSpace(line.ObjectIdentifier?.Value);
            Blank(line.ObjectIdentifier?.Value, path + ".ObjectIdentifier", "BT-128");
            if (single)
            {
                Role(line.ObjectTypeCode, path + ".ObjectTypeCode");
            }
            else if (line.ObjectTypeCode != ReferencedDocumentTypeCodes.InvoicedObject)
            {
                Omit(path + ".ObjectTypeCode", "BT-128", "The type code is omitted without an object identifier.");
            }

            for (var i = 0; i < line.AdditionalObjects.Count; i++)
            {
                var other = line.AdditionalObjects[i];
                var place = At(path + ".AdditionalObjects", i);
                AdditionalObject(other.Identifier, place + ".Identifier", "BT-128");
                if (!string.IsNullOrWhiteSpace(other.Identifier.Value))
                {
                    Role(other.TypeCode, place + ".TypeCode");
                }
            }

            if (!single)
            {
                Promoted([.. line.AdditionalObjects.Select(o => o.Identifier)], path + ".AdditionalObjects", path + ".ObjectIdentifier", "BT-128");
            }
        }

        // CEN rules UBL-SR-04 and UBL-SR-52 permit one object on the invoice and one on a line.
        private void AdditionalObject(Identifier id, string path, string term)
        {
            if (string.IsNullOrWhiteSpace(id.Value))
            {
                Omit(path, term, "An identifier without content is omitted with its scheme. Those after it move up.");
                return;
            }

            if (id.Value != id.Value.Trim() || (id.SchemeId is { } scheme && scheme != scheme.Trim()))
            {
                Normalize(path, term, path, "Reading trims the value.");
            }

            Unsupported(path, term, "The UBL binding of EN 16931 permits one object reference here. The writer still writes this one.");
        }

        private void Role(string code, string path)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                Normalize(path, "BT-128", path, "Reading takes a reference without a type code as an invoiced object (130).");
            }
            else if (code != code.Trim())
            {
                Normalize(path, "BT-128", path, "Reading trims the value.");
            }

            if (!string.IsNullOrWhiteSpace(code) && code.Trim() != ReferencedDocumentTypeCodes.InvoicedObject)
            {
                Unsupported(path, "BT-128", "The UBL binding of EN 16931 uses the type code 130 here. The writer still writes this one.");
            }
        }

        // Without a single reference of its own, the first object is what the reader finds in its place.
        private void Promoted(List<Identifier> others, string path, string target, string term)
        {
            var first = others.FindIndex(id => !string.IsNullOrWhiteSpace(id.Value));
            if (first >= 0)
            {
                Normalize(At(path, first), term, target, "Reading takes the first object as the single reference. Those after it move up.");
            }
        }

        private void Unsupported(string path, string term, string reason) =>
            _findings.Add(new(ExportEffect.UnsupportedByProfile, new(path, term), reason));

        private void Line(InvoiceLineBase line, string path, bool allowExtension, int depth)
        {
            var billed = line is not InvoiceLine { SubtypeCode: LineSubtypeCodes.Group or LineSubtypeCodes.Information };
            foreach (var (property, term) in MissingValues(line))
            {
                _findings.Add(new(billed ? ExportEffect.InvalidInput : ExportEffect.RejectedByWriter, new($"{path}.{property}", term), MissingValue));
            }

            Objects(line, path);
            Blank(line.Item.Description, path + ".Item.Description", "BT-154");
            Blank(line.Item.SellerIdentifier, path + ".Item.SellerIdentifier", "BT-155");
            Blank(line.Item.BuyerIdentifier, path + ".Item.BuyerIdentifier", "BT-156");
            for (var i = 0; i < line.Item.Properties.Count; i++)
            {
                var property = line.Item.Properties[i];
                var place = At(path + ".Item.Properties", i);
                if (string.IsNullOrWhiteSpace(property.Name) || string.IsNullOrWhiteSpace(property.Value))
                {
                    Omit(place, "BG-32", "An attribute without a name or a value is incomplete in the output, and reading it can drop it.");
                }

                Extended(property.TypeCode, place + ".TypeCode", "BT-X-11");
                Extended(property.TypeCodeListId, place + ".TypeCodeListId", "BT-X-11-1");
                Extended(property.Measure, place + ".Measure", "BT-X-12");
                Extended(property.MeasureUnitCode, place + ".MeasureUnitCode", "BT-X-12-0");
            }

            for (var i = 0; i < line.Item.Instances.Count; i++)
            {
                Reject(At(path + ".Item.Instances", i), "BG-X-84", "The UBL binding of EN 16931 has no batch or serial number of an item.");
            }

            for (var i = 0; i < line.Item.Components.Count; i++)
            {
                Reject(At(path + ".Item.Components", i), "BG-X-1", "The UBL binding of EN 16931 has no components. The writer never turns them into lines or text.");
            }

            if (line is InvoiceLine detail)
            {
                Extended(detail.Quotation, path + ".Quotation", "BG-X-47");
                Extended(detail.ParentLineId, path + ".ParentLineId", "BT-X-304");
                Extended(detail.SubtypeCode, path + ".SubtypeCode", "BT-X-8");
                Extended(detail.AmountIncludingVat, path + ".AmountIncludingVat", "BT-X-330");
                LineExemption(detail.VatExemptionReason, path + ".VatExemptionReason", "BT-X-96");
                LineExemption(detail.VatExemptionReasonCode, path + ".VatExemptionReasonCode", "BT-X-97");
                Price(detail.Price, path + ".Price");
            }
            else if (line is SubInvoiceLine sub)
            {
                if (sub.Quantity is null && sub.UnitCode is not null)
                {
                    Invalid(path + ".UnitCode", "BT-130", "A quantity unit requires a quantity.");
                }

                Qualifier(sub.NetAmountCurrencyCode, invoice.CurrencyCode, path + ".NetAmountCurrencyCode", "BT-131",
                    "Reading makes the invoice currency implicit.");
                Qualifier(sub.TaxSchemeId, VatScheme, path + ".TaxSchemeId", "BG-30", "Reading makes the tax scheme VAT implicit.");
                if (sub.Price is not null || string.IsNullOrWhiteSpace(sub.PriceCurrencyCode))
                {
                    Qualifier(sub.PriceCurrencyCode, invoice.CurrencyCode, path + ".PriceCurrencyCode", "BG-29",
                        "Reading makes the invoice currency implicit.");
                }
                else
                {
                    Invalid(path + ".PriceCurrencyCode", "BG-29", "A price currency requires a price.");
                }

                if (sub.Price is { } price)
                {
                    Price(price, path + ".Price");
                }
            }

            LineAdjustments(line.Allowances, path + ".Allowances", charge: false);
            LineAdjustments(line.Charges, path + ".Charges", charge: true);
            for (var i = 0; i < line.SubLines.Count; i++)
            {
                var child = At(path + ".SubLines", i);
                if (!allowExtension)
                {
                    Reject(child, "BG-DEX-01", "Sub invoice lines require an XRechnung extension UBL Invoice.");
                    continue;
                }

                if (depth >= 256 || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                {
                    throw new InvalidOperationException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to preview.");
                }

                Line(line.SubLines[i], child, allowExtension, depth + 1);
            }
        }

        // A currency or tax scheme that is only stored when it differs from the one the invoice implies.
        private void Qualifier(string? code, string implied, string path, string? term, string reason)
        {
            if (code is null)
            {
                return;
            }

            var value = code.Trim();
            if (value.Length == 0 || value == implied.Trim())
            {
                Omit(path, term, reason);
            }
            else if (value != code)
            {
                Normalize(path, term, path, "The reader trims the code.");
            }
        }

        private void LineAdjustments(ValueList<LineAllowanceCharge> items, string prefix, bool charge)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var path = At(prefix, i);
                if (items[i].Amount is null)
                {
                    Invalid(path + ".Amount", charge ? "BT-141" : "BT-136", MissingAdjustmentAmount);
                }

                Extended(items[i].AmountIncludingVat, path + ".AmountIncludingVat", charge ? "BT-X-626" : "BT-X-625");
                Extended(items[i].NonVatTaxCode, path + ".NonVatTaxCode", "BT-193");
            }
        }

        private void Price(PriceDetails price, string path)
        {
            if (price.BaseQuantity is null && price.BaseQuantityUnitCode is not null)
            {
                Invalid(path + ".BaseQuantityUnitCode", "BT-150", "A price unit requires a base quantity.");
            }

            if (price.PriceDiscount == 0m && price.GrossPrice is not null)
            {
                Omit(path + ".PriceDiscount", "BT-147", "The reader treats zero next to a gross price as the required UBL placeholder.");
            }

            Extended(price.NetPriceVat, path + ".NetPriceVat", "BG-X-4");
            Extended(price.GrossPriceIncludingVat, path + ".GrossPriceIncludingVat", "BT-X-621");
            Extended(price.EffectiveNetPrice?.Amount, path + ".EffectiveNetPrice.Amount", "BT-X-623");
            for (var i = 0; i < price.Adjustments.Count; i++)
            {
                var adjustment = price.Adjustments[i];
                Extended(adjustment.Amount, At(path + ".Adjustments", i) + ".Amount", adjustment.IsCharge ? "BT-X-302" : "BT-147");
            }

            for (var i = 0; i < price.GrossPriceVariations.Count; i++)
            {
                Extended(price.GrossPriceVariations[i], At(path + ".GrossPriceVariations", i) + ".TypeCode", "BT-X-617");
            }

            for (var i = 0; i < price.NetPriceVariations.Count; i++)
            {
                Extended(price.NetPriceVariations[i], At(path + ".NetPriceVariations", i) + ".TypeCode", "BT-X-618");
            }
        }
    }
}
