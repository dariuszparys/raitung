using System.Security.Cryptography;
using System.Text;
using Raitung.Cii;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

/// <summary>
/// Writes the PDFs the conformance gate (<c>eng/conformance-gate.sh</c>) checks with veraPDF and Mustang into the
/// folder named by <c>RAITUNG_PDF_EXPORT_DIR</c>, with a manifest of what each must do. Skipped when the
/// variable is not set.
/// </summary>
/// <remarks>
/// The manifest has one line per file: name, "valid" or "invalid", and for probes of rejected carriers the veraPDF
/// clauses (ISO 19005-3) at least one of which must fail, or a single exact rule (clause-test).
/// </remarks>
public sealed class ConformanceExportTests
{
    public const string Variable = "RAITUNG_PDF_EXPORT_DIR";

    /// <summary>The fixed timestamp of every exported hybrid invoice, so that the gate's input is reproducible.</summary>
    public static readonly DateTimeOffset Timestamp = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Export_hybrid_invoices_and_probes()
    {
        var folder = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrEmpty(folder), $"{Variable} is not set.");

        Directory.CreateDirectory(folder!);
        var manifest = new StringBuilder();
        void Write(string name, byte[] pdf, string expectation, string clauses = "")
        {
            File.WriteAllBytes(Path.Combine(folder!, name), pdf);
            manifest.Append(name).Append('\t').Append(expectation).Append('\t').Append(clauses).Append('\n');
        }

        var options = new HybridPdfOptions { Timestamp = Timestamp };
        var invoices = TestInvoices.Generated.ToList();
        var index = 0;
        foreach (var carrier in CarrierFactory.Accepted)
        {
            // Each carrier gets another of the sample invoices, so that all of them are embedded at least once.
            var invoice = invoices[index++ % invoices.Count].Value();
            Write($"{carrier.Name}.pdf", HybridPdf.Create(carrier.Create(), invoice, options), "valid");
        }

