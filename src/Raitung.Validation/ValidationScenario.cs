using System.Collections.Frozen;
using Raitung.CodeLists;
using Raitung.Schematron;
using Raitung.Schematron.XPath;
using Raitung.Validation.Internal;

namespace Raitung.Validation;

/// <summary>The XML syntax of an invoice document, told by its root element.</summary>
public enum InvoiceSyntax
{
    /// <summary>UN/CEFACT Cross Industry Invoice (<c>rsm:CrossIndustryInvoice</c>), as in Factur-X, ZUGFeRD and XRechnung.</summary>
    Cii,

    /// <summary>OASIS UBL 2.1 invoice (<c>Invoice</c>).</summary>
    UblInvoice,

    /// <summary>OASIS UBL 2.1 credit note (<c>CreditNote</c>).</summary>
    UblCreditNote,
}

/// <summary>
/// What to check a document against: the schema and the Schematron rule sets for one syntax and specification
/// identifier (BT-24), with the severity overrides of the KoSIT validator configuration. The predefined scenarios
/// are in <see cref="ValidationScenarios"/>.
/// </summary>
public sealed class ValidationScenario
{
    private readonly Lazy<Expr> _match;

    internal ValidationScenario(
        string name,
        InvoiceSyntax syntax,
        ValueList<string> specificationIdentifiers,
        string match,
        FormatCheck schema,
        RuleSource[] ruleSources,
        FrozenDictionary<string, IssueSeverity>? customLevels = null)
    {
        Name = name;
        Syntax = syntax;
        SpecificationIdentifiers = specificationIdentifiers;
        Match = match;
        FormatCheck = schema;
        RuleSources = ruleSources;
        RuleSets = ruleSources.Select(r => r.Name).ToValueList();
        CustomLevels = customLevels ?? FrozenDictionary<string, IssueSeverity>.Empty;
        _match = new Lazy<Expr>(() => Query.Compile(match));
    }

    /// <summary>The name; for the scenarios of the KoSIT configuration the name it uses there.</summary>
    public string Name { get; }

    /// <summary>The syntax (root element) the scenario applies to.</summary>
    public InvoiceSyntax Syntax { get; }

    /// <summary>The specification identifiers (BT-24) that select the scenario. Empty when the syntax alone selects it.</summary>
    public ValueList<string> SpecificationIdentifiers { get; }

    /// <summary>The schema that checks the format.</summary>
    public string Schema => FormatCheck.Name;

    /// <summary>The names of the Schematron rule sets, in the order they run.</summary>
    public ValueList<string> RuleSets { get; }

    /// <summary>
    /// Severities that replace the one derived from a rule's flag, by rule identifier, as the KoSIT configuration
    /// defines them (<c>customLevel</c>): some errors become warnings or information, some warnings errors.
    /// </summary>
    public IReadOnlyDictionary<string, IssueSeverity> CustomLevels { get; }

    /// <summary>The XPath that tells whether a document belongs to the scenario (KoSIT's <c>match</c>).</summary>
    internal string Match { get; }

    internal FormatCheck FormatCheck { get; }

    internal RuleSource[] RuleSources { get; }

    internal bool Matches(XdmDocument document) => Query.IsTrue(_match.Value, document);

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>
/// The predefined scenarios: the Factur-X / ZUGFeRD profiles with the FeRD rules, and the scenarios of the KoSIT
/// validator configuration for XRechnung 3.0.2 (release 2026-08-31) with the CEN EN 16931 1.3.16 and XRechnung
/// 2.6.0 rules. The Factur-X scenarios apply the release in <see cref="InvoiceValidatorOptions.FacturXRelease"/>:
/// Factur-X 1.09.2 unless the caller selects 1.10.
/// </summary>
public static class ValidationScenarios
{
    private const string FacturXGuideline =
        "rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID/text()";

    private const string XRechnung = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
    private const string XRechnungExtension = XRechnung + "#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0";
    private const string XRechnungCvd = XRechnung + "#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9";
    private const string En16931 = "urn:cen.eu:en16931:2017";

    /// <summary>Factur-X / ZUGFeRD MINIMUM: FeRD XSD and FeRD rules of the profile.</summary>
    public static ValidationScenario FacturXMinimum { get; } = FacturX(InvoiceProfiles.Minimum, "MINIMUM");

