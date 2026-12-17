using Raitung;
using Raitung.Cii;
using Raitung.Documents;
using Raitung.Pdf;
using Raitung.Validation;

internal static class ReaderCases
{
    internal static async Task VerifyAsync(string root, string probes, InvoiceValidator validator)
    {
        byte[] Probe(string name) => File.ReadAllBytes(Path.Combine(probes, name));

        Expect("unrecognized"u8.ToArray(), InvoiceDocumentError.UnsupportedInput);
        Expect("<broken"u8.ToArray(), InvoiceDocumentError.MalformedXml);
        Expect("%PDF-1.7"u8.ToArray(), InvoiceDocumentError.UnreadablePdf);
        foreach (var name in new[] { "missing.pdf", "ambiguous.pdf" })
        {
            var pdf = Probe(name);
            var missing = name == "missing.pdf";
            string[] names = missing ? [] : ["factur-x.xml", "ZUGFeRD-invoice.xml"];
            Expect(pdf, missing ? InvoiceDocumentError.MissingInvoice : InvoiceDocumentError.AmbiguousInvoice, names);
            var selection = HybridPdf.ExtractWithXmp(pdf);
            var validation = validator.ValidatePdfWithXmp(pdf);
            var comparison = HybridPdf.CheckConsistencyWithXmp(pdf);
            Check(selection.Invoice is null && selection.CompetingFileNames.SequenceEqual(names)
                && validation.AttachmentName is null && validation.CompetingFileNames == selection.CompetingFileNames
                && comparison.AttachmentName is null && comparison.CompetingFileNames == selection.CompetingFileNames,
                $"{name} attachment selection");
            var reason = missing ? PdfConsistencyNotCheckableReason.NoInvoice : PdfConsistencyNotCheckableReason.AmbiguousInvoice;
            Check(validation.Report.Status == ValidationStatus.Invalid && comparison.Report.NotCheckableReason == reason,
                $"{name} validation or consistency");
        }

        var selected = Probe("selected.pdf");
        var xml = File.ReadAllBytes(Path.Combine(root, "tests/oracle/corpora/cii-generated/full.xml"));
        var opened = InvoiceReader.Open(selected);
        Check(opened.AttachmentName == "ZUGFeRD-invoice.xml" && opened.Xml.Span.SequenceEqual(xml), "XMP selection");
        Check(HybridPdf.ExtractWithXmp(selected).Invoice?.FileName == opened.AttachmentName &&
            HybridPdf.CheckConsistencyWithXmp(selected).AttachmentName == opened.AttachmentName &&
            validator.ValidatePdfWithXmp(selected).Report == (validator.Validate(xml) with { AttachmentName = opened.AttachmentName }),
            "The PDF checks must agree on the second invoice");

        byte[] standalone = [.. System.Text.Encoding.UTF8.GetPreamble(), .. xml, .. "\r\n"u8];
        await VerifyBoundsAsync(standalone, standalone);
        await VerifyBoundsAsync(selected, xml);
        var original = Probe("missing-number.xml");
        var expected = CiiReader.Read(xml).SupportingDocuments.Single().Attachment! with { FileName = "../delivery.pdf" };
        foreach (var input in new[] { original, Probe("incomplete.pdf") })
        {
            var document = InvoiceReader.Open(input);
            try
            {
                document.ReadInvoice();
                throw new InvalidDataException("A missing BT-1 must prevent reading the model.");
            }
            catch (InvoiceReadException)
            {
                Check(document.Xml.Span.SequenceEqual(original), "XML after rejection");
                var report = validator.Validate(document.Xml.ToArray());
                Check(report.Status == ValidationStatus.Invalid && report == validator.Validate(original), "Validation after rejection");
            }

            var references = document.SupportingDocuments;
            Check(references.Count == 2 && references[0].FileName == references[1].FileName, "Repeated attachment names");
            var item = references[1];
            Check(item.Reference == "TIMESHEET-11" && item.ExternalLocation == "https://muster.example/timesheets/11",
                "External location was changed");
            Check(item.ReadAttachment(expected.Content.Length) == expected, "Selected file after model failure");
            ExpectAttachmentError(item, expected.Content.Length - 1, InvoiceDocumentError.LimitExceeded);
        }

        var bad = Probe("bad-base64.xml");
        var damagedDocument = InvoiceReader.Open(bad);
        Check(validator.Validate(bad) == validator.Validate(damagedDocument.Xml.ToArray()), "bad-base64.xml validation");
        var damaged = damagedDocument.SupportingDocuments;
        ExpectAttachmentError(damaged[0], xml.Length, InvoiceDocumentError.MalformedAttachment);
        Check(damaged[1].ReadAttachment() == expected, "A damaged sibling blocked attachment retrieval");
    }

