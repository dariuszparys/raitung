using System.Text;
using PdfSpike;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

// Usage: PdfSpike embed <carrier.pdf> <invoice.xml> <srgb.icc> <output.pdf>
//        PdfSpike extract <hybrid.pdf>
if (args is ["extract", var hybridPath])
{
    using var hybrid = PdfDocument.Open(hybridPath);
    if (!hybrid.Advanced.TryGetEmbeddedFiles(out var files))
    {
        Console.Error.WriteLine("no embedded files");
        return 1;
    }

    foreach (var file in files)
    {
        Console.WriteLine($"{file.Name}: {file.Bytes.Length} bytes");
    }

    return 0;
}

if (args is not ["embed", var carrierPath, var xmlPath, var iccPath, var outputPath])
{
    Console.Error.WriteLine("usage: PdfSpike embed <carrier.pdf> <invoice.xml> <srgb.icc> <output.pdf>");
    return 2;
}

// A fixed timestamp keeps the output reproducible: the same input must give the same bytes.
var timestamp = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
const string fileName = "factur-x.xml";

var carrier = File.ReadAllBytes(carrierPath);
var xml = File.ReadAllBytes(xmlPath);
var icc = File.ReadAllBytes(iccPath);

using var document = PdfDocument.Open(carrier);
if (document.IsEncrypted)
{
    Console.Error.WriteLine("carrier is encrypted, PDF/A forbids encryption");
    return 1;
}

var builder = new PdfIncrementalUpdateBuilder(document);
var catalog = document.Structure.Catalog.CatalogDictionary;

// 1. XMP: declares PDF/A-3b and carries the Factur-X extension schema.
var information = document.Information;
var xmp = Xmp.Build(
    title: string.IsNullOrWhiteSpace(information.Title) ? "Invoice" : information.Title,
    producer: information.Producer,
    creatorTool: information.Creator,
    timestamp: timestamp,
    documentFileName: fileName,
    conformanceLevel: "EN 16931");

var metadata = builder.AddObject(new StreamToken(
    new DictionaryToken(new Dictionary<NameToken, IToken>
    {
        [NameToken.Type] = NameToken.Metadata,
        [NameToken.Subtype] = NameToken.Xml,
    }),
    Encoding.UTF8.GetBytes(xmp)));

var updatedCatalog = catalog.With(NameToken.Metadata, metadata);

// 2. Output intent: sRGB, only when the carrier has none.
var outputIntents = NameToken.Create("OutputIntents");
if (catalog.ContainsKey(outputIntents))
{
    Console.WriteLine("carrier already has an output intent, kept as is");
}
else
{
    var profile = builder.AddObject(new StreamToken(
        new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.N] = new NumericToken(3),
        }),
        icc));

    var intent = builder.AddObject(new DictionaryToken(new Dictionary<NameToken, IToken>
    {
        [NameToken.Type] = NameToken.Create("OutputIntent"),
        [NameToken.S] = NameToken.Create("GTS_PDFA1"),
        [NameToken.Create("OutputConditionIdentifier")] = new StringToken("sRGB IEC61966-2.1"),
        [NameToken.Create("Info")] = new StringToken("sRGB IEC61966-2.1"),
        [NameToken.Create("DestOutputProfile")] = profile,
    }));

    updatedCatalog = updatedCatalog.With(outputIntents, new ArrayToken(new IToken[] { intent }));
}

// The catalog has to state PDF/A-3 before the file is attached: only then does the
// builder write /AFRelationship and the catalog /AF entry.
builder.ReplaceObject(document.Structure.Trailer.Root, updatedCatalog);

// 3. The invoice XML as an associated file.
builder.AddEmbeddedFile(fileName, xml, new EmbeddedFileOptions
{
    MimeType = "text/xml",
    Description = "Factur-X invoice",
    ModifiedDate = timestamp,
    Relationship = AssociatedFileRelationship.Alternative,
});

var output = builder.Build();
var patched = DeterministicId.Apply(output, carrier, xml, Encoding.UTF8.GetBytes(xmp));
File.WriteAllBytes(outputPath, output);
Console.WriteLine(patched ? "file identifier made reproducible" : "file identifier NOT found, output is not reproducible");
Console.WriteLine($"{Path.GetFileName(carrierPath)}: {carrier.Length} -> {new FileInfo(outputPath).Length} bytes");
return 0;
