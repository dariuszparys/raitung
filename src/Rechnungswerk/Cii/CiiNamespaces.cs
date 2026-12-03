namespace Rechnungswerk.Cii;

/// <summary>The namespaces of UN/CEFACT Cross Industry Invoice (D22B as profiled by Factur-X).</summary>
public static class CiiNamespaces
{
    /// <summary>The root namespace (prefix <c>rsm</c>).</summary>
    public const string Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";

    /// <summary>Reusable aggregate business information entities (prefix <c>ram</c>).</summary>
    public const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    /// <summary>Unqualified data types (prefix <c>udt</c>).</summary>
    public const string Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    /// <summary>Qualified data types (prefix <c>qdt</c>).</summary>
    public const string Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    /// <summary>The local name of the root element.</summary>
    public const string RootElement = "CrossIndustryInvoice";
}
