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
}
