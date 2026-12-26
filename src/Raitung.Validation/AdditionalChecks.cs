namespace Raitung.Validation;

/// <summary>
/// The source and rule identifiers of the checks that Raitung adds to the published rule sets. Their findings follow
/// those of the rule sets in <see cref="InvoiceValidationReport.Findings"/>, are never errors and never change
/// <see cref="InvoiceValidationReport.Status"/>.
/// </summary>
/// <remarks>
/// The checks run when the document passed the format check and a scenario matched.
/// <see cref="InvoiceValidationReport.RuleSets"/> doesn't list them. To get only the published results, leave out the
/// findings whose <see cref="ValidationFinding.Source"/> is <see cref="Source"/>.
/// </remarks>
public static class AdditionalChecks
{
    /// <summary>The <see cref="ValidationFinding.Source"/> of every finding from these checks.</summary>
    public const string Source = "Raitung";

    /// <summary>
    /// A warning: the amount due for payment (BT-115) is positive, but the invoice has neither a payment due date (BT-9)
    /// nor payment terms (BT-20). EN 16931 requires one of them (BR-CO-25), but several published rule sets don't check
    /// it. The finding is left out when a rule set reported BR-CO-25 itself, and for the Factur-X profile MINIMUM, which
    /// has neither term. An empty or blank value counts as missing.
    /// </summary>
    public const string PaymentTermsMissing = "RAITUNG-PAYMENT-TERMS-MISSING";
}
