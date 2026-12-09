namespace Raitung.Pdf.Rendering;

/// <summary>The supplied invoice or one of its fields cannot be displayed by the A4 template.</summary>
public sealed class InvoicePdfRenderException : Exception
{
    /// <summary>Creates an exception for an invoice that cannot be displayed.</summary>
    public InvoicePdfRenderException() : this("The invoice cannot be displayed by the A4 template.") { }

    /// <summary>Creates an exception describing the rendering problem.</summary>
    public InvoicePdfRenderException(string message) : base(message) { }

    /// <summary>Creates an exception describing the rendering problem and its cause.</summary>
    public InvoicePdfRenderException(string message, Exception innerException) : base(message, innerException) { }
}
