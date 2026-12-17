using Raitung.Pdf;
using Raitung.Pdf.Internal;

namespace Raitung.Validation;

/// <summary>Validation of the invoice embedded in a hybrid PDF.</summary>
public static class InvoiceValidatorPdfExtensions
{
    /// <summary>
    /// Validates the invoice embedded in a hybrid PDF (Factur-X, ZUGFeRD, XRechnung attachment). Only the XML is
    /// validated; the PDF/A conformance of the container is not checked.
    /// </summary>
    /// <param name="validator">The validator for the embedded XML.</param>
    /// <param name="pdf">The PDF.</param>
    /// <returns>
    /// The report of the embedded XML, with <see cref="InvoiceValidationReport.AttachmentName"/> set; a format error
    /// when the PDF cannot be read or has no invoice attachment.
    /// </returns>
    public static InvoiceValidationReport ValidatePdf(this InvoiceValidator validator, byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(pdf);
        EmbeddedInvoice? embedded;
        try
        {
            embedded = HybridPdf.Extract(pdf);
        }
        catch (HybridPdfException exception)
        {
            return FormatFailure($"The PDF cannot be read: {exception.Message}");
        }

        return ValidateAttachment(validator, embedded);
    }

    private static InvoiceValidationReport ValidateAttachment(InvoiceValidator validator, EmbeddedInvoice? embedded)
    {
        if (embedded is null)
        {
            return FormatFailure("The PDF has no invoice attachment (factur-x.xml, zugferd-invoice.xml, ZUGFeRD-invoice.xml or xrechnung.xml).");
        }

        return validator.Validate(embedded.Xml.ToArray()) with { AttachmentName = embedded.FileName };
    }

    /// <summary>Validates the invoice embedded in a hybrid PDF read from a stream.</summary>
    /// <param name="validator">The validator for the embedded XML.</param>
    /// <param name="pdf">The stream; read to its end.</param>
    /// <returns>The report of the embedded XML.</returns>
    public static InvoiceValidationReport ValidatePdf(this InvoiceValidator validator, Stream pdf)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            return validator.ValidatePdf(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes, preserveMemoryPosition: false));
        }
        catch (HybridPdfException exception)
        {
            return FormatFailure($"The PDF cannot be read: {exception.Message}");
        }
    }

    /// <summary>Validates the original XML selected by <see cref="HybridPdf.ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="validator">The validator for the embedded XML.</param>
    /// <param name="pdf">The PDF.</param>
    /// <returns>
    /// The selected attachment name and XML report. An unreadable PDF, missing invoice or ambiguous selection
    /// gives one format error. Only ambiguity sets the competing filenames.
    /// </returns>
    public static PdfInvoiceCheck<InvoiceValidationReport> ValidatePdfWithXmp(this InvoiceValidator validator, byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(pdf);
        InvoiceExtractionResult selection;
        try
        {
            selection = HybridPdf.ExtractWithXmp(pdf);
        }
        catch (HybridPdfException exception)
        {
            return Unreadable(exception);
        }

        return new PdfInvoiceCheck<InvoiceValidationReport>
        {
            AttachmentName = selection.Invoice?.FileName,
            CompetingFileNames = selection.CompetingFileNames,
            Report = selection.CompetingFileNames.Count == 0
                ? ValidateAttachment(validator, selection.Invoice)
                : FormatFailure("XMP does not identify a unique invoice attachment."),
        };
    }

    /// <summary>Validates the invoice selected by <see cref="HybridPdf.ExtractWithXmp(byte[])"/>.</summary>
    /// <param name="validator">The validator for the embedded XML.</param>
    /// <param name="pdf">Read from the current position to the end (up to 512 MiB) and left open.</param>
    /// <returns>The selection and report described by <see cref="ValidatePdfWithXmp(InvoiceValidator, byte[])"/>.</returns>
    public static PdfInvoiceCheck<InvoiceValidationReport> ValidatePdfWithXmp(this InvoiceValidator validator, Stream pdf)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            return validator.ValidatePdfWithXmp(PdfStreamInput.Read(pdf, PdfStreamInput.MaximumPdfBytes, preserveMemoryPosition: false));
        }
        catch (HybridPdfException exception)
        {
            return Unreadable(exception);
        }
    }

    private static PdfInvoiceCheck<InvoiceValidationReport> Unreadable(HybridPdfException exception) => new()
    {
        Report = FormatFailure($"The PDF cannot be read: {exception.Message}"),
    };

    // The same report InvoiceValidator gives a document that fails its format check before any scenario applies.
    private static InvoiceValidationReport FormatFailure(string message) => new()
    {
        Status = ValidationStatus.Invalid,
        Findings =
        [
            new ValidationFinding
            {
                Kind = IssueKind.Format,
                Severity = IssueSeverity.Error,
                Outcome = FindingOutcome.Failed,
                Message = message,
            },
        ],
    };
}
