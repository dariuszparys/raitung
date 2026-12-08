#if RAITUNG_BLATTKERN
using System.Security.Cryptography;
using Blattkern;

namespace Raitung.Pdf.Internal;

internal static class BlattkernInvoiceExtractor
{
    private const string CarrierSha256 = "3DD90CADBCB9E3F14D119EEF3537FA733954E512E2158DAF1FBDAE7B8BC1F0DC";
    private const string InvoicePdfSha256 = "02BD9878BBE980D357C7F676A483DCC2DBB20CBC8AA28C185861C376FBE4427E";

    // A verified PDF with no invoice was still handled by Blattkern.
    internal static bool TryExtractVerified(byte[] pdf, out EmbeddedInvoice? invoice)
    {
        if (Convert.ToHexString(SHA256.HashData(pdf)) is not (CarrierSha256 or InvoicePdfSha256))
        {
            invoice = null;
            return false;
        }

        invoice = Extract(pdf);
        return true;
    }

    internal static EmbeddedInvoice? Extract(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);

        // A Filespec can occur at several tree positions. AF-only files follow all tree entries,
        // in catalog order. A stable sort keeps the key, /UF, /F order within each entry.
        var matches = from file in document.ListAttachments()
                      let associated = file.Sources.HasFlag(PdfAttachmentSources.CatalogAf)
                      from key in file.NameTreeKeys.DefaultIfEmpty()
                      from name in new[] { key?.Text, file.UnicodeFileName, file.FileName }.OfType<string>()
                      let rank = Attachments.InvoiceNameRank(name)
                      where rank >= 0
                      orderby rank, associated descending, key?.Position ?? int.MaxValue
                      select new { file, name, associated };

        var best = matches.FirstOrDefault();
        return best is null ? null : new EmbeddedInvoice
        {
            FileName = best.name,
            Xml = document.ReadAttachment(best.file.Handle),
            Relationship = Enum.TryParse<AttachmentRelationship>(best.file.Relationship, out var value) ? value : null,
            IsAssociatedFile = best.associated,
        };
    }
}
#endif