    /// <summary>Factur-X / ZUGFeRD BASIC WL: FeRD XSD and FeRD rules of the profile.</summary>
    public static ValidationScenario FacturXBasicWl { get; } = FacturX(InvoiceProfiles.BasicWl, "BASIC-WL");

    /// <summary>Factur-X / ZUGFeRD BASIC: FeRD XSD and FeRD rules of the profile.</summary>
    public static ValidationScenario FacturXBasic { get; } = FacturX(InvoiceProfiles.Basic, "BASIC");

    /// <summary>
    /// Factur-X / ZUGFeRD EN 16931 (BT-24 <c>urn:cen.eu:en16931:2017</c> in CII): FeRD XSD and FeRD rules of the
    /// profile, which contain the EN 16931 rules for CII. This is what Mustang checks; the KoSIT validator checks
    /// the same identifier with <see cref="En16931Cii"/> instead.
    /// </summary>
    public static ValidationScenario FacturXEn16931 { get; } = FacturX(InvoiceProfiles.En16931, "EN16931");

    /// <summary>Factur-X / ZUGFeRD EXTENDED: FeRD XSD and FeRD rules of the profile.</summary>
    public static ValidationScenario FacturXExtended { get; } = FacturX(InvoiceProfiles.Extended, "EXTENDED");

    /// <summary>KoSIT "EN16931 XRechnung (UBL Invoice)".</summary>
    public static ValidationScenario XRechnungUblInvoice { get; } = new(
        "EN16931 XRechnung (UBL Invoice)",
        InvoiceSyntax.UblInvoice,
        [XRechnung],
        $"exists(/invoice:Invoice/cbc:CustomizationID[ . = '{XRechnung}'])",
        FormatCheck.UblInvoice,
        [RuleSource.CenUbl, RuleSource.XRechnungUbl],
        Levels(("BR-CL-23", IssueSeverity.Warning), ("BR-CL-21", IssueSeverity.Warning), ("UBL-CR-646", IssueSeverity.Error)));

    /// <summary>KoSIT "EN16931 XRechnung Extension (UBL Invoice)".</summary>
    public static ValidationScenario XRechnungExtensionUblInvoice { get; } = new(
        "EN16931 XRechnung Extension (UBL Invoice)",
        InvoiceSyntax.UblInvoice,
        [XRechnungExtension],
        $"exists(/invoice:Invoice/cbc:CustomizationID[ . = '{XRechnungExtension}'])",
        FormatCheck.UblInvoice,
        [RuleSource.CenUbl, RuleSource.XRechnungUbl],
        Levels(
            ("BR-CL-21", IssueSeverity.Information),
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-24", IssueSeverity.Information),
            ("BR-CL-10", IssueSeverity.Information),
            ("BR-CL-11", IssueSeverity.Information),
            ("BR-CL-25", IssueSeverity.Information),
            ("BR-CL-26", IssueSeverity.Information),
            ("BR-CO-16", IssueSeverity.Information),
            ("UBL-CR-470", IssueSeverity.Information),
            ("UBL-CR-646", IssueSeverity.Information)));

    /// <summary>KoSIT "EN16931 XRechnung CVD (UBL Invoice)".</summary>
    public static ValidationScenario XRechnungCvdUblInvoice { get; } = new(
        "EN16931 XRechnung CVD (UBL Invoice)",
        InvoiceSyntax.UblInvoice,
        [XRechnungCvd],
        $"exists(/invoice:Invoice/cbc:CustomizationID[ . = '{XRechnungCvd}'])",
        FormatCheck.UblInvoice,
        [RuleSource.CenUbl, RuleSource.XRechnungUbl],
        Levels(
            ("BR-CL-13", IssueSeverity.Information),
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-21", IssueSeverity.Warning),
            ("UBL-CR-646", IssueSeverity.Error)));

    /// <summary>KoSIT "EN16931 XRechnung (UBL CreditNote)".</summary>
    public static ValidationScenario XRechnungUblCreditNote { get; } = new(
        "EN16931 XRechnung (UBL CreditNote)",
        InvoiceSyntax.UblCreditNote,
        [XRechnung],
        $"exists(/creditnote:CreditNote[ cbc:CustomizationID/text() = '{XRechnung}'])",
        FormatCheck.UblCreditNote,
        [RuleSource.CenUbl, RuleSource.XRechnungUbl],
        Levels(("BR-CL-23", IssueSeverity.Warning), ("BR-CL-21", IssueSeverity.Warning)));

