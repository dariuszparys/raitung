using Blattkern;
using System.Xml.Linq;

// A downstream application supplying its own text page. The builder is the existing
// transitive PDF dependency. No Raitung rendering or XML code supplies the page content.
internal static class Carrier
{
    internal static readonly DateTimeOffset Stamp = new(2027, 1, 5, 10, 0, 0, TimeSpan.Zero);
    internal static ReadOnlySpan<byte> Activity => "<activity hours=\"10\"/>"u8;

    public static byte[] Create(string input, string name, bool omitNumber = false)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.RegisterFont(File.ReadAllBytes(Path.Combine(input, "Lato-Regular.ttf")));
        var page = builder.AddPage(595, 842);
        var lines = File.ReadAllLines(Path.Combine(input, name + ".txt"));
        int y = 790;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length > 0 && !(omitNumber && i == 0))
            {
                page.DrawText(font, i == 0 ? 18 : 11, lines[i], x: 48, baselineY: y);
            }
            y -= i == 0 ? 32 : 19;
        }
        if (y < 30)
        {
            throw new InvalidDataException($"Page too long for {name}");
        }
        var bytes = builder.Finish();
        if (name is not ("en16931" or "en16931-1092"))
        {
            return bytes;
        }

        // Exercise an existing PDF/A packet, output intent and non-invoice XML.
        using var pdf = PdfDocument.Open(bytes);
        using var activity = new MemoryStream(Activity.ToArray(), writable: false);
        using var output = new MemoryStream();
        var source = new PdfAttachmentRequest("activity.xml", "text/xml", activity, activity.Length)
        {
            Relationship = "Data",
            ModificationTime = Stamp,
        };
        pdf.WriteWithAttachment(source, output, new PdfWriteOptions
        {
            Conversion = new PdfA3ConversionOptions(File.ReadAllBytes(Path.Combine(input, "sRGB-v2-micro.icc")))
            {
                Metadata = new PdfA3Metadata { Title = "Consulting hours", CreationTime = Stamp },
            },
        });
        return output.ToArray();
    }
}

internal sealed record Profile(string Id, string Level, Raitung.Pdf.AttachmentRelationship Relationship)
{
    internal const string FileName = "factur-x.xml";

    // Read the catalog independently of Raitung's invoice selection and validation.
    // Factur-X 1.10 §§6.2–6.3, BR-HYBRID-03 through -15 and the German §6.2.2 table.
    public void CheckCatalog(byte[] bytes, byte[] xml, bool activity)
    {
        using var pdf = PdfDocument.Open(bytes);
        var files = pdf.ListAttachments();
        Require(files.Count == (activity ? 2 : 1), "attachment count");
        CheckFile(FileName, Relationship.ToString(), xml);
        if (activity)
        {
            CheckFile("activity.xml", "Data", Carrier.Activity);
        }

        void CheckFile(string name, string relationship, ReadOnlySpan<byte> data)
        {
            var file = files.Single(f => f.FileName == name);
            Require(file.UnicodeFileName == name && file.NameTreeKeys.Single().Text == name, "file names");
            Require(file.Sources == (PdfAttachmentSources.EmbeddedFiles | PdfAttachmentSources.CatalogAf), "association");
            Require(file.Relationship == relationship, "AFRelationship");
            Require(file.MediaType == "text/xml" && file.DeclaredSize == data.Length, "embedded file");
            Require(data.SequenceEqual(pdf.ReadAttachment(file.Handle, CancellationToken.None).ToArray()), name);
        }

        using var buffer = new MemoryStream();
        Require(pdf.TryCopyCatalogXmpTo(buffer), "missing XMP");
        buffer.Position = 0;
        var packet = XDocument.Load(buffer);
        if (activity)
        {
            XNamespace dc = "http://purl.org/dc/elements/1.1/";
            Require(packet.Descendants(dc + "title").Single().Value.Trim() == "Consulting hours", "original title");
        }

        XNamespace pdfaid = "http://www.aiim.org/pdfa/ns/id/";
        XNamespace fx = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
        XNamespace schema = "http://www.aiim.org/pdfa/ns/schema#";
        XNamespace prop = "http://www.aiim.org/pdfa/ns/property#";
        XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        Require(packet.Descendants(pdfaid + "part").Single().Value == "3" &&
            packet.Descendants(pdfaid + "conformance").Single().Value == "B", "PDF/A identification");
        var extension = packet.Descendants(schema + "namespaceURI").Single(e => e.Value == fx.NamespaceName).Parent!;
        Require((string?)extension.Element(schema + "schema") == "Factur-X PDFA Extension Schema" &&
            (string?)extension.Element(schema + "prefix") == "fx", "extension schema");
        var declarations = extension.Element(schema + "property")!.Element(rdf + "Seq")!.Elements(rdf + "li")
            .ToDictionary(e => e.Element(prop + "name")!.Value);
        var values = new Dictionary<string, string>
        {
            ["DocumentFileName"] = FileName,
            ["DocumentType"] = "INVOICE",
            ["Version"] = "1.0",
            ["ConformanceLevel"] = Level,
        };
        Require(declarations.Count == values.Count, "extension property count");
        // These authored packets use elements. Reject a second value supplied as an RDF attribute.
        Require(!packet.Descendants().Attributes().Any(a => a.Name.Namespace == fx), "duplicate XMP attribute");
        foreach (var (key, value) in values)
        {
            var declaration = declarations[key];
            Require((string?)declaration.Element(prop + "valueType") == "Text" &&
                (string?)declaration.Element(prop + "category") == "external", "extension property " + key);
            Require(packet.Descendants(fx + key).Single().Value == value, key);
        }
    }

    private static void Require(bool condition, string field)
    {
        if (!condition)
        {
            throw new InvalidDataException("Incorrect PDF catalog field " + field);
        }
    }
}
