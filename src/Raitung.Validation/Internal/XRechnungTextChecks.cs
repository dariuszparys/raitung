using System.Xml;
using Raitung.Schematron;
using Raitung.Schematron.XPath;

namespace Raitung.Validation.Internal;

/// <summary>
/// XRechnung checks on texts and bytes as received: cash discount lines, the encoding, the delivery postcode and the
/// descriptions of third party payments.
/// </summary>
internal static class XRechnungTextChecks
{
    // The nodes that the published BR-DE-18 reads.
    private static readonly Lazy<Expr> CiiTerms = new(() => Query.Compile(
        "/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradePaymentTerms/ram:Description[1]"));

    private static readonly Lazy<Expr> UblTerms = new(() => Query.Compile("/*/cac:PaymentTerms/cbc:Note[1]"));

    private static readonly Lazy<Expr> CiiPostcodes = new(() => Query.Compile(
        "/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeDelivery/ram:ShipToTradeParty/ram:PostalTradeAddress/ram:PostcodeCode"));

    private static readonly Lazy<Expr> UblPostcodes = new(() => Query.Compile("/*/cac:Delivery/cac:DeliveryLocation/cac:Address/cbc:PostalZone"));

    private static readonly Lazy<Expr> CiiCountry = new(() => Query.Compile("ram:CountryID"));

    private static readonly Lazy<Expr> UblCountry = new(() => Query.Compile("cac:Country/cbc:IdentificationCode"));

    private static readonly Lazy<Expr> Descriptions = new(() => Query.Compile("/invoice:Invoice/cac:PrepaidPayment/cbc:InstructionID"));

    /// <summary>Payment terms and line numbers of the cash discount lines with white space around them, which BR-DE-18 rules out.</summary>
    public static IEnumerable<(XdmNode Terms, int Line)> SpacedDiscountLines(XdmDocument document, bool cii)
    {
        foreach (var terms in Query.Nodes(cii ? CiiTerms.Value : UblTerms.Value, document))
        {
            // The published rule splits at the same places and then compares each line without the outer white space.
            var lines = terms.StringValue.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = Trim(lines[i]);
                if (trimmed.StartsWith('#') && trimmed.Length < lines[i].Length)
                {
                    yield return (terms, i + 1);
                }
            }
        }
    }

    /// <summary>Delivery postcodes (BT-78) that are none: without a letter or digit, or in Germany without exactly five digits.</summary>
    public static IEnumerable<(XdmNode Postcode, bool German)> WrongPostcodes(XdmDocument document, bool cii)
    {
        foreach (var node in Query.Nodes(cii ? CiiPostcodes.Value : UblPostcodes.Value, document))
        {
            var postcode = Trim(node.StringValue);
            if (postcode.Length == 0)
            {
                continue; // BR-DE-11 reports it.
            }

            var country = node.Parent is { } address ? Query.FirstNode(cii ? CiiCountry.Value : UblCountry.Value, document, address) : null;
            var german = country is not null && Trim(country.StringValue) == "DE";
            if (german ? postcode.Length != 5 || !postcode.All(char.IsAsciiDigit) : !postcode.Any(char.IsLetterOrDigit))
            {
                yield return (node, german);
            }
        }
    }

    /// <summary>Third party payment descriptions (BT-DEX-003) that an earlier payment already has. Missing ones are left to BR-DEX-12.</summary>
    public static IEnumerable<XdmNode> RepeatedDescriptions(XdmDocument document)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return Query.Nodes(Descriptions.Value, document).Where(node => Trim(node.StringValue) is { Length: > 0 } text && !seen.Add(text));
    }

    /// <summary>
    /// Tells whether a well-formed document is encoded in UTF-8, by its first bytes and its XML declaration. Any other
    /// declared name counts as another encoding. The name is only compared, because the reader accepts names that
    /// <c>Encoding.GetEncoding</c> refuses.
    /// </summary>
    public static bool IsUtf8(byte[] xml)
    {
        // Without a declaration, only a byte order mark or the zero bytes around "<" can say that it is not UTF-8.
        if (xml.Length < 2 || xml[0] is 0 or 0xFE or 0xFF || xml[1] == 0)
        {
            return false;
        }

        using var reader = XmlReader.Create(new MemoryStream(xml, writable: false), XdmDocument.ReaderSettings());
        return !reader.Read()
            || reader.NodeType != XmlNodeType.XmlDeclaration
            || reader.GetAttribute("encoding") is not { } name
            || name.Equals("utf-8", StringComparison.OrdinalIgnoreCase);
    }

    private static string Trim(string text) => text.Trim(' ', '\t', '\r', '\n');
}
