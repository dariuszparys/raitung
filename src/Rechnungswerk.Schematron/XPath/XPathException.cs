namespace Rechnungswerk.Schematron.XPath;

/// <summary>A dynamic error raised while evaluating an expression: the third outcome besides "holds" and "violated".</summary>
internal sealed class XPathException : Exception
{
    public XPathException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>A syntax error or an unsupported construct, found when an expression is compiled.</summary>
internal sealed class XPathStaticException : Exception
{
    public XPathStaticException(string code, string message, int position)
        : base(message)
    {
        Code = code;
        Position = position;
    }

    public string Code { get; }

    /// <summary>The 0-based character position in the expression.</summary>
    public int Position { get; }
}

/// <summary>The XPath and XSLT error codes the engine raises.</summary>
internal static class ErrorCodes
{
    public const string XPST0003 = "XPST0003";
    public const string XPST0008 = "XPST0008";
    public const string XPST0017 = "XPST0017";
    public const string XPST0051 = "XPST0051";
    public const string XPST0081 = "XPST0081";
    public const string XPDY0002 = "XPDY0002";
    public const string XPTY0004 = "XPTY0004";
    public const string XPTY0018 = "XPTY0018";
    public const string XPTY0019 = "XPTY0019";
    public const string XPTY0020 = "XPTY0020";
    public const string FOAR0001 = "FOAR0001";
    public const string FOAR0002 = "FOAR0002";
    public const string FOCA0002 = "FOCA0002";
    public const string FOCH0001 = "FOCH0001";
    public const string FODC0002 = "FODC0002";
    public const string FORG0001 = "FORG0001";
    public const string FORG0003 = "FORG0003";
    public const string FORG0004 = "FORG0004";
    public const string FORG0005 = "FORG0005";
    public const string FORG0006 = "FORG0006";
    public const string FOCH0002 = "FOCH0002";
    public const string FORX0001 = "FORX0001";
    public const string FORX0002 = "FORX0002";
    public const string FORX0003 = "FORX0003";
    public const string FORX0004 = "FORX0004";
    public const string XTDE0640 = "XTDE0640";
    public const string XTDE3160 = "XTDE3160";
    public const string Unsupported = "RWSC0001";
    public const string RecursionLimit = "RWSC0002";
}
