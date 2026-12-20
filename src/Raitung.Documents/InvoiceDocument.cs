using Raitung.Cii;
using Raitung.Ubl;

namespace Raitung.Documents;

/// <summary>An incoming invoice with its original XML, independent of model reading and validation.</summary>
public sealed class InvoiceDocument
{
    private readonly Lazy<ValueList<SupportingDocumentInfo>> _supportingDocuments;

    internal InvoiceDocument(InvoiceXmlSyntax syntax, string? specificationIdentifier, string? attachmentName, ReadOnlyMemory<byte> xml)
    {
        Syntax = syntax;
        SpecificationIdentifier = specificationIdentifier;
        AttachmentName = attachmentName;
        Xml = xml;
        _supportingDocuments = new(() => SupportingDocumentReader.Inspect(this));
    }

    /// <summary>The outer document format.</summary>
    public InvoiceContainer Container => AttachmentName is null ? InvoiceContainer.Xml : InvoiceContainer.Pdf;

    /// <summary>The syntax of the standalone or extracted XML.</summary>
    public InvoiceXmlSyntax Syntax { get; }

    /// <summary>The first specification identifier (BT-24) as written in the XML, if present.</summary>
    public string? SpecificationIdentifier { get; }

    /// <summary>The selected PDF attachment name, or <see langword="null"/> for standalone XML.</summary>
    public string? AttachmentName { get; }

    /// <summary>The original XML bytes, including any byte order mark. The document owns these bytes.</summary>
    public ReadOnlyMemory<byte> Xml { get; }

    /// <summary>BG-24 references in XML order, inspected on first access without building a model or decoding files.</summary>
    public ValueList<SupportingDocumentInfo> SupportingDocuments => _supportingDocuments.Value;

    /// <summary>Reads the saved XML using the corresponding CII or UBL reader without validating it.</summary>
    /// <returns>The invoice or credit note.</returns>
    /// <exception cref="InvoiceReadException">The model cannot be built. <see cref="Xml"/> remains available.</exception>
    public Invoice ReadInvoice()
    {
        using var stream = XmlInput.FromMemory(Xml);
        return Syntax == InvoiceXmlSyntax.Cii ? CiiReader.Read(stream) : UblReader.Read(stream);
    }

    /// <summary>Reads the invoice and checks the original XML for information missing or changed in the model.</summary>
    /// <returns>The same model as <see cref="ReadInvoice"/> and source findings within the checked scope.</returns>
    /// <remarks>Inspect <see cref="InvoiceImportReport.IsComplete"/> before interpreting an empty report.
    /// This operation neither rewrites nor validates the document.</remarks>
    /// <exception cref="InvoiceReadException">The model cannot be built. <see cref="Xml"/> remains available.</exception>
    public InvoiceImportReport ReadWithReport() => ImportInspector.Inspect(this, ReadInvoice());

    /// <summary>Checks original applied price bases, units and stored line amounts before any rewrite.</summary>
    /// <returns>Supplementary findings in source order. A reader refusal leaves the original XML available.</returns>
    /// <remarks>
    /// Checks top-level detail lines only. Uses stated line adjustments and the applied net price.
    /// This does not change validation results or replace the separate Factur-X price checks.
    /// </remarks>
    public ValueList<LinePricingFinding> CheckLinePricing() => ImportInspector.CheckLinePricing(this);

    /// <summary>Assesses conversion from the saved XML to the other binding, including an in-memory write and read.</summary>
    /// <param name="targetSpecificationIdentifier">Target BT-24. Omit to keep the identifier read into the model.</param>
    /// <param name="targetRelease">Factur-X release for a CII target. Defaults to 1.09.2. Omit for a UBL target.</param>
    /// <returns>Import, export, precision and comparison results with any output XML. No validation is performed.</returns>
    /// <remarks>CII converts to UBL Invoice or CreditNote according to the writer's type code selection.
    /// Both UBL roots convert to CII. A profile selection changes only BT-24 on a copy of the input model.
    /// Check the status before using the output. The original XML stays available even on failure.</remarks>
    /// <exception cref="ArgumentException">An explicit identifier is blank or a release is supplied for UBL.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The selected CII release is unknown.</exception>
    public InvoiceConversionReport AssessConversion(string? targetSpecificationIdentifier = null, FacturXRelease? targetRelease = null) =>
        InvoiceConversionReport.Assess(this, targetSpecificationIdentifier, targetRelease);
}
