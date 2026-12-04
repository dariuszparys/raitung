namespace Rechnungswerk.Ubl;

/// <summary>The XML namespaces of OASIS UBL 2.1 that EN 16931 uses.</summary>
public static class UblNamespaces
{
    /// <summary>The namespace of the <c>Invoice</c> document.</summary>
    public const string Invoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";

    /// <summary>The namespace of the <c>CreditNote</c> document.</summary>
    public const string CreditNote = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";

    /// <summary>Common aggregate components (prefix <c>cac</c>).</summary>
    public const string Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    /// <summary>Common basic components (prefix <c>cbc</c>).</summary>
    public const string Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
}
