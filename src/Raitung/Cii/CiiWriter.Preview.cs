using Raitung.CodeLists;

namespace Raitung.Cii;

public static partial class CiiWriter
{
    /// <summary>Previews export to the profile in BT-24 with the writer's default Factur-X release (1.09.2).</summary>
    /// <param name="invoice">The model that would be passed to the CII writer.</param>
    /// <returns>Known effects of the CII binding and writer, without writing or validating XML.</returns>
    public static InvoiceExportReport Preview(Invoice invoice) => Preview(invoice, FacturXRelease.V1092);

    /// <summary>Previews export to the profile in BT-24 with an explicit Factur-X release.</summary>
    /// <param name="invoice">The model to inspect. Use a copy with the target specification identifier to change profiles.</param>
    /// <param name="release">The Factur-X release. XRechnung keeps its D16B binding.</param>
    /// <returns>Known omissions, normalizations, writer blockers and target restrictions.</returns>
    /// <remarks>Checks selected populated terms against the narrower profiles and structural writer requirements,
    /// including EXTENDED pricing. The result is independent of schema, business rule and totals validation.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The release is unknown.</exception>
    public static InvoiceExportReport Preview(Invoice invoice, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (release is not (FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(release), release, "Unsupported Factur-X release.");
        }

        return new Previewer(invoice, release).Inspect();
    }

    /// <summary>
    /// Returns a copy without the values that the writer refuses because the profile in BT-24 has no place for them, with the
    /// default Factur-X release (1.09.2).
    /// </summary>
    /// <param name="invoice">The invoice with the target specification identifier. It doesn't change.</param>
    /// <returns>The copy. No amount in it is recalculated.</returns>
    /// <remarks>See <see cref="WithoutRejectedValues(Invoice, FacturXRelease)"/>.</remarks>
    public static Invoice WithoutRejectedValues(Invoice invoice) => WithoutRejectedValues(invoice, FacturXRelease.V1092);

    /// <summary>
    /// Returns a copy without the values that the writer refuses because the profile in BT-24 and the release have no place
    /// for them.
    /// </summary>
    /// <param name="invoice">The invoice with the target specification identifier. It doesn't change.</param>
    /// <param name="release">The Factur-X release that the invoice will be written with.</param>
    /// <returns>The copy. No amount in it is recalculated.</returns>
    /// <remarks>
    /// <para>Call <see cref="Preview(Invoice, FacturXRelease)"/> first to see what will go: the findings with
    /// <see cref="ExportEffect.RejectedByWriter"/>. Outside EXTENDED, <c>GROUP</c> and <c>INFORMATION</c> lines go as a whole,
    /// because the target would bill them. Price adjustments take the gross price with them, and the net price stays. In
    /// EXTENDED 1.09.2, an attribute code goes with its code list. Sub invoice lines (BG-DEX-01) always go, and so do
    /// a discount, adjustments and a VAT-inclusive gross price without the gross price (BT-148) that CII puts them in.</para>
    /// <para>What decides the amount due stays, and the writer still refuses it: logistics service charges, third party
    /// payments, advance payments whose sum the paid amount (BT-113) doesn't cover and lines with an unknown subtype. The same applies to several
    /// preceding invoices in an XRechnung and to invalid input. Values that the writer writes although the profile excludes
    /// them (<see cref="ExportEffect.UnsupportedByProfile"/>) stay too. Validate the written XML, because a removed value can be
    /// one that a rule asks for.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The release is unknown.</exception>
    public static Invoice WithoutRejectedValues(Invoice invoice, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (release is not (FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(release), release, "Unsupported Factur-X release.");
        }

        var extended = InvoiceProfiles.Find(invoice.SpecificationIdentifier) == InvoiceProfiles.Extended;
        return RejectedValues.Remove(invoice, new(extended, extended && release == FacturXRelease.V110,
            CiiFormat.CarriesLineExemption(invoice.SpecificationIdentifier), SubLines: false, LoneDiscount: false));
    }