        Write("large-parser-budget.pdf", HybridPdf.Create(CarrierFactory.ManyGrayOperators(), TestInvoices.Simple(),
            options with { MaximumParsedValues = 2_000_000 }), "valid");
        Write("factur-x-minimum.pdf", HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Minimum(), options), "valid");

        // XRechnung in CII (attachment xrechnung.xml, conformance level XRECHNUNG): Mustang applies the XRechnung rules.
        foreach (var (name, invoice) in XRechnungInvoices.Generated)
        {
            Write($"{name}.pdf", HybridPdf.Create(CarrierFactory.Simple(), invoice(), options), "valid");
        }

        var simpleInvoice = TestInvoices.Simple();
        var resources = CarrierFactory.ActionLikeResourceNames();
        File.WriteAllBytes(Path.Combine(folder!, "carrier-xobject-names.pdf"), resources);
        Write("xobject-names.pdf", HybridPdf.Create(resources, simpleInvoice, options with { Repairs = PdfRepairs.Actions }), "valid");
        var fontOptions = options with { FontResolver = CarrierFactory.ResolveLato };
        var aliases = CarrierFactory.TrueTypePair();
        File.WriteAllBytes(Path.Combine(folder!, "carrier-truetype-aliases.pdf"), aliases);
        File.WriteAllBytes(Path.Combine(folder!, "Lato-Bold.ttf"), CarrierFactory.ResolveLato("Lato,Bold")!);
        Write("embedded-truetype-aliases.pdf", HybridPdf.Create(aliases, simpleInvoice, fontOptions), "valid");
        // veraPDF 1.30.4 accepts this unembedded pattern font. Check the refusal in FontEmbeddingTests
        // and compare the rendered carrier and repaired hybrid with Poppler.
        var pattern = CarrierFactory.ScanWithTilingPattern();
        File.WriteAllBytes(Path.Combine(folder!, "carrier-scan-tiling-pattern.pdf"), pattern);
        Write("embedded-scan-tiling-pattern.pdf", HybridPdf.Create(pattern, simpleInvoice, fontOptions), "valid");
        Write("macroman-currency.pdf", HybridPdf.Create(
            CarrierFactory.WithOneGlyph("MacRomanEncoding", 0xDB, new NumericToken(580), unicode: "00A4"), simpleInvoice, fontOptions), "valid");
        Write("selected-unused-font.pdf", HybridPdf.Create(
            CarrierFactory.WithOneGlyph("WinAnsiEncoding", 0x30, new NumericToken(580), selectUnused: true), simpleInvoice, fontOptions), "valid");

        // Both styles match their embedded invoice. The third carrier has a different visible IBAN.
        Write("consistency-german.pdf", HybridPdf.Create(InvoiceCarrier.Render(simpleInvoice, CarrierStyle.German), simpleInvoice, options), "valid");
        Write("consistency-english.pdf", HybridPdf.Create(InvoiceCarrier.Render(simpleInvoice, CarrierStyle.English), simpleInvoice, options), "valid");
        var wrongIban = simpleInvoice with
        {
            PaymentInstructions = simpleInvoice.PaymentInstructions! with { CreditTransfers = [new CreditTransfer { Iban = "DE89370400440532013000" }] },
        };
        Write("consistency-mismatch-iban.pdf", HybridPdf.Create(InvoiceCarrier.Render(wrongIban, CarrierStyle.German), simpleInvoice, options), "valid");

        // Negative probes: the gate must report these as failures, or it does not detect anything.
        Write("probe-no-xml.pdf", CarrierFactory.Simple(), "invalid");
        var wrongTotal = TestInvoices.Simple() is var simple
            ? simple with { Totals = simple.Totals with { TaxInclusiveTotal = simple.Totals.TaxInclusiveTotal + 10m, AmountDue = simple.Totals.AmountDue + 10m } }
            : throw new InvalidOperationException();
        Write("probe-wrong-total.pdf", HybridPdf.Create(CarrierFactory.Simple(), CiiWriter.ToBytes(wrongTotal), options), "invalid");

        // The fixed AES-256 control keeps the external rejection reproducible across runs.
        Write("probe-encrypted.pdf", EncryptedProbe(), "invalid", "6.1.3-2");

        // The archival writer itself rejects indentation. Replace the LF padding with spaces in a completed
        // hybrid to exercise the validators without changing a single object offset.
        var xml = CiiWriter.ToBytes(simpleInvoice);
        var indented = HybridPdf.Create(CarrierFactory.Get("ms-print-offsets").Create(), xml, options);
        CarrierFactory.Get("indented-objects").Create().CopyTo(indented, 0);
        Assert.Equal(xml, HybridPdf.Extract(indented)!.Xml.ToArray());
        Write("probe-indented-objects.pdf", indented, "invalid", "6.1.9-1");

        // The writer cannot establish signature status with an indirect /XFA. Start with a
        // literal null and replace it in the completed hybrid to keep that protection intact.
        var form = HybridPdf.Create(CarrierFactory.Get("form-null-xfa").Create(), xml, options);
        var indirectXfa = CarrierPatch.Apply(form, patch => patch.ChangeCatalog(catalog =>
            catalog.With("AcroForm", ((DictionaryToken)catalog.Data["AcroForm"])
                .With("XFA", patch.Builder.AddObject(NullToken.Instance)))));
        Assert.Equal(xml, HybridPdf.Extract(indirectXfa)!.Xml.ToArray());
        Write("probe-form-indirect-null-xfa.pdf", indirectXfa, "invalid", "6.4.2-1");

        // Each unchecked carrier must fail the declared veraPDF rule.
        foreach (var carrier in CarrierFactory.Rejected.Where(x => x.Expected.Any(s_clauses.ContainsKey)))
        {
            var original = carrier.Create();
            var pdf = carrier.Expected.Contains(PdfProblemKind.UnsupportedHeader)
                ? HeaderProbe(original, xml, options)
                : HybridPdf.CreateCore(original, xml, options, checkCarrier: false);
            var clauses = carrier.Clause ?? string.Join(',', carrier.Expected.Where(s_clauses.ContainsKey).Select(x => s_clauses[x]));
            Write($"probe-unchecked-{carrier.Name}.pdf", pdf, "invalid", clauses);

            if (carrier.Repair != PdfRepairs.None)
            {
                if (carrier.Repair == PdfRepairs.EmbedTrueTypeFonts)
                {
                    File.WriteAllBytes(Path.Combine(folder!, $"carrier-{carrier.Name}.pdf"), original);
                }

                var repaired = HybridPdf.CreateWithReport(original, xml, options with
                {
                    Repairs = carrier.Repair,
                    FontResolver = carrier.Repair.HasFlag(PdfRepairs.EmbedTrueTypeFonts) ? CarrierFactory.ResolveLato : null,
                });
                Assert.Equal(HybridPdf.CheckConsistency(pdf), HybridPdf.CheckConsistency(repaired.Pdf));
                Write($"repaired-{carrier.Name}.pdf", repaired.Pdf, "valid");
            }
        }

        File.WriteAllText(Path.Combine(folder!, "manifest.tsv"), manifest.ToString());
    }

    [Fact]
    public void Fresh_and_fixed_encrypted_hybrids_preserve_the_invoice_and_prevent_archival_updates()
    {
        var invoice = TestInvoices.Simple();
        var xml = CiiWriter.ToBytes(invoice);
        var original = HybridPdf.Create(CarrierFactory.Simple(), invoice, new HybridPdfOptions { Timestamp = Timestamp });
        var fresh = CarrierFactory.Encrypt(original, string.Empty);

        foreach (var pdf in new[] { fresh, EncryptedProbe() })
        {
            Assert.Equal(xml, HybridPdf.Extract(pdf)!.Xml.ToArray());
            Assert.Contains(HybridPdf.Check(pdf), problem => problem.Kind == PdfProblemKind.Encrypted);
            var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(pdf, invoice));
            Assert.Contains(error.Problems, problem => problem.Kind == PdfProblemKind.Encrypted);
        }
    }

    private static byte[] EncryptedProbe()
    {
        var pdf = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Expected", "probe-encrypted.pdf"));
        Assert.Equal("5361e48a6ec84afaceab6383710521fb2dcecfaee400ede83b8891a704ea0b4f", Convert.ToHexStringLower(SHA256.HashData(pdf)));
        return pdf;
    }

    private static byte[] HeaderProbe(byte[] original, byte[] xml, HybridPdfOptions options)
    {
        // The writer refuses these even without preflight. Restore the original version or padding only
        // after embedding, keeping the binary marker, xref and invoice intact.
        var control = original.ToArray();
        "%PDF-1.7"u8.CopyTo(control);
        if (control[8] is (byte)' ' or (byte)'\t')
        {
            Assert.Equal((byte)'\n', control[9]);
            control[8] = (byte)'\r';
        }

        var hybrid = HybridPdf.Create(control, xml, options);
        original.AsSpan(0, 9).CopyTo(hybrid);
        Assert.True(hybrid.AsSpan().StartsWith(original));
        Assert.Equal(xml, HybridPdf.Extract(hybrid)!.Xml.ToArray());
        return hybrid;
    }

    /// <summary>
    /// The PDF/A-3 clause veraPDF reports for each rejection made because the result would not be PDF/A-3b (rather
    /// than, say, because the carrier already has an invoice).
    /// </summary>
    private static readonly Dictionary<PdfProblemKind, string> s_clauses = new()
    {
        [PdfProblemKind.UnsupportedHeader] = "6.1.2-1",
        [PdfProblemKind.ForbiddenFilter] = "6.1.7.2",
        [PdfProblemKind.DeviceColourNotCovered] = "6.2.4.3",
        [PdfProblemKind.ForbiddenXObject] = "6.2.8",
        [PdfProblemKind.ForbiddenGraphicsState] = "6.2.10",
        [PdfProblemKind.FontNotEmbedded] = "6.2.11.4.1",
        [PdfProblemKind.ForbiddenAnnotation] = "6.3.2",
        [PdfProblemKind.ForbiddenAction] = "6.5.1",
        [PdfProblemKind.UndefinedMetadataProperty] = "6.6.2.3.1",
    };
}
