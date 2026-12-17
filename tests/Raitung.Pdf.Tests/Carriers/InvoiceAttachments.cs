using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>File specifications shared by the extraction and invoice checks.</summary>
internal static class InvoiceAttachments
{
    internal static string Packet(string description) => $"""
        <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"
                 xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#"
                 xmlns:zf="urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#">
          {description}
        </rdf:RDF>
        """;

    internal static byte[] WithCandidates(byte[] carrier, byte[] firstXml, byte[] secondXml,
        string? packet, string? secondName = "ZUGFeRD-invoice.xml", string treeName = "factur-x.xml",
        string firstName = "factur-x.xml", string? firstUnicodeName = null, bool secondIsExternal = false, bool indirectNames = false) =>
        CarrierPatch.Apply(carrier, patch =>
        {
            var first = patch.Builder.AddObject(FileSpecification(patch, firstName, firstXml, firstUnicodeName));
            var tree = DictionaryToken.Empty.With(NameToken.Names, new ArrayToken([new StringToken(treeName), first]));
            var files = new List<IToken> { first };
            if (secondName is not null)
            {
                files.Add(patch.Builder.AddObject(FileSpecification(patch, secondName, secondIsExternal ? null : secondXml)));
            }

            var catalog = patch.Catalog.Without(NameToken.Metadata)
                .With(NameToken.Names, DictionaryToken.Empty.With(NameToken.EmbeddedFiles, tree))
                .With(NameToken.Af, new ArrayToken(files));
            if (packet is not null)
            {
                catalog = patch.WithMetadata(catalog, packet, indirectNames);
            }

            patch.ChangeCatalog(_ => catalog);
        });

    internal static DictionaryToken FileSpecification(CarrierPatch patch, string name, byte[]? xml, string? unicodeName = null)
    {
        var specification = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Type] = NameToken.Filespec,
            [NameToken.F] = new StringToken(name),
            [NameToken.Uf] = new StringToken(unicodeName ?? name),
            [NameToken.AfRelationship] = NameToken.Create("Data"),
        });
        if (xml is not null)
        {
            var header = DictionaryToken.Empty.With(NameToken.Type, NameToken.EmbeddedFile).With(NameToken.Subtype, NameToken.Create("text/xml"));
            var stream = patch.Builder.AddObject(new StreamToken(header, xml));
            specification = specification.With(NameToken.Ef, DictionaryToken.Empty.With(NameToken.F, stream));
        }

        return specification;
    }
}
