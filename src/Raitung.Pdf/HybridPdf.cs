using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf.Internal;

namespace Raitung.Pdf;

/// <summary>
/// Creates and reads hybrid invoices: PDF/A-3b documents that carry the invoice as CII XML (Factur-X, ZUGFeRD 2.x,
/// XRechnung in CII syntax).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Create(byte[], byte[], HybridPdfOptions?)"/> appends an incremental update to a finished PDF (the
/// carrier): XMP metadata with the PDF/A-3b identification and the Factur-X extension schema, merged into the carrier's
/// XMP if it has one; an sRGB output intent when the carrier has no PDF/A output intent; and the XML as an embedded,
/// associated file. The carrier's bytes stay unchanged.
/// </para>
/// <para>
/// A pre-flight check rejects carriers whose content breaks PDF/A-3b. Callers can opt into dictionary repairs with
/// <see cref="HybridPdfOptions.Repairs"/> and supply missing TrueType programs with <see cref="HybridPdfOptions.FontResolver"/>.
/// With <see cref="HybridPdfOptions.Timestamp"/> set, the same input and supplied fonts give the same bytes
/// with the same version of Blattkern.
/// </para>
/// <para>
/// <see cref="CheckConsistency(byte[])"/> compares the visible text of a hybrid invoice with its embedded XML and
/// reports values that are missing or different.
/// </para>
/// </remarks>
public static class HybridPdf
{
    /// <summary>Turns a PDF into a hybrid invoice carrying the given CII XML.</summary>
    /// <param name="carrier">The PDF that shows the invoice.</param>
    /// <param name="invoiceXml">The invoice as CII XML. It is embedded as it is; validate it before.</param>
    /// <param name="options">Options; <see langword="null"/> for the defaults.</param>
    /// <returns>The carrier's bytes followed by the update.</returns>
    /// <exception cref="ArgumentException">
    /// The XML is not well-formed or not a CII invoice, its profile is unknown and <see cref="HybridPdfOptions.Profile"/>
    /// is not set, or <see cref="HybridPdfOptions.Profile"/> contradicts its known specification identifier (BT-24).
    /// </exception>
    /// <exception cref="HybridPdfException">
    /// The carrier cannot be read, or the pre-flight check rejects it (for example a signed PDF, which an update would alter).
    /// </exception>
    public static byte[] Create(byte[] carrier, byte[] invoiceXml, HybridPdfOptions? options = null)
        => CreateWithReport(carrier, invoiceXml, options).Pdf;

    /// <summary>Creates a hybrid invoice from CII XML and reports each carrier repair that was applied.</summary>
    /// <inheritdoc cref="Create(byte[], byte[], HybridPdfOptions?)"/>
    /// <returns>The finished PDF and its applied repairs. The repair list is empty when no objects needed changing.</returns>
    public static HybridPdfResult CreateWithReport(byte[] carrier, byte[] invoiceXml, HybridPdfOptions? options = null)
        => CreateWithReportCore(carrier, invoiceXml, options, checkCarrier: true);

    /// <summary>Turns a PDF into a hybrid invoice carrying the invoice, written with <see cref="CiiWriter"/>.</summary>
    /// <param name="carrier">The PDF that shows the invoice.</param>
    /// <param name="invoice">The invoice; it is written as it is, so calculate its totals before.</param>
    /// <param name="options">Options; <see langword="null"/> for the defaults.</param>
    /// <returns>The carrier's bytes followed by the update.</returns>
    /// <exception cref="ArgumentException">
    /// The invoice's profile is unknown and <see cref="HybridPdfOptions.Profile"/> is not set, or
    /// <see cref="HybridPdfOptions.Profile"/> contradicts its known specification identifier (BT-24).
    /// </exception>
    /// <exception cref="HybridPdfException">
    /// The carrier cannot be read, or the pre-flight check rejects it (for example a signed PDF, which an update would alter).
    /// </exception>
    public static byte[] Create(byte[] carrier, Invoice invoice, HybridPdfOptions? options = null)
        => CreateWithReport(carrier, invoice, options).Pdf;

