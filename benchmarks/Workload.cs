using System.Globalization;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Validation;
using Raitung.XRechnung;

namespace Raitung.Benchmarks;

internal static class Workload
{
    public const int TypicalLines = 10;

    public static Invoice Draft(int lines)
    {
        var seed = CiiReader.Read(File.ReadAllBytes("tests/oracle/corpora/cii-generated/simple.xml"));
        var line = seed.Lines.Single();
        return seed with
        {
            Number = FormattableString.Invariant($"BENCH-{lines}"),
            Totals = new(),
            VatBreakdown = [],
            Lines = Enumerable.Range(1, lines).Select(i => line with
            {
                Id = i.ToString(CultureInfo.InvariantCulture),
                Quantity = i,
                NetAmount = 0m,
            }).ToValueList(),
        };
    }

    public static Invoice XRechnung(Invoice invoice) =>
        XRechnungInvoice.Prepare(invoice with { BuyerReference = LeitwegId.Create("04011000", "12345") });

    public static InvoiceValidator WithCen(string syntax = "")
    {
        var rules = CenRules.FromDirectory(Path.Combine(".tools/rules/cen-1.3.16", syntax));
        if ((syntax != "ubl" && rules.CiiVersion != CenRules.TestedVersion)
            || (syntax != "cii" && rules.UblVersion != CenRules.TestedVersion))
        {
            throw new InvalidDataException("Missing or modified CEN 1.3.16 rules.");
        }

        return new InvoiceValidator(new InvoiceValidatorOptions { CenRules = rules, FacturXRelease = FacturXRelease.V1092 });
    }

    public static byte[] Carrier { get; } = File.ReadAllBytes("samples/Raitung.Samples.Aot/carrier.pdf");

    public static HybridPdfOptions Options { get; } = new()
    {
        Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero),
    };

    public static (Invoice Invoice, byte[] Xml, byte[] Pdf, InvoiceValidationReport Report) Hybrid(
        Invoice draft, InvoiceValidator validator)
    {
        var invoice = InvoiceCalculator.Calculate(draft);
        var xml = CiiWriter.ToBytes(invoice);
        var pdf = HybridPdf.Create(Carrier, xml, Options);
        return (invoice, xml, pdf, validator.ValidatePdf(pdf));
    }
}