    /// <summary>KoSIT "EN16931 XRechnung CVD (UBL CreditNote)".</summary>
    public static ValidationScenario XRechnungCvdUblCreditNote { get; } = new(
        "EN16931 XRechnung CVD (UBL CreditNote)",
        InvoiceSyntax.UblCreditNote,
        [XRechnungCvd],
        $"exists(/creditnote:CreditNote[ cbc:CustomizationID/text() = '{XRechnungCvd}'])",
        FormatCheck.UblCreditNote,
        [RuleSource.CenUbl, RuleSource.XRechnungUbl],
        Levels(
            ("BR-CL-13", IssueSeverity.Information),
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-21", IssueSeverity.Warning),
            ("UBL-CR-646", IssueSeverity.Error)));

    /// <summary>KoSIT "EN16931 XRechnung (CII)"; also the Factur-X / ZUGFeRD profile XRECHNUNG.</summary>
    public static ValidationScenario XRechnungCii { get; } = new(
        "EN16931 XRechnung (CII)",
        InvoiceSyntax.Cii,
        [XRechnung],
        $"exists(/rsm:CrossIndustryInvoice[{FacturXGuideline} = '{XRechnung}'])",
        FormatCheck.CiiD16B,
        [RuleSource.CenCii, RuleSource.XRechnungCii],
        Levels(
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-21", IssueSeverity.Warning),
            ("CII-SR-452", IssueSeverity.Error),
            ("CII-SR-453", IssueSeverity.Error),
            ("CII-SR-454", IssueSeverity.Error),
            ("CII-SR-465", IssueSeverity.Error),
            ("CII-SR-466", IssueSeverity.Error),
            ("CII-SR-475", IssueSeverity.Information),
            ("CII-SR-476", IssueSeverity.Information)));

    /// <summary>KoSIT "EN16931 XRechnung Extension (CII)".</summary>
    public static ValidationScenario XRechnungExtensionCii { get; } = new(
        "EN16931 XRechnung Extension (CII)",
        InvoiceSyntax.Cii,
        [XRechnungExtension],
        $"exists(/rsm:CrossIndustryInvoice[{FacturXGuideline} = '{XRechnungExtension}'])",
        FormatCheck.CiiD16B,
        [RuleSource.CenCii, RuleSource.XRechnungCii],
        Levels(
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-21", IssueSeverity.Information),
            ("BR-CL-11", IssueSeverity.Information),
            ("BR-CL-10", IssueSeverity.Information),
            ("BR-CL-24", IssueSeverity.Information),
            ("BR-CL-25", IssueSeverity.Information),
            ("BR-CL-26", IssueSeverity.Information),
            ("CII-SR-452", IssueSeverity.Error),
            ("CII-SR-453", IssueSeverity.Error),
            ("CII-SR-454", IssueSeverity.Error),
            ("CII-SR-465", IssueSeverity.Error),
            ("CII-SR-466", IssueSeverity.Error),
            ("CII-SR-475", IssueSeverity.Information),
            ("CII-SR-476", IssueSeverity.Information)));

    /// <summary>KoSIT "EN16931 XRechnung CVD (CII)".</summary>
    public static ValidationScenario XRechnungCvdCii { get; } = new(
        "EN16931 XRechnung CVD (CII)",
        InvoiceSyntax.Cii,
        [XRechnungCvd],
        $"exists(/rsm:CrossIndustryInvoice[{FacturXGuideline} = '{XRechnungCvd}'])",
        FormatCheck.CiiD16B,
        [RuleSource.CenCii, RuleSource.XRechnungCii],
        Levels(
            ("BR-CL-13", IssueSeverity.Information),
            ("BR-CL-23", IssueSeverity.Warning),
            ("BR-CL-21", IssueSeverity.Warning),
            ("CII-SR-452", IssueSeverity.Error),
            ("CII-SR-453", IssueSeverity.Error),
            ("CII-SR-454", IssueSeverity.Error),
            ("CII-SR-465", IssueSeverity.Error),
            ("CII-SR-466", IssueSeverity.Error),
            ("CII-SR-475", IssueSeverity.Information),
            ("CII-SR-476", IssueSeverity.Information)));