    private sealed partial class Previewer(Invoice invoice, FacturXRelease release)
    {
        private readonly InvoiceProfile? _profile = InvoiceProfiles.Find(invoice.SpecificationIdentifier);
        private readonly List<ExportFinding> _findings = [];
        private static string At(string path, int i) => FormattableString.Invariant($"{path}[{i}]");
        private void Omit(string path, string? term, string reason) => _findings.Add(new(ExportEffect.Omitted, new(path, term), reason));
        private void Normalize(string path, string? term, string target, string reason) =>
            _findings.Add(new(ExportEffect.Normalized, new(path, term), reason, new(target, term)));
        private void Invalid(string path, string term, string reason) => _findings.Add(new(ExportEffect.InvalidInput, new(path, term), reason));
        private void Reject(string path, string term, string reason) => _findings.Add(new(ExportEffect.RejectedByWriter, new(path, term), reason));

        private void Blank(string? value, string path, string? term)
        {
            if (value is not null && string.IsNullOrWhiteSpace(value))
            {
                Omit(path, term, "The writer treats blank text as absent.");
            }
        }

        public InvoiceExportReport Inspect()
        {
            ProfileRestrictions();
            Party(invoice.Seller, "Seller", seller: true);
            Party(invoice.Buyer, "Buyer", seller: false);
            Blank(invoice.BusinessProcessType, "BusinessProcessType", "BT-23");
            Blank(invoice.PurchaseOrderReference, "PurchaseOrderReference", "BT-13");
            Blank(invoice.TenderOrLotReference, "TenderOrLotReference", "BT-17");
            Blank(invoice.InvoicedObjectIdentifier?.Value, "InvoicedObjectIdentifier", "BT-18");
            Objects();
            Blank(invoice.Delivery?.Name, "Delivery.Name", "BT-70");
            if (invoice.Delivery?.LocationIdentifier is { } location && string.IsNullOrWhiteSpace(location.Value))
            {
                Omit("Delivery.LocationIdentifier", "BT-71", "A blank delivery identifier is omitted with its scheme.");
            }

            Preceding();
            if (invoice.Project is { } project)
            {
                if (string.IsNullOrWhiteSpace(project.Id))
                {
                    Omit("Project.Id", "BT-11", "The writer omits a blank identifier. A project with only a name cannot be read back.");
                    if (string.IsNullOrWhiteSpace(project.Name))
                    {
                        Omit("Project.Name", null, "The empty project is omitted.");
                    }
                }
                else
                {
                    if (project.Id.Trim() != project.Id)
                    {
                        Normalize("Project.Id", "BT-11", "Project.Id", "Reading trims the project identifier.");
                    }

                    if (string.IsNullOrWhiteSpace(project.Name))
                    {
                        Normalize("Project.Name", null, "Project.Name", "Reading supplies the default project name.");
                    }
                }
            }

            for (var i = 0; i < invoice.SupportingDocuments.Count; i++)
            {
                if (invoice.SupportingDocuments[i].Attachment?.Content.IsEmpty == true)
                {
                    Omit(At("SupportingDocuments", i) + ".Attachment", "BT-125", "An empty file is omitted with its metadata.");
                }
            }

            Payments();
            Totals();
            Adjustments(invoice.Allowances, charge: false);
            Adjustments(invoice.Charges, charge: true);
            Logistics();
            Exchange();
            Advances();
            Parties();

            for (var i = 0; i < invoice.Lines.Count; i++)
            {
                Line(invoice.Lines[i], At("Lines", i));
            }

            return new(invoice.SpecificationIdentifier, _findings.ToValueList()) { FacturXRelease = release };
        }

