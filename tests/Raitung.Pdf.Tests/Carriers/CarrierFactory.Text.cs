using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests.Carriers;

/// <summary>Carriers whose text cannot be read: a scan, text that is not drawn, and fonts without a Unicode mapping.</summary>
internal static partial class CarrierFactory
{
    /// <summary>One page whose only content is an image, as a scanner produces it.</summary>
    public static byte[] ImageOnly()
    {
        var image = Png.Gradient(64, 32);
        return Document.Create(container => container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(20, Unit.Millimetre);
                page.Content().Width(160).Image(image);
            }))
            .WithMetadata(new DocumentMetadata
            {
                Title = "Scan",
                Creator = "Raitung test carriers",
                CreationDate = s_created,
                ModifiedDate = s_created,
            })
            .GeneratePdf();
    }

    /// <summary>
    /// The carrier with all of its text in rendering mode 3 (neither fill nor stroke), as the text layer of a scan: a
    /// content stream <c>3 Tr</c> runs before each page's own content, which never sets the mode itself.
    /// </summary>
    public static byte[] InvisibleText(byte[] carrier) => CarrierPatch.Apply(carrier, patch => patch.PrependToPages("3 Tr\n"));

    /// <summary>The carrier with <c>/ToUnicode</c> removed from every font that has one.</summary>
    public static byte[] WithoutUnicodeMapping(byte[] carrier) => CarrierPatch.Apply(carrier, patch =>
    {
        var changed = 0;
        foreach (var reference in patch.Objects().ToList())
        {
            if (patch.Get(reference) is DictionaryToken font
                && font.Data.TryGetValue("Type", out var type) && type is NameToken { Data: "Font" }
                && font.Data.ContainsKey("ToUnicode"))
            {
                var entries = font.Data
                    .Where(x => x.Key != "ToUnicode")
                    .ToDictionary(x => NameToken.Create(x.Key), x => x.Value);
                patch.Builder.ReplaceObject(reference, new DictionaryToken(entries));
                changed++;
            }
        }

        Assert.True(changed > 0, "The carrier has no font with /ToUnicode.");
    });
}