    /// <summary>KoSIT "EN16931 (UBL Invoice)": UBL 2.1 XSD and the CEN rules only.</summary>
    public static ValidationScenario En16931UblInvoice { get; } = new(
        "EN16931 (UBL Invoice)",
        InvoiceSyntax.UblInvoice,
        [En16931],
        $"exists(/invoice:Invoice[ cbc:CustomizationID/text() = '{En16931}' ])",
        FormatCheck.UblInvoice,
        [RuleSource.CenUbl]);

    /// <summary>KoSIT "EN16931 (UBL CreditNote)": UBL 2.1 XSD and the CEN rules only.</summary>
    public static ValidationScenario En16931UblCreditNote { get; } = new(
        "EN16931 (UBL CreditNote)",
        InvoiceSyntax.UblCreditNote,
        [En16931],
        $"exists(/creditnote:CreditNote[cbc:CustomizationID/text() = '{En16931}'])",
        FormatCheck.UblCreditNote,
        [RuleSource.CenUbl]);

    /// <summary>
    /// KoSIT "EN16931 (CII)": CII D16B XSD and the CEN rules only. Not in <see cref="Default"/>, where the same
    /// identifier selects <see cref="FacturXEn16931"/>; in <see cref="KoSit"/>.
    /// </summary>
    public static ValidationScenario En16931Cii { get; } = new(
        "EN16931 (CII)",
        InvoiceSyntax.Cii,
        [En16931],
        $"exists(/rsm:CrossIndustryInvoice[ {FacturXGuideline} = '{En16931}'])",
        FormatCheck.CiiD16B,
        [RuleSource.CenCii]);

    /// <summary>
    /// The scenarios of the KoSIT validator configuration for XRechnung 3.0.2, in its order: what the KoSIT validator
    /// checks, with the same verdicts.
    /// </summary>
    public static ValueList<ValidationScenario> KoSit { get; } =
    [
        XRechnungUblInvoice, XRechnungExtensionUblInvoice, XRechnungCvdUblInvoice, XRechnungUblCreditNote,
        XRechnungCvdUblCreditNote, XRechnungCii, XRechnungExtensionCii, XRechnungCvdCii, En16931UblInvoice,
        En16931UblCreditNote, En16931Cii,
    ];

    /// <summary>
    /// The default: the Factur-X / ZUGFeRD profiles with the FeRD rules (as Mustang checks them), then the KoSIT
    /// scenarios except <see cref="En16931Cii"/>, whose identifier is the Factur-X EN 16931 profile's.
    /// </summary>
    public static ValueList<ValidationScenario> Default { get; } =
    [
        FacturXMinimum, FacturXBasicWl, FacturXBasic, FacturXEn16931, FacturXExtended,
        .. KoSit.Where(s => s != En16931Cii),
    ];

    /// <summary>
    /// OpenPeppol BIS Billing for UBL 2.1 Invoice and CreditNote. The root selects the scenario so that
    /// the rules can diagnose missing or incorrect identifiers. Supply the rules through <see cref="InvoiceValidatorOptions.PeppolBillingRules"/>.
    /// </summary>
    public static ValueList<ValidationScenario> PeppolBilling { get; } =
    [
        new("Peppol BIS Billing (UBL Invoice)", InvoiceSyntax.UblInvoice, [], "true()", FormatCheck.UblInvoice,
            [RuleSource.PeppolCen, RuleSource.PeppolBilling]),
        new("Peppol BIS Billing (UBL CreditNote)", InvoiceSyntax.UblCreditNote, [], "true()", FormatCheck.UblCreditNote,
            [RuleSource.PeppolCen, RuleSource.PeppolBilling]),
    ];

    private static ValidationScenario FacturX(InvoiceProfile profile, string rules)
    {
        var identifiers = new[] { profile.SpecificationIdentifier }.Concat(profile.AlternativeIdentifiers).ToValueList();
        var literals = string.Join(", ", identifiers.Select(i => $"'{i}'"));
        return new ValidationScenario(
            $"Factur-X {profile.Name}",
            InvoiceSyntax.Cii,
            identifiers,
            $"exists(/rsm:CrossIndustryInvoice[{FacturXGuideline} = ({literals})])",
            FormatCheck.ForProfile(profile),
            [RuleSource.Ferd(rules)]);
    }

    private static FrozenDictionary<string, IssueSeverity> Levels(params (string Rule, IssueSeverity Severity)[] levels) =>
        levels.ToFrozenDictionary(l => l.Rule, l => l.Severity, StringComparer.Ordinal);
}