    private static void ExpectAttachmentError(SupportingDocumentInfo item, int limit, InvoiceDocumentError expected)
    {
        try
        {
            item.ReadAttachment(limit);
            throw new InvalidDataException($"Expected {expected} for the selected file");
        }
        catch (InvoiceDocumentException e) when (e.Error == expected)
        {
        }
    }

    private static async Task VerifyBoundsAsync(byte[] input, byte[] xml)
    {
        var exact = new InvoiceReaderOptions { MaximumInputBytes = input.Length, MaximumXmlBytes = xml.Length };
        Check(InvoiceReader.Open(input, exact).Xml.Span.SequenceEqual(xml), "Byte array at the limit");
        using var source = new Upload(input);
        var document = await InvoiceReader.OpenAsync(source, exact);
        Check(document.Xml.Span.SequenceEqual(xml) && source.CanRead && source.BytesRead == input.Length,
            "Forward-only stream at the limit");
        foreach (var smaller in new[]
        {
            exact with { MaximumInputBytes = input.Length - 1 },
            exact with { MaximumXmlBytes = xml.Length - 1 },
        })
        {
            Expect(input, InvoiceDocumentError.LimitExceeded, options: smaller);
            using var over = new Upload(input);
            try
            {
                await InvoiceReader.OpenAsync(over, smaller);
                throw new InvalidDataException("A read one byte over the limit succeeded.");
            }
            catch (InvoiceDocumentException e) when (e.Error == InvoiceDocumentError.LimitExceeded)
            {
                Check(over.CanRead, "Oversized upload was closed");
            }
        }

        foreach (var before in new[] { false, true })
        {
            using var stop = new CancellationTokenSource();
            using var interrupted = new Upload(input, stop);
            if (before)
            {
                stop.Cancel();
            }

            try
            {
                await InvoiceReader.OpenAsync(interrupted, cancellationToken: stop.Token);
                throw new InvalidDataException("A cancelled read succeeded.");
            }
            catch (OperationCanceledException e) when (e.CancellationToken == stop.Token)
            {
                Check(interrupted.CanRead && interrupted.BytesRead == (before ? 0 : 7), "Cancellation or position");
            }
        }
    }

    private sealed class Upload(byte[] data, CancellationTokenSource? stop = null) : MemoryStream(data)
    {
        internal long BytesRead => base.Position;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = base.Read(buffer.Span[..Math.Min(7, buffer.Length)]);
            stop?.Cancel();
            return ValueTask.FromResult(read);
        }
    }

    private static void Expect(byte[] input, InvoiceDocumentError error, string[]? names = null, InvoiceReaderOptions? options = null)
    {
        try
        {
            InvoiceReader.Open(input, options);
            throw new InvalidDataException($"Expected {error}");
        }
        catch (InvoiceDocumentException exception)
        {
            Check(exception.Error == error, $"Expected {error}, received {exception.Error}");
            Check(exception.CompetingFileNames.SequenceEqual(names ?? []), "Competing filenames");
        }
    }

    internal static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