    /// <summary>Writes the invoice as CII XML and creates a hybrid invoice with a report of the carrier repairs.</summary>
    /// <inheritdoc cref="Create(byte[], Invoice, HybridPdfOptions?)"/>
    /// <returns>The finished PDF and its applied repairs.</returns>
    public static HybridPdfResult CreateWithReport(byte[] carrier, Invoice invoice, HybridPdfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return CreateWithReport(carrier, CiiWriter.ToBytes(invoice), options);
    }

    /// <summary>Turns a PDF into a hybrid invoice carrying the given CII XML, reading and writing streams.</summary>
    /// <param name="carrier">The PDF that shows the invoice; read to its end.</param>
    /// <param name="invoiceXml">The invoice as CII XML; read to its end.</param>
    /// <param name="output">The stream the hybrid invoice is written to; it stays open.</param>
    /// <param name="options">Options; <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentException">
    /// The XML is not well-formed or not a CII invoice, its profile is unknown and <see cref="HybridPdfOptions.Profile"/>
    /// is not set, or <see cref="HybridPdfOptions.Profile"/> contradicts its known specification identifier (BT-24).
    /// </exception>
    /// <exception cref="HybridPdfException">
    /// The carrier cannot be read, or the pre-flight check rejects it (for example a signed PDF, which an update would
    /// alter); or the carrier is longer than 512 MiB or the XML longer than 64 MiB.
    /// </exception>
    public static void Create(Stream carrier, Stream invoiceXml, Stream output, HybridPdfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        var carrierBytes = PdfStreamInput.Read(carrier, PdfStreamInput.MaximumPdfBytes);
        var xmlBytes = PdfStreamInput.Read(invoiceXml, PdfStreamInput.MaximumAttachmentBytes);
        output.Write(Create(carrierBytes, xmlBytes, options));
    }

    /// <summary>
    /// The pre-flight check alone: lists why the PDF cannot become a PDF/A-3b hybrid invoice by an appended update.
    /// </summary>
    /// <param name="carrier">The PDF.</param>
    /// <returns>The problems; empty when the carrier is accepted.</returns>
    /// <remarks>
    /// The check rejects what the update cannot fix and what can be checked in managed code: encryption, a file header
    /// that PDF/A-3 does not allow, damaged cross-reference information, an existing invoice attachment, unreadable
    /// XMP, unembedded fonts used for painting or clipping, device colours the output intent does not cover, and content PDF/A forbids
    /// (see <see cref="PdfProblemKind"/>). It is not a PDF/A validator: font programs, ICC profiles and images are not
    /// inspected, so run a validator such as veraPDF on the result where it matters.
    /// </remarks>
    public static ValueList<PdfProblem> Check(byte[] carrier) => Check(carrier, null);

    /// <summary>Checks whether the carrier passes pre-flight with the selected repairs and parser limit.</summary>
    /// <param name="carrier">The PDF.</param>
    /// <param name="options">The parser limit, font resolver and repairs to use for pre-flight.</param>
    /// <returns>Empty when the carrier passes. On failure, lists the original problems and any additional findings
    /// discovered while applying the selected repairs.</returns>
    public static ValueList<PdfProblem> Check(byte[] carrier, HybridPdfOptions? options)
    {
        ArgumentNullException.ThrowIfNull(carrier);
        var preflight = PreflightAdapter.Prepare(carrier, options?.GetParserOptions(), RepairAdapter.Requested(options));
        return [.. preflight.Problems];
    }