        private void Party(Party party, string path, bool seller)
        {
            Identifiers(party.Identifiers, path + ".Identifiers", _ => seller ? "BT-29" : "BT-46");
            if (party.TaxRegistrationSchemeId is { } scheme)
            {
                var usual = string.IsNullOrWhiteSpace(scheme) || string.Equals(scheme.Trim(), "FC", StringComparison.OrdinalIgnoreCase);
                Omit(path + ".TaxRegistrationSchemeId", seller ? "BT-32" : null,
                    !Populated(party.TaxRegistrationIdentifier) ? "There is no tax registration for this code."
                    : usual ? "Reading makes the usual code implicit."
                    : "CII marks every tax registration as FC. The number itself is written.");
            }

            Blank(party.AdditionalLegalInformation, path + ".AdditionalLegalInformation", seller ? "BT-33" : null);
            Blank(party.Address?.Line2, path + ".Address.Line2", seller ? "BT-36" : "BT-51");
            Blank(party.Address?.CountrySubdivision, path + ".Address.CountrySubdivision", seller ? "BT-39" : "BT-54");
            Blank(party.Contact?.Telephone, path + ".Contact.Telephone", seller ? "BT-42" : "BT-57");
            Blank(party.Contact?.Email, path + ".Contact.Email", seller ? "BT-43" : "BT-58");
            if (party.LegalRegistrationIdentifier is { } registration && string.IsNullOrWhiteSpace(registration.Value))
            {
                Omit(path + ".LegalRegistrationIdentifier", seller ? "BT-30" : "BT-47", "A blank registration identifier is omitted.");
            }

            if (party.ElectronicAddress is { } address && string.IsNullOrWhiteSpace(address.Value))
            {
                Omit(path + ".ElectronicAddress", seller ? "BT-34" : "BT-49", "A blank electronic address is omitted with its scheme.");
            }
        }

        private void Identifiers(ValueList<Identifier> identifiers, string path, Func<Identifier, string> termOf)
        {
            // The schema puts ID before GlobalID. Keep the two stable orders separate.
            var local = 0;
            var global = identifiers.Count(id => id.SchemeId is null && !string.IsNullOrWhiteSpace(id.Value));
            for (var i = 0; i < identifiers.Count; i++)
            {
                var id = identifiers[i];
                var term = termOf(id);
                var field = At(path, i);
                if (string.IsNullOrWhiteSpace(id.Value))
                {
                    Omit(field, term, "An identifier without content is omitted.");
                    continue;
                }

                var target = id.SchemeId is null ? local++ : global++;
                var result = At(path, target);
                if (i != target)
                {
                    Normalize(field, term, result, "CII writes local identifiers before global identifiers.");
                }

                if (id.Value != id.Value.Trim())
                {
                    Normalize(field + ".Value", term, result + ".Value", "Reading trims the party identifier.");
                }

                if (id.SchemeId is { } scheme)
                {
                    if (string.IsNullOrWhiteSpace(scheme))
                    {
                        Omit(field + ".SchemeId", term, "CII omits an empty identifier scheme.");
                    }
                    else if (scheme.Trim() != scheme)
                    {
                        Normalize(field + ".SchemeId", term, result + ".SchemeId", "Reading trims the identifier scheme.");
                    }
                }
            }
        }

        private void Preceding()
        {
            var written = 0;
            for (var i = 0; i < invoice.PrecedingInvoices.Count; i++)
            {
                var item = invoice.PrecedingInvoices[i];
                var path = At("PrecedingInvoices", i);
                Blank(item.Number, path + ".Number", "BT-25");
                if (!IsWritten(item))
                {
                    continue;
                }

                if (written > 0 && HoldsOnePrecedingInvoice(invoice))
                {
                    Reject(path, "BG-3", "XRechnung CII D16B permits only one preceding invoice.");
                }
                else if (_profile == InvoiceProfiles.Minimum)
                {
                    Unsupported(item, path, "BG-3");
                }

                if (written != i)
                {
                    Normalize(path, "BG-3", At("PrecedingInvoices", written), "The writer skips empty preceding references.");
                }

                written++;
            }
        }

