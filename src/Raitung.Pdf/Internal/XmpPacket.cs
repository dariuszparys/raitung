using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Raitung.Pdf.Internal;

/// <summary>The values of the Factur-X XMP block (<c>fx</c> prefix).</summary>
internal sealed record FacturXMetadata(string DocumentType, string DocumentFileName, string Version, string ConformanceLevel);

/// <summary>The distinct values of each invoice property in a PDF's XMP; more than one when the packet contradicts itself.</summary>
/// <param name="DocumentType">The values of <c>DocumentType</c>.</param>
/// <param name="DocumentFileName">The values of <c>DocumentFileName</c>, compared without case.</param>
/// <param name="Version">The values of <c>Version</c>.</param>
/// <param name="ConformanceLevel">The values of <c>ConformanceLevel</c>.</param>
/// <param name="HasFacturX">Whether the packet has a block of Factur-X or ZUGFeRD 2.1 and later.</param>
/// <param name="HasZugferd">Whether the packet has a block of ZUGFeRD 1.0 or 2.0.</param>
internal sealed record DeclaredMetadata(
    IReadOnlyList<string> DocumentType,
    IReadOnlyList<string> DocumentFileName,
    IReadOnlyList<string> Version,
    IReadOnlyList<string> ConformanceLevel,
    bool HasFacturX,
    bool HasZugferd);

/// <summary>The document information dictionary entries mirrored into a new XMP packet.</summary>
internal sealed record DocumentInfo(
    string? Title,
    string? Author,
    string? Subject,
    string? Keywords,
    string? Creator,
    string? Producer,
    DateTimeOffset? CreationDate,
    DateTimeOffset? ModificationDate);

/// <summary>
/// Builds the XMP metadata of a PDF/A-3b hybrid invoice, or merges the PDF/A identification and the Factur-X block into
/// the carrier's existing packet. Merging keeps every other property of the carrier.
/// </summary>
internal static class XmpPacket
{
    public const string FacturXNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";

    private static readonly XNamespace s_x = "adobe:ns:meta/";
    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_pdfaid = "http://www.aiim.org/pdfa/ns/id/";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace s_pdf = "http://ns.adobe.com/pdf/1.3/";
    private static readonly XNamespace s_extension = "http://www.aiim.org/pdfa/ns/extension/";
    private static readonly XNamespace s_schema = "http://www.aiim.org/pdfa/ns/schema#";
    private static readonly XNamespace s_property = "http://www.aiim.org/pdfa/ns/property#";
    private static readonly XNamespace s_fx = FacturXNamespace;

    /// <summary>
    /// The namespaces of the hybrid invoice blocks: Factur-X / ZUGFeRD 2.1 and later, ZUGFeRD 2.0 and ZUGFeRD 1.0. A
    /// carrier's stale block in any of them is replaced, so that a reader finds exactly one.
    /// </summary>
    private static readonly HashSet<string> s_invoiceNamespaces =
    [
        FacturXNamespace,
        "urn:zugferd:pdfa:CrossIndustryDocument:invoice:2p0#",
        "urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#",
    ];

    private static readonly XmlWriterSettings s_writerSettings = new()
    {
        OmitXmlDeclaration = true,
        Indent = true,
        IndentChars = " ",
        NewLineChars = "\n",
        NewLineHandling = NewLineHandling.Replace,
        Encoding = new UTF8Encoding(false),
    };

