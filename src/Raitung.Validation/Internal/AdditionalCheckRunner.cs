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

    private static readonly Lazy<Expr> CiiAttachments = new(() => Query.Compile(
        "/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeAgreement/ram:AdditionalReferencedDocument/ram:AttachmentBinaryObject"));

    private static readonly Lazy<Expr> UblAttachments = new(() => Query.Compile(
        "/*/cac:AdditionalDocumentReference/cac:Attachment/cbc:EmbeddedDocumentBinaryObject"));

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
                findings.Add(Finding(
                    AdditionalChecks.PaymentTermsMissing,
                    IssueSeverity.Warning,
                    "The amount due for payment (BT-115) is positive, but the invoice has neither a payment due date (BT-9) nor payment terms (BT-20).",
                    amount));
            }
        }

        if (scenario.RuleSources.Any(source => source == RuleSource.XRechnungCii || source == RuleSource.XRechnungUbl))
        {
            var attachments = Query.Nodes(syntax == InvoiceSyntax.Cii ? CiiAttachments.Value : UblAttachments.Value, document);
            CheckNames(attachments, findings);
            if (scenario == ValidationScenarios.XRechnungExtensionCii || scenario == ValidationScenarios.XRechnungExtensionUblInvoice)
            {
                CheckXml(attachments, findings);
            }
        }

        return findings;
    }

    /// <summary>BR-DE-22 as written ignores case; the published rule only finds names that are exactly the same.</summary>
    private static void CheckNames(List<XdmNode> attachments, List<ValidationFinding> findings)
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var ignoringCase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in attachments)
        {
            if (Attribute(attachment, "filename") is { } name && exact.Add(name) && !ignoringCase.Add(name))
            {
                findings.Add(Finding(
                    AdditionalChecks.AttachmentNameCase,
                    IssueSeverity.Warning,
                    "The file name of this attachment (BT-125) differs from an earlier one only in upper and lower case. XRechnung requires unique names regardless of case (BR-DE-22).",
                    attachment));
            }
        }
    }

    /// <summary>The published BR-DEX-01 only looks at the MIME code; its note also restricts the content.</summary>
    private static void CheckXml(List<XdmNode> attachments, List<ValidationFinding> findings)
    {
        var reader = new AttachedXml();
        foreach (var attachment in attachments.Where(a => Attribute(a, "mimeCode") == "application/xml"))
        {
            findings.Add(reader.Inspect(attachment.StringValue) switch
            {
                AttachedXmlState.Malformed => Finding(
                    AdditionalChecks.AttachmentXmlMalformed,
                    IssueSeverity.Warning,
                    "This attachment (BT-125) is declared as application/xml, but its content is not well-formed XML with valid namespace prefixes.",
                    attachment),
                AttachedXmlState.Nested => Finding(
                    AdditionalChecks.AttachmentXmlNested,
                    IssueSeverity.Warning,
                    "This XML attachment (BT-125) has an element whose text is an XML document of its own. The XRechnung extension doesn't allow that (BR-DEX-01).",
                    attachment),
                AttachedXmlState.WellFormed => Finding(
                    AdditionalChecks.AttachmentXmlWellFormed,
                    IssueSeverity.Information,
                    "This XML attachment (BT-125) is well-formed, and no element text is an XML document of its own. Whether the recipient can process it cannot be established.",
                    attachment),
                _ => Finding(
                    AdditionalChecks.AttachmentXmlNotChecked,
                    IssueSeverity.Information,
                    "The content of this XML attachment (BT-125) was not fully checked, because of its size, the number of texts that look like XML, a document type declaration, its encoding or its XML version.",
                    attachment),
            });
        }
    }

    private static string? Attribute(XdmNode element, string name) =>
        element.Attributes.FirstOrDefault(a => a.NamespaceUri.Length == 0 && a.LocalName == name)?.StringValue;

    private static ValidationFinding Finding(string ruleId, IssueSeverity severity, string message, XdmNode node) => new()
    {
        Kind = IssueKind.BusinessRule,
        Severity = severity,
        Outcome = FindingOutcome.Failed,
        Message = message,
        RuleId = ruleId,
        Source = AdditionalChecks.Source,
        Location = node.Path,
        LineNumber = node.Line > 0 ? node.Line : null,
        LinePosition = node.Column > 0 ? node.Column : null,
    };
}
