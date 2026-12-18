namespace Raitung.CodeLists;

/// <summary>BT-X-617 / BT-X-618 price types in Factur-X 1.10 EXTENDED (UNTDID 5387).</summary>
public static class PriceTypeCodes
{
    /// <summary>BT-X-617 / BT-X-618 new price.</summary>
    public const string NewPrice = "AAK";

    /// <summary>BT-X-617 / BT-X-618 old price.</summary>
    public const string OldPrice = "AAL";
}

/// <summary>BT-X-8 invoice line subtypes in Factur-X EXTENDED.</summary>
public static class LineSubtypeCodes
{
    /// <summary>BT-X-8 a line contributing to the invoice total, also the default when absent.</summary>
    public const string Detail = "DETAIL";

    /// <summary>BT-X-8 a subtotal of other lines.</summary>
    public const string Group = "GROUP";

    /// <summary>BT-X-8 an informational line.</summary>
    public const string Information = "INFORMATION";
}

/// <summary>Frequently used document type codes for BT-3 (UNTDID 1001). The full list is <see cref="CodeLists.DocumentTypes"/>.</summary>
public static class InvoiceTypeCodes
{
    /// <summary>380: commercial invoice.</summary>
    public const string CommercialInvoice = "380";

    /// <summary>381: credit note.</summary>
    public const string CreditNote = "381";

    /// <summary>384: corrected invoice.</summary>
    public const string CorrectedInvoice = "384";

    /// <summary>386: prepayment invoice.</summary>
    public const string PrepaymentInvoice = "386";

    /// <summary>389: self-billed invoice.</summary>
    public const string SelfBilledInvoice = "389";

    /// <summary>326: partial invoice.</summary>
    public const string PartialInvoice = "326";

    /// <summary>875: partial construction invoice.</summary>
    public const string PartialConstructionInvoice = "875";

    /// <summary>876: partial final construction invoice.</summary>
    public const string PartialFinalConstructionInvoice = "876";

    /// <summary>877: final construction invoice.</summary>
    public const string FinalConstructionInvoice = "877";
}

/// <summary>VAT category codes (UNTDID 5305) allowed by EN 16931.</summary>
public static class VatCategoryCodes
{
    /// <summary>S: standard rate.</summary>
    public const string StandardRate = "S";

    /// <summary>Z: zero rated goods.</summary>
    public const string ZeroRated = "Z";

    /// <summary>E: exempt from tax.</summary>
    public const string Exempt = "E";

    /// <summary>AE: VAT reverse charge.</summary>
    public const string ReverseCharge = "AE";

    /// <summary>K: VAT exempt for EEA intra-community supply of goods and services.</summary>
    public const string IntraCommunitySupply = "K";

    /// <summary>G: free export item, tax not charged.</summary>
    public const string Export = "G";

    /// <summary>O: services outside scope of tax.</summary>
    public const string OutsideScope = "O";

    /// <summary>L: Canary Islands general indirect tax (IGIC).</summary>
    public const string CanaryIslands = "L";

    /// <summary>M: tax for production, services and importation in Ceuta and Melilla (IPSI).</summary>
    public const string CeutaMelilla = "M";
}

/// <summary>Frequently used payment means codes for BT-81 (UNTDID 4461). The full list is <see cref="CodeLists.PaymentMeans"/>.</summary>
public static class PaymentMeansCodes
{
    /// <summary>1: instrument not defined.</summary>
    public const string NotDefined = "1";

    /// <summary>10: in cash.</summary>
    public const string Cash = "10";

    /// <summary>30: credit transfer (non-SEPA).</summary>
    public const string CreditTransfer = "30";

    /// <summary>48: bank card.</summary>
    public const string BankCard = "48";

    /// <summary>49: direct debit (non-SEPA).</summary>
    public const string DirectDebit = "49";

    /// <summary>54: credit card.</summary>
    public const string CreditCard = "54";

    /// <summary>55: debit card.</summary>
    public const string DebitCard = "55";

    /// <summary>57: standing agreement.</summary>
    public const string StandingAgreement = "57";

    /// <summary>58: SEPA credit transfer.</summary>
    public const string SepaCreditTransfer = "58";

    /// <summary>59: SEPA direct debit.</summary>
    public const string SepaDirectDebit = "59";

    /// <summary>ZZZ: mutually defined.</summary>
    public const string MutuallyDefined = "ZZZ";
}

/// <summary>Frequently used unit codes (UN/ECE Recommendations 20 and 21). The full list is <see cref="CodeLists.Units"/>.</summary>
public static class UnitCodes
{
    /// <summary>C62: one (piece).</summary>
    public const string One = "C62";

    /// <summary>H87: piece.</summary>
    public const string Piece = "H87";

    /// <summary>HUR: hour.</summary>
    public const string Hour = "HUR";

    /// <summary>DAY: day.</summary>
    public const string Day = "DAY";

    /// <summary>MON: month.</summary>
    public const string Month = "MON";

    /// <summary>KGM: kilogram.</summary>
    public const string Kilogram = "KGM";

    /// <summary>MTR: metre.</summary>
    public const string Metre = "MTR";

    /// <summary>LTR: litre.</summary>
    public const string Litre = "LTR";

    /// <summary>LS: lump sum.</summary>
    public const string LumpSum = "LS";
}

/// <summary>VAT point date codes as CII uses them for BT-8 (UNTDID 2475).</summary>
public static class VatPointDateCodes
{
    /// <summary>5: date of invoice.</summary>
    public const string InvoiceDate = "5";

    /// <summary>29: date of delivery of goods to establishments/domicile/site.</summary>
    public const string DeliveryDate = "29";

    /// <summary>72: paid to date.</summary>
    public const string PaidToDate = "72";
}

/// <summary>Document type codes CII uses in <c>AdditionalReferencedDocument</c> to tell its uses apart.</summary>
public static class ReferencedDocumentTypeCodes
{
    /// <summary>50: validated tender or lot reference (BT-17).</summary>
    public const string TenderOrLot = "50";

    /// <summary>130: invoiced object identifier (BT-18, BT-128).</summary>
    public const string InvoicedObject = "130";

    /// <summary>916: additional supporting document (BG-24).</summary>
    public const string SupportingDocument = "916";
}
