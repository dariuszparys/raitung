namespace Raitung.Pdf.Internal;

/// <summary>Recognises the invoice XML among a PDF's embedded files by its file name.</summary>
internal static class Attachments
{
    /// <summary>
    /// The file names of the invoice XML in hybrid PDFs, in the order in which competing files are listed: Factur-X and
    /// ZUGFeRD 2.1 and later, ZUGFeRD 2.0, ZUGFeRD 1.0 (the same name, compared without case), XRechnung.
    /// </summary>
    public static readonly string[] InvoiceFileNames = ["factur-x.xml", "zugferd-invoice.xml", "xrechnung.xml"];

    /// <summary>The position of the name in <see cref="InvoiceFileNames"/>, or -1.</summary>
    public static int InvoiceNameRank(string name)
    {
        var trimmed = name.Trim();
        for (var i = 0; i < InvoiceFileNames.Length; i++)
        {
            if (string.Equals(trimmed, InvoiceFileNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
