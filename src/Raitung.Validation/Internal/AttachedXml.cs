using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Raitung.Validation.Internal;

/// <summary>What can be said about the content of an attachment that is declared as XML; the higher value wins.</summary>
internal enum AttachedXmlState
{
    /// <summary>Well-formed, and no element text is an XML document of its own.</summary>
    WellFormed,

    /// <summary>Not or not fully read, because of its size, its texts, a document type declaration, its encoding or its XML version.</summary>
    NotChecked,

    /// <summary>Well-formed, and the text of an element is an XML document of its own (in CDATA or escaped).</summary>
    Nested,

    /// <summary>Not well-formed XML.</summary>
    Malformed,
}

/// <summary>
/// Reads the attached XML documents of one invoice, each once and within a size limit, without DTDs and external
/// resources.
/// </summary>
internal sealed partial class AttachedXml
{
    /// <summary>The largest attachment that is read, in bytes after decoding. No encoding has more characters than bytes.</summary>
    internal const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>
    /// How many attachments and texts of one invoice may fail to parse. Each failure costs exceptions, so a small file
    /// with millions of them would keep the validator busy.
    /// </summary>
    internal const int MaxFailures = 1000;

    private int _failures;

    public AttachedXmlState Inspect(string base64)
    {
        byte[] content;
        try
        {
            content = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return AttachedXmlState.NotChecked;
        }

        if (content.Length > MaxBytes || _failures == MaxFailures)
        {
            return AttachedXmlState.NotChecked;
        }

        try
        {
            using var reader = Open(DtdProcessing.Prohibit);
            return Read(reader);
        }
        catch (XmlException exception)
        {
            // InspectText may have used up the limit in the same attachment.
            _failures = Math.Min(_failures + 1, MaxFailures);

            // The declaration is ASCII in every encoding that matters here; UTF-16 adds only zero bytes.
            var start = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 200)).Replace("\0", string.Empty, StringComparison.Ordinal);
            return IsUnknownEncoding(exception) || IsUnsupported(start, Open) ? AttachedXmlState.NotChecked : AttachedXmlState.Malformed;
        }

        XmlReader Open(DtdProcessing dtd) => XmlReader.Create(new MemoryStream(content, writable: false), Settings(dtd));
    }

    private AttachedXmlState Read(XmlReader reader)
    {
        // Text and CDATA sections without an element between them are one text, however the sender split it.
        var text = new StringBuilder();
        var state = AttachedXmlState.WellFormed;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    if (state != AttachedXmlState.Nested)
                    {
                        text.Append(reader.Value);
                    }

                    break;
                case XmlNodeType.Element or XmlNodeType.EndElement:
                    if (text.Length > 0)
                    {
                        var inspected = InspectText(text.ToString());
                        state = inspected > state ? inspected : state;
                        text.Clear();
                    }

                    break;
            }
        }

        return state;
    }

    private AttachedXmlState InspectText(string text)
    {
        // An XML declaration is only allowed at the very start.
        var document = text.Trim(' ', '\t', '\r', '\n', '\uFEFF');
        if (!document.StartsWith('<') || !document.EndsWith('>'))
        {
            return AttachedXmlState.WellFormed;
        }

        if (_failures == MaxFailures)
        {
            return AttachedXmlState.NotChecked;
        }

        try
        {
            using var reader = Open(DtdProcessing.Ignore);
            while (reader.Read())
            {
            }

            return AttachedXmlState.Nested;
        }
        catch (XmlException)
        {
            _failures++;
            return IsUnsupported(document, Open) ? AttachedXmlState.NotChecked : AttachedXmlState.WellFormed;
        }

        XmlReader Open(DtdProcessing dtd) => XmlReader.Create(new StringReader(document), Settings(dtd));
    }

    /// <summary>
    /// Tells whether reading failed for a reason that doesn't make the document malformed: the XML version, which .NET
    /// only knows as 1.0, or a DTD. A prohibited DTD throws the same exception as malformed XML, so a DTD was the
    /// reason if the root element is only within reach when it is skipped.
    /// </summary>
    private static bool IsUnsupported(string start, Func<DtdProcessing, XmlReader> open) =>
        OtherXmlVersion().IsMatch(start) || (!ReachesRoot(DtdProcessing.Prohibit, open) && ReachesRoot(DtdProcessing.Ignore, open));

    private static bool ReachesRoot(DtdProcessing dtd, Func<DtdProcessing, XmlReader> open)
    {
        try
        {
            using var reader = open(dtd);
            return reader.MoveToContent() == XmlNodeType.Element;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    // Bytes that don't fit a known encoding have a DecoderFallbackException inside, which is an ArgumentException too.
    private static bool IsUnknownEncoding(XmlException exception) =>
        exception.InnerException is NotSupportedException or ArgumentException and not DecoderFallbackException;

    private static XmlReaderSettings Settings(DtdProcessing dtd) => new()
    {
        DtdProcessing = dtd,
        XmlResolver = null,
        MaxCharactersInDocument = MaxBytes,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };

    [GeneratedRegex("""^[^<]{0,3}<\?xml\s+version\s*=\s*["']1\.(?!0["'])[0-9]+["']""", RegexOptions.CultureInvariant)]
    private static partial Regex OtherXmlVersion();
}