    /// <summary>Finds the invoice XML of a hybrid PDF.</summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>The invoice, or <see langword="null"/> when the PDF has no invoice attachment.</returns>
    /// <remarks>
    /// The attachment is looked up in the embedded files name tree and in the catalog's associated files (<c>/AF</c>) by
    /// every historical file name, without regard to case: <c>factur-x.xml</c>, <c>zugferd-invoice.xml</c>,
    /// <c>ZUGFeRD-invoice.xml</c> (ZUGFeRD 1.0) and <c>xrechnung.xml</c>. When a PDF has several, the XMP metadata must
    /// name one of them, as described for <see cref="ExtractWithXmp(byte[])"/>. That method reports the competing
    /// file names instead of throwing.
    /// </remarks>
    /// <exception cref="HybridPdfException">
    /// The bytes are not a readable PDF, it needs a password, or it has several invoice attachments and its XMP metadata
    /// does not name exactly one of them.
    /// </exception>
    public static EmbeddedInvoice? Extract(byte[] pdf)
    {
        var selection = ExtractWithXmp(pdf);
        return selection.CompetingFileNames.Count == 0
            ? selection.Invoice
            : throw new HybridPdfException([new PdfProblem(PdfProblemKind.AmbiguousInvoice,
                "The PDF has several invoice attachments, and its XMP metadata does not name exactly one of them: "
                + string.Join(", ", selection.CompetingFileNames) + ".")]);
    }

