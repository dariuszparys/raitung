namespace Raitung.Documents;

/// <summary>The outer format of an incoming document.</summary>
public enum InvoiceContainer
{
    /// <summary>A standalone XML document.</summary>
    Xml,

    /// <summary>A PDF, which may or may not contain an invoice.</summary>
    Pdf,
}

/// <summary>The syntax identified by the invoice root element and its namespace.</summary>
public enum InvoiceXmlSyntax
{
    /// <summary>A UN/CEFACT Cross Industry Invoice.</summary>
    Cii,

    /// <summary>An OASIS UBL Invoice.</summary>
    UblInvoice,

    /// <summary>An OASIS UBL CreditNote.</summary>
    UblCreditNote,
}

/// <summary>Format information from <see cref="InvoiceReader.Detect(byte[])"/> without a validation verdict.</summary>
public sealed record InvoiceDocumentInfo
{
    /// <summary>The outer document format.</summary>
    public required InvoiceContainer Container { get; init; }

    /// <summary>The XML syntax, or <see langword="null"/> for a PDF signature alone.</summary>
    public InvoiceXmlSyntax? Syntax { get; init; }

    /// <summary>The first specification identifier (BT-24) as written in the XML, if present.</summary>
    public string? SpecificationIdentifier { get; init; }
}
