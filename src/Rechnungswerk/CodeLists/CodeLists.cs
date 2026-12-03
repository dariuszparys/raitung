namespace Rechnungswerk.CodeLists;

/// <summary>
/// The code lists EN 16931 refers to, in the version Factur-X 1.09.2 ships for the EN 16931 profile. Each list is
/// loaded from an embedded resource on first use; <c>eng/extract-codelists.py</c> regenerates the resources.
/// </summary>
public static class CodeLists
{
    private static readonly Lazy<CodeList> s_documentTypes = Create("UNTDID-1001");
    private static readonly Lazy<CodeList> s_textSubjects = Create("UNTDID-4451");
    private static readonly Lazy<CodeList> s_itemClassifications = Create("UNTDID-7143");
    private static readonly Lazy<CodeList> s_countries = Create("ISO-3166-1");
    private static readonly Lazy<CodeList> s_units = Create("UNECE-REC20-REC21");
    private static readonly Lazy<CodeList> s_vatCategories = Create("UNTDID-5305");
    private static readonly Lazy<CodeList> s_allowanceReasons = Create("UNTDID-5189");
    private static readonly Lazy<CodeList> s_chargeReasons = Create("UNTDID-7161");
    private static readonly Lazy<CodeList> s_referenceQualifiers = Create("UNTDID-1153");
    private static readonly Lazy<CodeList> s_identifierSchemes = Create("ISO-6523-ICD");
    private static readonly Lazy<CodeList> s_electronicAddressSchemes = Create("EAS");
    private static readonly Lazy<CodeList> s_mimeCodes = Create("MIME");
    private static readonly Lazy<CodeList> s_currencies = Create("ISO-4217");
    private static readonly Lazy<CodeList> s_paymentMeans = Create("UNTDID-4461");
    private static readonly Lazy<CodeList> s_vatExemptionReasons = Create("VATEX");
    private static readonly Lazy<CodeList> s_vatPointDateCodes = Create("UNTDID-2475");

    /// <summary>Document types for BT-3 (UNTDID 1001, subset allowed by EN 16931).</summary>
    public static CodeList DocumentTypes => s_documentTypes.Value;

    /// <summary>Text subject qualifiers for BT-21 (UNTDID 4451).</summary>
    public static CodeList TextSubjects => s_textSubjects.Value;

    /// <summary>Item classification schemes for BT-158 (UNTDID 7143).</summary>
    public static CodeList ItemClassificationSchemes => s_itemClassifications.Value;

    /// <summary>Country codes (ISO 3166-1 alpha-2).</summary>
    public static CodeList Countries => s_countries.Value;

    /// <summary>Units of measure for BT-130 and BT-150 (UN/ECE Recommendations 20 and 21).</summary>
    public static CodeList Units => s_units.Value;

    /// <summary>VAT categories (UNTDID 5305, subset allowed by EN 16931).</summary>
    public static CodeList VatCategories => s_vatCategories.Value;

    /// <summary>Allowance reasons for BT-98 and BT-140 (UNTDID 5189).</summary>
    public static CodeList AllowanceReasons => s_allowanceReasons.Value;

    /// <summary>Charge reasons for BT-105 and BT-145 (UNTDID 7161).</summary>
    public static CodeList ChargeReasons => s_chargeReasons.Value;

    /// <summary>Reference qualifiers for the schemes of BT-18 and BT-128 (UNTDID 1153).</summary>
    public static CodeList ReferenceQualifiers => s_referenceQualifiers.Value;

    /// <summary>Identifier schemes (ISO 6523 ICD).</summary>
    public static CodeList IdentifierSchemes => s_identifierSchemes.Value;

    /// <summary>Electronic address schemes for BT-34 and BT-49 (EAS).</summary>
    public static CodeList ElectronicAddressSchemes => s_electronicAddressSchemes.Value;

    /// <summary>MIME codes allowed for attachments (BT-125).</summary>
    public static CodeList MimeCodes => s_mimeCodes.Value;

    /// <summary>Currency codes (ISO 4217).</summary>
    public static CodeList Currencies => s_currencies.Value;

    /// <summary>Payment means for BT-81 (UNTDID 4461).</summary>
    public static CodeList PaymentMeans => s_paymentMeans.Value;

    /// <summary>VAT exemption reason codes for BT-121 (VATEX).</summary>
    public static CodeList VatExemptionReasons => s_vatExemptionReasons.Value;

    /// <summary>VAT point date codes for BT-8 as CII uses them (UNTDID 2475).</summary>
    public static CodeList VatPointDateCodes => s_vatPointDateCodes.Value;

    /// <summary>All bundled lists.</summary>
    public static ValueList<CodeList> All =>
    [
        DocumentTypes, TextSubjects, ItemClassificationSchemes, Countries, Units, VatCategories, AllowanceReasons,
        ChargeReasons, ReferenceQualifiers, IdentifierSchemes, ElectronicAddressSchemes, MimeCodes, Currencies,
        PaymentMeans, VatExemptionReasons, VatPointDateCodes,
    ];

    private static Lazy<CodeList> Create(string name) => new(() => CodeList.Load(name));
}
