using Raitung.Cii;

namespace Raitung.Validation;

/// <summary>Settings of an <see cref="InvoiceValidator"/>.</summary>
public sealed record InvoiceValidatorOptions
{
    /// <summary>
    /// The CEN EN 16931 rules (EUPL-1.2, not bundled). Without them the XRechnung and EN 16931 scenarios never report
    /// <see cref="ValidationStatus.Valid"/>: a document without errors in the other rule sets is
    /// <see cref="ValidationStatus.NotCheckable"/> with <see cref="NotCheckableReason.RulesNotSupplied"/>.
    /// </summary>
    public CenRules? CenRules { get; init; }

    /// <summary>The paired UBL rule files used by <see cref="ValidationScenarios.PeppolBilling"/>.</summary>
    public PeppolBillingRules? PeppolBillingRules { get; init; }

    /// <summary>
    /// The Factur-X / ZUGFeRD release whose embedded profile schemas, rules and code lists the Factur-X scenarios
    /// apply. The default is <see cref="Cii.FacturXRelease.V110"/>, which applies from 4 January 2027. Raitung 1.x
    /// used <see cref="Cii.FacturXRelease.V1092"/>, so select that to reproduce its verdicts. Both releases use the
    /// same specification identifiers, so the document does not select the release.
    /// <see cref="RuleSetResult.Version"/> reports the release that was applied.
    /// </summary>
    public FacturXRelease FacturXRelease { get; init; } = FacturXRelease.V110;

    /// <summary>
    /// The scenarios to choose from, in order. The first matching scenario applies. The default is
    /// <see cref="ValidationScenarios.Default"/>. Select <see cref="ValidationScenarios.KoSit"/> to match the
    /// KoSIT validator or <see cref="ValidationScenarios.PeppolBilling"/> when expecting a Peppol UBL document.
    /// </summary>
    public ValueList<ValidationScenario> Scenarios { get; init; } = ValidationScenarios.Default;

    /// <summary>
    /// Whether the rules are evaluated as Saxon evaluates them where Saxon departs from the XPath specification
    /// (default <see langword="true"/>, which gives the verdicts of the KoSIT validator and Mustang). Every departure
    /// that changes a result is listed in <see cref="InvoiceValidationReport.Notices"/>.
    /// </summary>
    public bool SaxonCompatible { get; init; } = true;
}
