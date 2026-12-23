using System.Xml;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    internal static ValueList<LinePricingFinding> CheckLinePricing(InvoiceDocument document)
    {
        if (LoadSource(document) is not { } root)
        {
            return [Limit()];
        }

        var cii = document.Syntax == InvoiceXmlSyntax.Cii;
        var credit = document.Syntax == InvoiceXmlSyntax.UblCreditNote;
        var lines = cii
            ? root.Elements(s_rsm + "SupplyChainTradeTransaction").Elements(s_ram + "IncludedSupplyChainTradeLineItem").ToArray()
            : root.Elements(s_cac + (credit ? "CreditNoteLine" : "InvoiceLine")).ToArray();
        if (lines.Length == 0 && !InvoiceProfiles.BasicWl.Matches(document.SpecificationIdentifier)
            && !InvoiceProfiles.Minimum.Matches(document.SpecificationIdentifier))
        {
            return [new(LinePricingKind.InsufficientEvidence, null, new("Lines", "BG-25"), 1, 1, "There are no invoice lines to inspect.")];
        }

        var extended = cii && InvoiceProfiles.Extended.Matches(document.SpecificationIdentifier);
        Invoice? model = null;
        try
        {
            model = document.ReadInvoice();
        }
        catch (InvoiceReadException)
        {
            // An EXTENDED basis conflict prevents reading the model. The two XML bases are still available.
        }

        List<LinePricingFinding> findings = [];
        for (var index = 0; index < lines.Length; index++)
        {
            var line = model?.Lines.Count == lines.Length ? model.Lines[index] : null;
            var finding = CheckPrice(lines[index], index, line, cii, credit, extended, out var oneSided);
            if (!Append(oneSided) || !Append(finding))
            {
                break;
            }
        }

        return findings.ToValueList();

        bool Append(LinePricingFinding? finding)
        {
            if (finding is null)
            {
                return true;
            }

            if (findings.Count == MaximumFindings)
            {
                findings.Add(Limit());
                return false;
            }

            findings.Add(finding);
            return true;
        }

        static LinePricingFinding Limit() => new(LinePricingKind.InsufficientEvidence, null, new("Lines", "BG-25"), 1, 1,
            "The original XML exceeds the inspection limits.");
    }

    private static LinePricingFinding? CheckPrice(XElement source, int index, InvoiceLine? line, bool cii, bool credit,
        bool extended, out LinePricingFinding? oneSided)
    {
        oneSided = null;
        var path = At("Lines", index);
        var ambiguous = false;
        var agreement = cii ? One(source, s_ram + "SpecifiedLineTradeAgreement") : source;
        var delivery = cii ? One(source, s_ram + "SpecifiedLineTradeDelivery") : source;
        var settlement = cii ? One(source, s_ram + "SpecifiedLineTradeSettlement") : source;
        var total = cii ? One(settlement, s_ram + "SpecifiedTradeSettlementLineMonetarySummation") : source;
        var quantity = One(delivery, cii ? s_ram + "BilledQuantity" : s_cbc + (credit ? "CreditedQuantity" : "InvoicedQuantity"));
        var amount = One(total, cii ? s_ram + "LineTotalAmount" : s_cbc + "LineExtensionAmount");
        var gross = cii ? One(agreement, s_ram + "GrossPriceProductTradePrice", applied: true) : null;
        var net = cii ? One(agreement, s_ram + "NetPriceProductTradePrice", applied: true) : One(source, s_cac + "Price");
        var price = One(net, cii ? s_ram + "ChargeAmount" : s_cbc + "PriceAmount");
        var grossBasis = One(gross, s_ram + "BasisQuantity");
        var netBasis = One(net, cii ? s_ram + "BasisQuantity" : s_cbc + "BaseQuantity");
        if (extended)
        {
            var status = One(One(source, s_ram + "AssociatedDocumentLineDocument"), s_ram + "LineStatusReasonCode");
            if (!ambiguous && status?.Value is LineSubtypeCodes.Group or LineSubtypeCodes.Information)
            {
                return null;
            }

            if (status is not null && status.Value != LineSubtypeCodes.Detail)
            {
                return Unknown("The line subtype does not identify a detail line.");
            }
        }

        if (ambiguous)
        {
            return Unknown("Repeated price or quantity components prevent a unique comparison.");
        }

        var unit = (string?)quantity?.Attribute("unitCode");
        var error = ReadBasis(grossBasis, out var grossQuantity);
        if (error is not null)
        {
            return error;
        }

        error = ReadBasis(netBasis, out var netQuantity);
        if (error is not null)
        {
            return error;
        }

        if (gross is not null && net is not null && grossQuantity != netQuantity)
        {
            if (grossBasis is not null && netBasis is not null)
            {
                return Finding(LinePricingKind.ConflictingBasis, grossBasis, ".Price.BaseQuantity", "BT-149",
                    "The applied gross and net prices specify different price bases.");
            }

            oneSided = Finding(LinePricingKind.OneSidedBasis, grossBasis ?? netBasis!, ".Price.BaseQuantity", "BT-149",
                "Only one price supplies a basis. A shared basis would repeat it on both prices.");
            if (extended || line is null)
            {
                return null;
            }
        }

        if (line is null)
        {
            return Unknown("The original line cannot be matched to a readable invoice model.");
        }

        if (!Matches(quantity, line.Quantity) || !Matches(price, line.Price.NetPrice) || !Matches(amount, line.NetAmount)
            || (netQuantity ?? grossQuantity) != line.Price.BaseQuantity
            || !AdjustmentsMatch())
        {
            return Unknown("A quantity, price, line amount or adjustment is missing, ambiguous or changed on import.");
        }

        try
        {
            var expected = InvoiceCalculator.CalculateLineNetAmount(line);
            if (expected == line.NetAmount)
            {
                return null;
            }

            if (extended && line.AmountIncludingVat.HasValue && line.Price.NetPriceVat?.PriceIncludingVat is not null)
            {
                return Unknown("The net price does not reproduce the line. Check the separate EXTENDED VAT-inclusive calculation.");
            }

            return Finding(LinePricingKind.InconsistentLineAmount, amount!, ".NetAmount", "BT-131",
                "The stored amount differs from quantity times net price per unit plus line charges less line allowances.", line.NetAmount, expected);
        }
        catch (OverflowException)
        {
            return Unknown("The line calculation exceeds the supported decimal range.");
        }

        LinePricingFinding? ReadBasis(XElement? basis, out decimal? basisQuantity)
        {
            basisQuantity = null;
            if (basis is null)
            {
                return null;
            }

            if (basis.HasElements || !ExactDecimal.TryParse(basis.Value, out var value))
            {
                return Unknown("The original price basis is not an exact decimal.");
            }

            if (value <= 0m)
            {
                return Finding(LinePricingKind.NonPositiveBasis, basis, ".Price.BaseQuantity", "BT-149",
                    "A price basis must be positive to calculate a line amount.");
            }

            var basisUnit = (string?)basis.Attribute("unitCode");
            if (string.IsNullOrWhiteSpace(unit) || (cii && string.IsNullOrWhiteSpace(basisUnit)))
            {
                return Unknown("A unit needed to compare the price basis with the quantity is missing.");
            }

            if (basisUnit is not null && basisUnit != unit)
            {
                return Finding(LinePricingKind.IncompatibleUnit, basis, ".Price.BaseQuantityUnitCode", "BT-150",
                    "The invoiced quantity and price basis use different units.");
            }

            basisQuantity = value;
            return null;
        }

        bool AdjustmentsMatch()
        {
            var charges = 0;
            var allowances = 0;
            foreach (var entry in settlement?.Elements(cii ? s_ram + "SpecifiedTradeAllowanceCharge" : s_cac + "AllowanceCharge") ?? [])
            {
                var indicator = cii ? One(One(entry, s_ram + "ChargeIndicator"), s_udt + "Indicator") : One(entry, s_cbc + "ChargeIndicator");
                var value = One(entry, cii ? s_ram + "ActualAmount" : s_cbc + "Amount");
                var item = indicator?.Value.Trim() switch
                {
                    "true" or "1" when charges < line.Charges.Count => line.Charges[charges++],
                    "false" or "0" when allowances < line.Allowances.Count => line.Allowances[allowances++],
                    _ => null,
                };
                if (item is null || !Matches(value, item.Amount))
                {
                    return false;
                }
            }

            return !ambiguous && charges == line.Charges.Count && allowances == line.Allowances.Count;
        }

        static bool Matches(XElement? element, decimal? number) =>
            element is { HasElements: false } && ExactDecimal.TryParse(element.Value, out var parsed) && parsed == number;

        XElement? One(XElement? parent, XName name, bool applied = false)
        {
            XElement? match = null;
            foreach (var candidate in parent?.Elements(name) ?? [])
            {
                if (applied && extended && candidate.Element(s_ram + "TypeCode") is not null)
                {
                    continue;
                }

                if (match is not null)
                {
                    ambiguous = true;
                    break;
                }

                match = candidate;
            }

            return match;
        }

        LinePricingFinding Unknown(string reason) => Finding(LinePricingKind.InsufficientEvidence, source, "", "BG-25", reason);

        LinePricingFinding Finding(LinePricingKind kind, IXmlLineInfo location, string property, string term, string reason,
            decimal? actual = null, decimal? calculated = null) =>
            new(kind, index, new(path + property, term), location.LineNumber, location.LinePosition, reason, actual, calculated);
    }
}