    /// <summary>Finds the invoice XML of a hybrid PDF read from a stream.</summary>
    /// <param name="pdf">The PDF; read to its end.</param>
    /// <returns>The invoice, or <see langword="null"/> when the PDF has no invoice attachment.</returns>
    /// <remarks>See <see cref="Extract(byte[])"/> for the selection between several attachments.</remarks>
    /// <exception cref="HybridPdfException">
    /// The PDF is longer than 512 MiB, or <see cref="Extract(byte[])"/> would throw for its bytes.
    /// </exception>
    public static EmbeddedInvoice? Extract(Stream pdf) => Extract(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes));

    /// <summary>Extracts a recognized invoice attachment, using XMP to choose between multiple candidates.</summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>The selected invoice, the competing filenames if ambiguous, or an empty result if no invoice was found.</returns>
    /// <remarks>
    /// A single embedded file with a recognized name is selected directly. With several, the Factur-X or ZUGFeRD
    /// XMP property <c>DocumentFileName</c> must match a name-tree key, <c>/UF</c> or <c>/F</c> of exactly one
    /// candidate, ignoring case. Up to eight competing files with the same bytes count as one invoice.
    /// The name tree and catalog <c>/AF</c> can both refer to the same specification.
    /// </remarks>
    /// <exception cref="HybridPdfException">The PDF cannot be read or needs a password.</exception>
    public static InvoiceExtractionResult ExtractWithXmp(byte[] pdf) => ExtractionAdapter.Read(pdf, ExtractionAdapter.ExtractWithXmp);

    /// <summary>Uses the XMP selection rules with a lower ceiling for decoded invoice attachments.</summary>
    /// <remarks>
    /// The parser retains its own limits. When separate Unicode and standard streams require the embedded-file
    /// reader, up to 64 MiB can be decoded before applying the caller's limit.
    /// </remarks>
    /// <param name="pdf">The PDF bytes. Keep them unchanged during extraction.</param>
    /// <param name="maximumXmlBytes">Maximum decoded bytes per invoice candidate, from 1 through 64 MiB.</param>
    /// <param name="cancellationToken">Passed to PDF parsing, file discovery and decoding.</param>
    /// <returns>The selection described by <see cref="ExtractWithXmp(byte[])"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The byte limit is outside the supported range.</exception>
    /// <exception cref="HybridPdfException">The PDF cannot be read or a resource limit was exceeded.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public static InvoiceExtractionResult ExtractWithXmp(ReadOnlyMemory<byte> pdf, int maximumXmlBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumXmlBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumXmlBytes, PdfStreamInput.MaximumAttachmentBytes);
        return ExtractionAdapter.Read(pdf, document => ExtractionAdapter.ExtractWithXmp(document, maximumXmlBytes, cancellationToken),
            cancellationToken);
    }

    /// <summary>Extracts an invoice from a stream using the selection rules of <see cref="ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="pdf">The PDF stream.</param>
    /// <returns>The selected invoice, the competing filenames if ambiguous, or an empty result if no invoice was found.</returns>
    /// <exception cref="HybridPdfException">The PDF cannot be read, needs a password, or exceeds 512 MiB.</exception>
    public static InvoiceExtractionResult ExtractWithXmp(Stream pdf) => ExtractWithXmp(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes));

    /// <summary>Compares the visible text of a hybrid PDF with its embedded invoice.</summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>The report: consistent, inconsistent with the findings, or not checkable with the reason.</returns>
    /// <remarks>
    /// <para>
    /// The invoice is selected as in <see cref="ExtractWithXmp(byte[])"/>. When several attachments compete, the report is
    /// not checkable with reason <see cref="PdfConsistencyNotCheckableReason.AmbiguousInvoice"/>.
    /// </para>
    /// <para>
    /// The invoice is read from the CII attachment with <see cref="CiiReader"/>, and these fields are searched in the
    /// visible text of every page: the invoice number (BT-1), the issue and due dates (BT-2, BT-9), the seller's and
    /// the buyer's VAT identifiers (BT-31, BT-48), the IBANs of the credit transfers (BT-84) and the totals (BT-109,
    /// BT-110, BT-112, BT-115). Each value is searched in the forms it is commonly printed in, such as
    /// <c>1.190,00</c>, <c>1,190.00</c>, <c>03.12.2026</c>, <c>3 December 2026</c> and an IBAN in groups of four. The
    /// invoice number, the seller's VAT identifier, the IBAN and, in an invoice in EUR, the total with VAT are warnings:
    /// when one is not found, or the PDF shows another IBAN or VAT identifier, the status is
    /// <see cref="PdfConsistencyStatus.Inconsistent"/>. The other fields are information.
    /// </para>
    /// <para>
    /// <see cref="PdfConsistencyStatus.Consistent"/> means that no warning-tier value is missing. It is not proof that
    /// the PDF and the XML are equal. The check has these limits:
    /// </para>
    /// <list type="bullet">
    /// <item><description>A PDF whose text is all scanned, converted to outlines, or in fonts without a Unicode
    /// mapping is not checkable. When a warning-tier value is missing and a page shows images without text, the report
    /// is not checkable, because the value may stand on that page.</description></item>
    /// <item><description>An encrypted PDF that does not permit copying its text is not checkable, with reason
    /// <see cref="PdfConsistencyNotCheckableReason.TextExtractionNotPermitted"/>.</description></item>
    /// <item><description><see cref="PdfConsistencyReport.UnresolvedGlyphPages"/> lists pages with visible glyphs
    /// that could not be decoded, even for a consistent result. A match cannot cross or rely on such a glyph.
    /// A second, fully readable printing can establish the value. If a warning-tier value remains unconfirmed,
    /// the report is not checkable even when a different IBAN or VAT identifier was read.</description></item>
    /// <item><description>A page that shows neither text nor images does not count as such a page: a blank page, a
    /// page whose text is converted to outlines or not drawn, and a page whose damaged content the parser skips without
    /// failing are compared like any other page. A value printed only there is not found, and the report is
    /// inconsistent.</description></item>
    /// <item><description>Text that is present but not readable by a person is still read: white text on white, text
    /// hidden behind an image, very small text. Text that is not drawn (rendering mode 3, as in the text layer of a
    /// scan) is ignored.</description></item>
    /// <item><description>The invoice number (BT-1) may continue from the end of one visible line to the start
    /// of the next on the same page. A letter or digit touching either end of the complete number prevents a match.
    /// Dates, VAT identifiers, IBANs and totals each need to appear on one line.</description></item>
    /// <item><description>Rotated text (including all text on a page turned by <c>/Rotate</c>) and amounts without
    /// decimals other than <c>1.190,-</c> are not found.</description></item>
    /// <item><description>A value is searched anywhere in the text, not next to its label: a total of 119,00 is
    /// found if any other field prints 119,00.</description></item>
    /// <item><description>Only CII attachments are compared; a UBL attachment is not checkable.</description></item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is <see langword="null"/>.</exception>
    /// <exception cref="HybridPdfException">The bytes are not a readable PDF, or it needs a password.</exception>
    public static PdfConsistencyReport CheckConsistency(byte[] pdf) => CheckConsistencyWithXmp(pdf).Report;

    /// <summary>Compares the visible text of a hybrid PDF read from a stream with its embedded invoice.</summary>
    /// <param name="pdf">The PDF; read to its end.</param>
    /// <returns>The report, as <see cref="CheckConsistency(byte[])"/> gives it.</returns>
    /// <remarks>See <see cref="CheckConsistency(byte[])"/> for what is compared and the limits.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is <see langword="null"/>.</exception>
    /// <exception cref="HybridPdfException">The bytes are not a readable PDF, it needs a password, or it is longer than 512 MiB.</exception>
    public static PdfConsistencyReport CheckConsistency(Stream pdf)
        => CheckConsistency(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes));

    /// <summary>Compares the visible page text with the invoice selected by <see cref="ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>
    /// The attachment name and the report described by <see cref="CheckConsistency(byte[])"/>. An ambiguous selection
    /// gives the competing filenames and a not-checkable report with reason <see cref="PdfConsistencyNotCheckableReason.AmbiguousInvoice"/>.
    /// </returns>
    /// <exception cref="HybridPdfException">The PDF cannot be read or needs a password.</exception>
    public static PdfInvoiceCheck<PdfConsistencyReport> CheckConsistencyWithXmp(byte[] pdf) =>
        ExtractionAdapter.Read(pdf, static document =>
        {
            var selection = ExtractionAdapter.ExtractWithXmp(document);
            return new PdfInvoiceCheck<PdfConsistencyReport>
            {
                AttachmentName = selection.Invoice?.FileName,
                CompetingFileNames = selection.CompetingFileNames,
                Report = selection.CompetingFileNames.Count == 0
                    ? ConsistencyCheck.Run(selection.Invoice, () => PageTextReader.Read(document))
                    : new PdfConsistencyReport
                    {
                        Status = PdfConsistencyStatus.NotCheckable,
                        NotCheckableReason = PdfConsistencyNotCheckableReason.AmbiguousInvoice,
                        Notices = ["XMP does not identify a unique invoice attachment."],
                    },
            };
        });

    /// <summary>Checks visible text using the selection rules of <see cref="ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="pdf">Read from the current position to the end and left open. A memory stream at zero stays at zero.</param>
    /// <returns>The selection and report described by <see cref="CheckConsistencyWithXmp(byte[])"/>.</returns>
    /// <exception cref="HybridPdfException">The PDF cannot be read, needs a password, or exceeds 512 MiB.</exception>
    public static PdfInvoiceCheck<PdfConsistencyReport> CheckConsistencyWithXmp(Stream pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return CheckConsistencyWithXmp(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes));
    }

    /// <summary>Compares how a hybrid PDF labels its invoice attachment with the invoice XML.</summary>
    /// <param name="pdf">The PDF.</param>
    /// <returns>The report: consistent, contradictory, incomplete, or not checkable without a unique invoice.</returns>
    /// <remarks>
    /// <para>
    /// The invoice is selected as in <see cref="ExtractWithXmp(byte[])"/>. The check compares the profile, file name,
    /// document type and version in the XMP metadata, the attachment's name, its registration as an associated file and
    /// its relationship with the specification identifier (BT-24) of the XML and the attachment itself.
    /// </para>
    /// <para>
    /// This is separate from the other checks. A consistent report does not mean that the XML is valid, that the pages
    /// show the invoice (<see cref="CheckConsistency(byte[])"/>) or that the PDF conforms to PDF/A-3. The labels are the
    /// same in Factur-X 1.09.2 and 1.10, so the report does not depend on the release. A relationship that only some
    /// countries accept is reported as not assessed.
    /// </para>
    /// </remarks>
    /// <exception cref="HybridPdfException">
    /// The bytes are not a readable PDF, it needs a password, or it exceeded a resource limit. XMP metadata over the limit
    /// only fails the check when several invoice attachments compete; otherwise its labels count as missing.
    /// </exception>
    public static PdfMetadataReport CheckMetadata(byte[] pdf) => ExtractionAdapter.Read(pdf, ExtractionAdapter.CheckMetadata);

    /// <summary>Compares how a hybrid PDF read from a stream labels its invoice attachment with the invoice XML.</summary>
    /// <param name="pdf">The PDF; read to its end.</param>
    /// <returns>The report, as <see cref="CheckMetadata(byte[])"/> gives it.</returns>
    /// <remarks>See <see cref="CheckMetadata(byte[])"/> for what is compared.</remarks>
    /// <exception cref="HybridPdfException">
    /// The PDF is longer than 512 MiB, or <see cref="CheckMetadata(byte[])"/> would throw for its bytes.
    /// </exception>
    public static PdfMetadataReport CheckMetadata(Stream pdf) => CheckMetadata(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes));

    /// <summary>Creates the hybrid invoice, optionally without the pre-flight check (for tests that probe the validators).</summary>
    internal static byte[] CreateCore(byte[] carrier, byte[] invoiceXml, HybridPdfOptions? options, bool checkCarrier)
        => CreateWithReportCore(carrier, invoiceXml, options, checkCarrier).Pdf;

    private static HybridPdfResult CreateWithReportCore(byte[] carrier, byte[] invoiceXml, HybridPdfOptions? options, bool checkCarrier)
    {
        ArgumentNullException.ThrowIfNull(carrier);
        ArgumentNullException.ThrowIfNull(invoiceXml);
        options ??= new HybridPdfOptions();

        var identifier = InvoiceXml.SpecificationIdentifier(invoiceXml);
        var profile = options.Profile;
        if (profile is null)
        {
            if (string.IsNullOrEmpty(identifier))
            {
                throw new ArgumentException("The invoice XML has no specification identifier (BT-24).", nameof(invoiceXml));
            }

            profile = InvoiceProfiles.Find(identifier)
                ?? throw new ArgumentException(
                    $"The specification identifier (BT-24) '{identifier}' is not a known profile; set {nameof(HybridPdfOptions)}.{nameof(HybridPdfOptions.Profile)}.",
                    nameof(invoiceXml));
        }
        else if (InvoiceProfiles.Find(identifier) is { } declared && !profile.Matches(identifier))
        {
            throw new ArgumentException(
                $"The profile '{profile.Name}' contradicts the specification identifier (BT-24) of the invoice XML, which denotes the profile '{declared.Name}'. "
                + $"Leave {nameof(HybridPdfOptions)}.{nameof(HybridPdfOptions.Profile)} unset, or change BT-24.",
                nameof(options));
        }

        var fileName = options.FileName ?? profile.FacturXFileName;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("The attachment's file name must not be empty.", nameof(options));
        }

        var relationship = options.Relationship
            ?? (Enum.TryParse<AttachmentRelationship>(profile.FacturXRelationship, out var value) ? value : AttachmentRelationship.Alternative);
        var settings = new HybridSettings(
            fileName,
            relationship,
            options.Timestamp ?? DateTimeOffset.UtcNow,
            new FacturXMetadata(profile.FacturXDocumentType, fileName, profile.FacturXVersion, profile.FacturXConformanceLevel));

        var parserOptions = options.GetParserOptions();
        var prepared = checkCarrier
            ? PreflightAdapter.Prepare(carrier, parserOptions, RepairAdapter.Requested(options))
            : new CarrierPreflight(carrier, [], []);
        if (prepared.Problems.Count != 0)
        {
            throw new HybridPdfException(prepared.Problems, prepared.Cause);
        }

        try
        {
            return new HybridPdfResult(WriterAdapter.Write(prepared.Pdf, invoiceXml, settings, parserOptions), prepared.AppliedRepairs);
        }
        catch (Blattkern.PdfException exception)
        {
            throw new HybridPdfException([new PdfProblem(PdfProblemKind.Unreadable,
                $"The PDF cannot be updated ({exception.Code}): {exception.Message}")], exception);
        }
    }
}
