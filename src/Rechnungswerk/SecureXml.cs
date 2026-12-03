using System.Xml;

namespace Rechnungswerk;

/// <summary>Reader settings for untrusted invoice documents: no DTDs, no external resources.</summary>
internal static class SecureXml
{
    public static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
        CloseInput = false,
    };
}
