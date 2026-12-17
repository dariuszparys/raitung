using Raitung.Pdf.Tests.Carriers;

namespace Raitung.Documents.Tests;

internal static class Fixtures
{
    internal static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, file));

    internal static byte[] TwoInvoices(byte[] first, byte[] selected) =>
        InvoiceAttachments.WithCandidates(Read("carrier.pdf"), first, selected,
            InvoiceAttachments.Packet("<rdf:Description fx:DocumentFileName='ZUGFeRD-invoice.xml'/>"));
}