        private void Payments()
        {
            for (var i = 0; i < invoice.ThirdPartyPayments.Count; i++)
            {
                Reject(At("ThirdPartyPayments", i), "BG-DEX-09", "XRechnung third party payments require UBL Invoice.");
            }

            if (invoice.PaymentInstructions is not { } payment)
            {
                return;
            }

            if (payment.DirectDebit is { CreditorIdentifierParty: { } party } && Populated(payment.DirectDebit.CreditorIdentifier)
                && party != InvoiceComparer.UsualCreditorParty(invoice))
            {
                Omit("PaymentInstructions.DirectDebit.CreditorIdentifierParty", "BT-90", "CII keeps the creditor identifier without the party it stands beside in UBL.");
            }

            if (payment.Card?.NetworkId is { } network)
            {
                var usual = string.IsNullOrWhiteSpace(network) || string.Equals(network.Trim(), "NA", StringComparison.OrdinalIgnoreCase);
                Omit("PaymentInstructions.Card.NetworkId", "BG-18", usual ? "Reading makes the usual code implicit." : "CII has no place for the network of a payment card.");
            }

            if (payment.TypeCode is null)
            {
                if (payment.CreditTransfers.Count != 0 || payment.Card is not null || payment.DirectDebit?.DebitedAccountIdentifier is not null)
                {
                    Invalid("PaymentInstructions.TypeCode", "BT-81", "CII requires a payment means code for accounts or a card.");
                }

                if (payment.TypeText is not null)
                {
                    Omit("PaymentInstructions.TypeText", "BT-82", "A payment means text is only written with a type code.");
                }
            }

            for (var i = 0; i < payment.CreditTransfers.Count; i++)
            {
                Blank(payment.CreditTransfers[i].ServiceProviderIdentifier, At("PaymentInstructions.CreditTransfers", i) + ".ServiceProviderIdentifier", "BT-86");
            }
        }

        private void Totals()
        {
            var totals = invoice.Totals;
            if (_profile == InvoiceProfiles.Minimum)
            {
                const string omission = "The CII writer skips this total for MINIMUM.";
                if (totals.LineNetTotal.HasValue)
                {
                    Omit("Totals.LineNetTotal", "BT-106", omission);
                }

                if (totals.AllowanceTotal.HasValue)
                {
                    Omit("Totals.AllowanceTotal", "BT-107", omission);
                }

                if (totals.ChargeTotal.HasValue)
                {
                    Omit("Totals.ChargeTotal", "BT-108", omission);
                }
            }
            else if (!totals.LineNetTotal.HasValue)
            {
                Invalid("Totals.LineNetTotal", "BT-106", "CII requires a line net total outside MINIMUM.");
            }

            if (totals.VatTotalInAccountingCurrency is not null && invoice.VatAccountingCurrencyCode is null)
            {
                Invalid("VatAccountingCurrencyCode", "BT-6", "An accounting VAT total requires its currency code.");
            }

            if (invoice.VatAccountingCurrencyCode is { } currency)
            {
                var value = currency.Trim();
                if (value.Length == 0)
                {
                    Omit("VatAccountingCurrencyCode", "BT-6", "CII omits an empty accounting currency.");
                }
                else if (value != currency)
                {
                    Normalize("VatAccountingCurrencyCode", "BT-6", "VatAccountingCurrencyCode", "Reading trims the accounting currency.");
                }

                if (totals.VatTotalInAccountingCurrency is not null && (value.Length == 0 || value == invoice.CurrencyCode.Trim()))
                {
                    var accounting = new InvoiceField("Totals.VatTotalInAccountingCurrency", "BT-111");
                    if (totals.VatTotal.HasValue)
                    {
                        Omit(accounting.Path, accounting.Term, "Reading keeps only the first VAT total in the invoice currency.");
                    }
                    else
                    {
                        _findings.Add(new(ExportEffect.Normalized, accounting, "Without a distinct currency the amount returns as invoice VAT.",
                            new("Totals.VatTotal", "BT-110")));
                    }
                }
            }

            if (invoice.VatBreakdown.Count == 0)
            {
                if (invoice.VatPointDate is not null)
                {
                    Omit("VatPointDate", "BT-7", "CII carries the VAT point date inside the VAT breakdown.");
                }

                if (invoice.VatPointDateCode is not null)
                {
                    Omit("VatPointDateCode", "BT-8", "CII carries the VAT point code inside the VAT breakdown.");
                }
            }

            for (var i = 0; i < invoice.VatBreakdown.Count; i++)
            {
                Extended(invoice.VatBreakdown[i].TaxableAmountIncludingVat, At("VatBreakdown", i) + ".TaxableAmountIncludingVat", "BT-X-629", requires110: true);
            }
        }
    }
}
