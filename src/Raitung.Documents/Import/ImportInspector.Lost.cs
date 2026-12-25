using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly string[] s_communicationParts = ["URIID", "ChannelCode", "CompleteNumber"];

    private static readonly string[] s_exchangeParts = ["SourceCurrencyCode", "SourceUnitBasisNumeric", "TargetCurrencyCode",
        "TargetUnitBaseNumeric", "MarketID", "ConversionRate", "ConversionRateDateTime"];

    // The BIC, the national clearing codes of D16B and the names. The address and the branch stay unassessed.
    private static readonly string[] s_institutionParts = ["BICID", "ClearingSystemName", "CHIPSUniversalID", "NewZealandNCCID",
        "IrishNSCID", "UKSortCodeID", "CHIPSParticipantID", "SwissBCID", "FedwireRoutingNumberID", "PortugueseNCCID",
        "RussianCentralBankID", "ItalianDomesticID", "AustrianBankleitzahlID", "CanadianPaymentsAssociationID", "SICID",
        "GermanBankleitzahlID", "SpanishDomesticInterbankingID", "SouthAfricanNCCID", "HongKongBankID", "AustralianBSBID",
        "IndianFinancialSystemID", "HellenicBankID", "PolishNationalClearingID", "Name", "JapanFinancialInstitutionCommonID"];

    // What the reader takes from a tax group of a price, allowance or charge without a property for it.
    private static readonly string[] s_taxParts = ["CalculatedAmount", "BasisAmount", "LineTotalBasisAmount",
        "AllowanceChargeBasisAmount", "DueDateTypeCode", "TaxPointDate"];

    private static readonly string[] s_allTaxParts = [.. s_taxParts, "TypeCode", "CategoryCode", "RateApplicablePercent",
        "ExemptionReason", "ExemptionReasonCode", "GrandTotalAmount"];

    // The checked children of each CII group that can be lost. A child that is missing here stays unassessed.
    private static readonly Dictionary<string, string[]> s_lostGroups = new(StringComparer.Ordinal)
    {
        ["SpecifiedLegalOrganization"] = ["LegalClassificationCode", "Name", "ID", "TradingBusinessName", "PostalTradeAddress"],
        ["DefinedTradeContact"] = ["ID", "PersonName", "DepartmentName", "TypeCode", "JobTitle", "Responsibility", "PersonID",
            "TelephoneUniversalCommunication", "DirectTelephoneUniversalCommunication", "MobileTelephoneUniversalCommunication",
            "FaxUniversalCommunication", "EmailURIUniversalCommunication", "TelexUniversalCommunication",
            "VOIPUniversalCommunication", "InstantMessagingUniversalCommunication"],
        ["PostalTradeAddress"] = ["ID", "PostcodeCode", "PostOfficeBox", "BuildingName", "LineOne", "LineTwo", "LineThree", "LineFour",
            "LineFive", "StreetName", "CityName", "CitySubDivisionName", "CountryID", "CountryName", "CountrySubDivisionID",
            "CountrySubDivisionName", "AttentionOf", "CareOf", "BuildingNumber", "DepartmentName", "AdditionalStreetName"],
        ["URIUniversalCommunication"] = s_communicationParts,
        ["EndPointURIUniversalCommunication"] = s_communicationParts,
        ["TelephoneUniversalCommunication"] = s_communicationParts,
        ["DirectTelephoneUniversalCommunication"] = s_communicationParts,
        ["MobileTelephoneUniversalCommunication"] = s_communicationParts,
        ["FaxUniversalCommunication"] = s_communicationParts,
        ["EmailURIUniversalCommunication"] = s_communicationParts,
        ["TelexUniversalCommunication"] = s_communicationParts,
        ["VOIPUniversalCommunication"] = s_communicationParts,
        ["InstantMessagingUniversalCommunication"] = s_communicationParts,
        ["SpecifiedTaxRegistration"] = ["ID"],
        ["IndividualTradeProductInstance"] = ["GlobalSerialID", "BatchID", "SupplierAssignedSerialID", "SerialID"],
        ["IncludedReferencedProduct"] = ["ID", "GlobalID", "SellerAssignedID", "BuyerAssignedID", "ManufacturerAssignedID",
            "IndustryAssignedID", "Name", "Description", "RelationshipTypeCode", "UnitQuantity"],
        ["TaxApplicableTradeCurrencyExchange"] = s_exchangeParts,
        ["InvoiceApplicableTradeCurrencyExchange"] = s_exchangeParts,
        ["PaymentApplicableTradeCurrencyExchange"] = s_exchangeParts,
        ["ConversionRateDateTime"] = ["DateTimeString", "DateTime"],
        ["PayerPartyDebtorFinancialAccount"] = ["IBANID", "AccountName", "ProprietaryID"],
        ["PayerSpecifiedDebtorFinancialInstitution"] = s_institutionParts,
        ["TaxPointDate"] = ["DateString"],
        ["CategoryTradeTax"] = s_allTaxParts,
        ["IncludedTradeTax"] = s_allTaxParts,
        ["AppliedTradeTax"] = s_allTaxParts,
        ["EffectiveNetProductTradePrice"] = ["ChargeAmount", "BasisQuantity"],
        ["SpecifiedLogisticsServiceCharge"] = ["Description", "AppliedAmount", "AppliedTradeTax"],
    };

    // Reports each known part that the caller has not bound to the model. One finding per value shows what is lost
    // even if a party kept its name or ID, a line its item, or the invoice its currency codes.
    private void LostParts(XElement? parent, string[] parts, InvoiceField? field)
    {
        foreach (var part in (parent?.Elements() ?? []).Where(e => e.Name.Namespace == (e.Name.LocalName is "DateTimeString" or "DateTime" or "DateString" ? s_udt : s_ram) && parts.Contains(e.Name.LocalName)))
        {
            var group = s_lostGroups.TryGetValue(part.Name.LocalName, out var children);
            if (!_assessed.TryGetValue(part, out var assessment))
            {
                assessment = group ? new(field, Group: true) : new(field, HasValue(part) && !VatMarker(part) ? ImportEffect.Omitted : null);
                _assessed[part] = assessment;
                if (assessment.Effect is null)
                {
                    CoverAttributes(part);
                }

                foreach (var attribute in part.Attributes().Where(a => a.Name.LocalName is "schemeID" or "unitCode" && IsQualifier(a)))
                {
                    Attribute(part, attribute.Name.LocalName, null, field);
                }

                // The format tells how to read a date. Without a date it says nothing.
                if (part.Name.LocalName is "DateTimeString" or "DateString" && HasValue(part))
                {
                    Attribute(part, "format", null, field);
                }
            }

            if (group && assessment.Effect is null)
            {
                LostParts(part, children!, field);
            }
        }
    }

    // The type of a tax group is always VAT, so losing it loses nothing.
    private static bool VatMarker(XElement part) => part.Name == s_ram + "TypeCode" && part.Value.Trim() == "VAT"
        && part.Parent?.Name.LocalName is ("CategoryTradeTax" or "IncludedTradeTax" or "AppliedTradeTax");
}
