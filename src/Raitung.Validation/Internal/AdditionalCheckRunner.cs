using Raitung.Schematron;
using Raitung.Schematron.XPath;

namespace Raitung.Validation.Internal;

/// <summary>Runs the <see cref="AdditionalChecks"/> on a document that passed the format check.</summary>
internal static class AdditionalCheckRunner
{
    private const string Settlement = "/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement";

    // Each expression selects a positive amount due (BT-115) only while both BT-9 and BT-20 are missing or blank.
    private static readonly Lazy<Expr> CiiAmountWithoutTerms = new(() => Query.Compile(
        $"{Settlement}[not(ram:SpecifiedTradePaymentTerms/(ram:Description | ram:DueDateDateTime)[normalize-space(.) != ''])]"
        + "/ram:SpecifiedTradeSettlementHeaderMonetarySummation/ram:DuePayableAmount[number(.) > 0]"));

    // A credit note has its due date in the payment means; the schema allows that place in an invoice too.
    private static readonly Lazy<Expr> UblAmountWithoutTerms = new(() => Query.Compile(
        "/*[not((cbc:DueDate | cac:PaymentMeans/cbc:PaymentDueDate | cac:PaymentTerms/cbc:Note)[normalize-space(.) != ''])]"
        + "/cac:LegalMonetaryTotal/cbc:PayableAmount[number(.) > 0]"));

    /// <summary>Returns the additional findings; <paramref name="published"/> holds those of the rule sets.</summary>
    public static List<ValidationFinding> Run(
        XdmDocument document, InvoiceSyntax syntax, ValidationScenario scenario, IReadOnlyList<ValidationFinding> published)
    {
        var findings = new List<ValidationFinding>();
        if (scenario != ValidationScenarios.FacturXMinimum && !published.Any(f => f is { RuleId: "BR-CO-25", Outcome: not FindingOutcome.Error }))
        {
            var expression = syntax == InvoiceSyntax.Cii ? CiiAmountWithoutTerms.Value : UblAmountWithoutTerms.Value;
            if (Query.FirstNode(expression, document) is { } amount)
            {
                findings.Add(Warning(
                    AdditionalChecks.PaymentTermsMissing,
                    "The amount due for payment (BT-115) is positive, but the invoice has neither a payment due date (BT-9) nor payment terms (BT-20).",
                    amount));
            }
        }

        return findings;
    }

    private static ValidationFinding Warning(string ruleId, string message, XdmNode node) => new()
    {
        Kind = IssueKind.BusinessRule,
        Severity = IssueSeverity.Warning,
        Outcome = FindingOutcome.Failed,
        Message = message,
        RuleId = ruleId,
        Source = AdditionalChecks.Source,
        Location = node.Path,
        LineNumber = node.Line > 0 ? node.Line : null,
        LinePosition = node.Column > 0 ? node.Column : null,
    };
}
