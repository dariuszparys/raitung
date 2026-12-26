using Raitung.Schematron;
using Raitung.Schematron.XPath;

namespace Raitung.Validation.Internal;

/// <summary>XPath expressions over an invoice document, evaluated by the Schematron engine's XPath implementation.</summary>
internal static class Query
{
    public const string Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    public const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    public const string UblInvoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public const string UblCreditNote = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public const string Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public const string Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    /// <summary>The prefixes the KoSIT scenarios and the additional checks use.</summary>
    private static readonly Dictionary<string, string> Namespaces = new(StringComparer.Ordinal)
    {
        ["rsm"] = Rsm,
        ["ram"] = Ram,
        ["invoice"] = UblInvoice,
        ["creditnote"] = UblCreditNote,
        ["cbc"] = Cbc,
        ["cac"] = Cac,
    };

    private static readonly Lazy<Expr> CiiIdentifier = new(() => Compile(
        "(/rsm:CrossIndustryInvoice/rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID)[1]"));

    private static readonly Lazy<Expr> UblIdentifier = new(() => Compile("(/*/cbc:CustomizationID)[1]"));

    public static Expr Compile(string expression)
    {
        var scope = new VariableScope();
        var expr = Parser.Parse(expression, new StaticContext(Functions.Standard, Namespaces, null), scope);
        if (scope.Size != 0)
        {
            throw new InvalidOperationException($"The expression {expression} declares variables.");
        }

        return expr;
    }

    public static bool IsTrue(Expr expression, XdmDocument document)
    {
        var focus = Focus.Of(document.Root);
        return expression.EvaluateBoolean(focus, new Frame(0, focus), new DynamicContext(document, null, null, saxonCompatible: true));
    }

    /// <summary>The syntax told by the root element, or <see langword="null"/> when it is no invoice.</summary>
    public static InvoiceSyntax? Syntax(XdmDocument document) => (document.RootElementNamespace, document.RootElementName) switch
    {
        (Rsm, "CrossIndustryInvoice") => InvoiceSyntax.Cii,
        (UblInvoice, "Invoice") => InvoiceSyntax.UblInvoice,
        (UblCreditNote, "CreditNote") => InvoiceSyntax.UblCreditNote,
        _ => null,
    };

    /// <summary>The first specification identifier (BT-24) of the document, as written.</summary>
    public static string? SpecificationIdentifier(XdmDocument document, InvoiceSyntax syntax)
    {
        var expression = syntax == InvoiceSyntax.Cii ? CiiIdentifier.Value : UblIdentifier.Value;
        return FirstNode(expression, document)?.StringValue;
    }

    /// <summary>The first node that an expression selects, or <see langword="null"/> when it selects none.</summary>
    public static XdmNode? FirstNode(Expr expression, XdmDocument document, XdmNode? context = null) =>
        Nodes(expression, document, context) is [var first, ..] ? first : null;

    /// <summary>The nodes that an expression selects from the root or a context node, in document order for a path.</summary>
    public static List<XdmNode> Nodes(Expr expression, XdmDocument document, XdmNode? context = null)
    {
        var focus = Focus.Of(context ?? document.Root);
        var result = expression.Evaluate(focus, new Frame(0, focus), new DynamicContext(document, null, null, saxonCompatible: true));
        var nodes = new List<XdmNode>(result.Count);
        for (var i = 0; i < result.Count; i++)
        {
            nodes.Add((XdmNode)result[i]);
        }

        return nodes;
    }
}