    /// <summary>A new packet: the document information mirrored into XMP, plus the PDF/A and Factur-X blocks.</summary>
    public static byte[] Create(DocumentInfo info, DateTimeOffset timestamp, FacturXMetadata facturX)
    {
        var description = new XElement(
            s_rdf + "Description",
            new XAttribute(s_rdf + "about", string.Empty),
            new XAttribute(XNamespace.Xmlns + "dc", s_dc),
            new XAttribute(XNamespace.Xmlns + "xmp", s_xmp),
            new XAttribute(XNamespace.Xmlns + "pdf", s_pdf),
            new XElement(s_dc + "format", "application/pdf"));

        if (!string.IsNullOrEmpty(info.Title))
        {
            description.Add(LanguageAlternative(s_dc + "title", info.Title));
        }

        if (!string.IsNullOrEmpty(info.Author))
        {
            description.Add(new XElement(s_dc + "creator", new XElement(s_rdf + "Seq", new XElement(s_rdf + "li", info.Author))));
        }

        if (!string.IsNullOrEmpty(info.Subject))
        {
            description.Add(LanguageAlternative(s_dc + "description", info.Subject));
        }

        if (!string.IsNullOrEmpty(info.Creator))
        {
            description.Add(new XElement(s_xmp + "CreatorTool", info.Creator));
        }

        if (info.CreationDate is { } created)
        {
            description.Add(new XElement(s_xmp + "CreateDate", Date(created)));
        }

        if (info.ModificationDate is { } modified)
        {
            description.Add(new XElement(s_xmp + "ModifyDate", Date(modified)));
        }

        description.Add(new XElement(s_xmp + "MetadataDate", Date(timestamp)));

        if (!string.IsNullOrEmpty(info.Keywords))
        {
            description.Add(new XElement(s_pdf + "Keywords", info.Keywords));
        }

        if (!string.IsNullOrEmpty(info.Producer))
        {
            description.Add(new XElement(s_pdf + "Producer", info.Producer));
        }

        var rdf = new XElement(s_rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", s_rdf), description);
        AddInvoiceBlocks(rdf, string.Empty, facturX, extensionBag: null);
        return Serialize(new XElement(s_x + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", s_x), rdf));
    }

    /// <summary>
    /// Merges into the carrier's packet: removes the PDF/A identification and any hybrid invoice block with its extension
    /// schema, then adds the PDF/A-3b identification and the Factur-X block. Everything else is kept.
    /// </summary>
    /// <returns>The new packet, or <see langword="null"/> when the carrier's packet is not readable XMP.</returns>
    public static byte[]? Merge(byte[] existing, FacturXMetadata facturX)
    {
        using var stream = new MemoryStream(existing);
        var document = ReadPacket(stream);
        var rdf = document?.Descendants(s_rdf + "RDF").FirstOrDefault();
        if (document is null || rdf is null)
        {
            return null;
        }

        var descriptions = rdf.Elements(s_rdf + "Description").ToList();
        var about = descriptions.Select(x => (string?)x.Attribute(s_rdf + "about")).FirstOrDefault(x => x is not null) ?? string.Empty;

        XElement? extensionBag = null;
        foreach (var description in descriptions)
        {
            foreach (var attribute in description.Attributes().Where(x => IsReplaced(x.Name.Namespace)).ToList())
            {
                attribute.Remove();
            }

            foreach (var element in description.Elements().Where(x => IsReplaced(x.Name.Namespace)).ToList())
            {
                element.Remove();
            }

            var schemas = description.Element(s_extension + "schemas");
            if (schemas is not null)
            {
                var bag = schemas.Element(s_rdf + "Bag");
                if (bag is null)
                {
                    bag = new XElement(s_rdf + "Bag");
                    schemas.Add(bag);
                }

                foreach (var schema in bag.Elements(s_rdf + "li").Where(DescribesInvoiceNamespace).ToList())
                {
                    schema.Remove();
                }

                extensionBag ??= bag;
            }

            var hasProperties = description.HasElements
                || description.Attributes().Any(x => !x.IsNamespaceDeclaration && x.Name != s_rdf + "about");
            if (!hasProperties)
            {
                description.Remove();
            }
        }

        AddInvoiceBlocks(rdf, about, facturX, extensionBag);

        var root = document.Root!;
        if (root.Name != s_x + "xmpmeta")
        {
            // A packet that is a bare rdf:RDF is wrapped, so that both forms come out the same.
            root = new XElement(s_x + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", s_x), new XElement(rdf));
        }

        return Serialize(root);
    }

    /// <summary>The declared invoice filename, when the packet's invoice properties agree on one value.</summary>
    public static string? DocumentFileName(Stream packet) =>
        Declared(packet)?.DocumentFileName is [var name] ? name : null;

    /// <summary>The distinct values of the packet's invoice properties, or <see langword="null"/> when it is not readable XMP.</summary>
    public static DeclaredMetadata? Declared(Stream packet)
    {
        var root = ReadPacket(packet)?.Root;
        var rdf = root?.Name == s_rdf + "RDF" ? root : root?.Element(s_rdf + "RDF");
        if (rdf is null)
        {
            return null;
        }

        var descriptions = rdf.Elements(s_rdf + "Description").ToList();
        var properties = descriptions.Attributes().Where(x => s_invoiceNamespaces.Contains(x.Name.NamespaceName)).Select(x => (x.Name, x.Value))
            .Concat(descriptions.Elements().Where(x => s_invoiceNamespaces.Contains(x.Name.NamespaceName))
                .Select(x => (x.Name, Value: x.HasElements ? string.Empty : x.Value)))
            .ToList();
        return new DeclaredMetadata(
            Values("DocumentType", StringComparer.Ordinal),
            Values("DocumentFileName", StringComparer.OrdinalIgnoreCase),
            Values("Version", StringComparer.Ordinal),
            Values("ConformanceLevel", StringComparer.Ordinal),
            properties.Any(x => x.Name.NamespaceName == FacturXNamespace),
            properties.Any(x => x.Name.NamespaceName != FacturXNamespace));

        IReadOnlyList<string> Values(string name, StringComparer comparer) =>
            [.. properties.Where(x => x.Name.LocalName == name).Select(x => x.Value.Trim()).Distinct(comparer)];
    }

    private static XDocument? ReadPacket(Stream stream)
    {
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true,
                IgnoreComments = true,
            });
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// The namespaces of the packet's properties that are neither a predefined schema (XMP Specification 2005, PDF/A)
    /// nor described by one of the packet's extension schemas. Only namespaces are compared, not property names.
    /// </summary>
    public static List<string> UndefinedNamespaces(byte[] packet)
    {
        XDocument document;
        try
        {
            using var stream = new MemoryStream(packet);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return [];
        }

        var described = new HashSet<string>(StringComparer.Ordinal);
        foreach (var uri in document.Descendants(s_schema + "namespaceURI"))
        {
            described.Add(uri.Value.Trim());
        }

        foreach (var uri in document.Descendants().Attributes(s_schema + "namespaceURI"))
        {
            described.Add(uri.Value.Trim());
        }

        var undefined = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var description in document.Descendants(s_rdf + "Description").Where(x => x.Parent?.Name == s_rdf + "RDF"))
        {
            var names = description.Elements().Select(x => x.Name)
                .Concat(description.Attributes().Where(x => !x.IsNamespaceDeclaration).Select(x => x.Name));
            foreach (var name in names)
            {
                var ns = name.NamespaceName;
                if (ns.Length > 0 && ns != s_rdf.NamespaceName && ns != XNamespace.Xml.NamespaceName
                    && !s_predefinedNamespaces.Contains(ns) && !described.Contains(ns))
                {
                    undefined.Add(ns);
                }
            }
        }

        return [.. undefined];
    }

    /// <summary>The schemas PDF/A-3 predefines: those of the XMP Specification 2005 and the PDF/A identification.</summary>
    private static readonly HashSet<string> s_predefinedNamespaces =
    [
        "http://purl.org/dc/elements/1.1/",
        "http://ns.adobe.com/xap/1.0/",
        "http://ns.adobe.com/xap/1.0/rights/",
        "http://ns.adobe.com/xap/1.0/mm/",
        "http://ns.adobe.com/xap/1.0/bj/",
        "http://ns.adobe.com/xap/1.0/t/pg/",
        "http://ns.adobe.com/xmp/1.0/DynamicMedia/",
        "http://ns.adobe.com/pdf/1.3/",
        "http://ns.adobe.com/photoshop/1.0/",
        "http://ns.adobe.com/camera-raw-settings/1.0/",
        "http://ns.adobe.com/tiff/1.0/",
        "http://ns.adobe.com/exif/1.0/",
        "http://ns.adobe.com/exif/1.0/aux/",
        "http://ns.adobe.com/xmp/Identifier/qual/1.0/",
        "http://www.aiim.org/pdfa/ns/id/",
        "http://www.aiim.org/pdfa/ns/extension/",
    ];

    private static bool IsReplaced(XNamespace ns) => ns == s_pdfaid || s_invoiceNamespaces.Contains(ns.NamespaceName);

    private static bool DescribesInvoiceNamespace(XElement schema)
    {
        var uri = (string?)schema.Element(s_schema + "namespaceURI")
            ?? (string?)schema.Attribute(s_schema + "namespaceURI")
            ?? (string?)schema.Element(s_rdf + "Description")?.Element(s_schema + "namespaceURI")
            ?? (string?)schema.Element(s_rdf + "Description")?.Attribute(s_schema + "namespaceURI");
        return uri is not null && s_invoiceNamespaces.Contains(uri.Trim());
    }

    private static void AddInvoiceBlocks(XElement rdf, string about, FacturXMetadata facturX, XElement? extensionBag)
    {
        rdf.Add(new XElement(
            s_rdf + "Description",
            new XAttribute(s_rdf + "about", about),
            new XAttribute(XNamespace.Xmlns + "pdfaid", s_pdfaid),
            new XElement(s_pdfaid + "part", "3"),
            new XElement(s_pdfaid + "conformance", "B")));

        var schema = new XElement(
            s_rdf + "li",
            new XAttribute(s_rdf + "parseType", "Resource"),
            new XElement(s_schema + "schema", "Factur-X PDFA Extension Schema"),
            new XElement(s_schema + "namespaceURI", FacturXNamespace),
            new XElement(s_schema + "prefix", "fx"),
            new XElement(
                s_schema + "property",
                new XElement(
                    s_rdf + "Seq",
                    Property("DocumentFileName", "The name of the embedded XML document"),
                    Property("DocumentType", "The type of the hybrid document in capital letters, e.g. INVOICE or ORDER"),
                    Property("Version", "The actual version of the standard applying to the embedded XML document"),
                    Property("ConformanceLevel", "The conformance level of the embedded XML document"))));

        if (extensionBag is not null)
        {
            extensionBag.Add(schema);
        }
        else
        {
            rdf.Add(new XElement(
                s_rdf + "Description",
                new XAttribute(s_rdf + "about", about),
                new XAttribute(XNamespace.Xmlns + "pdfaExtension", s_extension),
                new XAttribute(XNamespace.Xmlns + "pdfaSchema", s_schema),
                new XAttribute(XNamespace.Xmlns + "pdfaProperty", s_property),
                new XElement(s_extension + "schemas", new XElement(s_rdf + "Bag", schema))));
        }

        // The extension schema's prefixes must be declared where the bag is, also when it is the carrier's.
        var bag = extensionBag ?? rdf.Elements(s_rdf + "Description").Last().Descendants(s_rdf + "Bag").First();
        DeclareIfMissing(bag, "pdfaSchema", s_schema);
        DeclareIfMissing(bag, "pdfaProperty", s_property);

        rdf.Add(new XElement(
            s_rdf + "Description",
            new XAttribute(s_rdf + "about", about),
            new XAttribute(XNamespace.Xmlns + "fx", s_fx),
            new XElement(s_fx + "DocumentType", facturX.DocumentType),
            new XElement(s_fx + "DocumentFileName", facturX.DocumentFileName),
            new XElement(s_fx + "Version", facturX.Version),
            new XElement(s_fx + "ConformanceLevel", facturX.ConformanceLevel)));
    }

    private static void DeclareIfMissing(XElement element, string prefix, XNamespace ns)
    {
        if (element.GetPrefixOfNamespace(ns) is null)
        {
            element.Add(new XAttribute(XNamespace.Xmlns + prefix, ns));
        }
    }

    private static XElement Property(string name, string description) => new(
        s_rdf + "li",
        new XAttribute(s_rdf + "parseType", "Resource"),
        new XElement(s_property + "name", name),
        new XElement(s_property + "valueType", "Text"),
        new XElement(s_property + "category", "external"),
        new XElement(s_property + "description", description));

    private static XElement LanguageAlternative(XName name, string value) => new(
        name,
        new XElement(
            s_rdf + "Alt",
            new XElement(s_rdf + "li", new XAttribute(XNamespace.Xml + "lang", "x-default"), value)));

    private static string Date(DateTimeOffset value)
        => value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static byte[] Serialize(XElement root)
    {
        using var stream = new MemoryStream();
        stream.Write("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n"u8);
        using (var writer = XmlWriter.Create(stream, s_writerSettings))
        {
            root.WriteTo(writer);
        }

        stream.Write("\n<?xpacket end=\"w\"?>"u8);
        return stream.ToArray();
    }
}
