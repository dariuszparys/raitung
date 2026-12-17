namespace Raitung.Documents;

/// <summary>Byte limits for opening incoming invoices. A caller can lower either ceiling independently.</summary>
public sealed record InvoiceReaderOptions
{
    internal const int InputCeiling = 512 << 20;
    internal const int XmlCeiling = 64 << 20;
    internal static InvoiceReaderOptions Default { get; } = new();

    /// <summary>Maximum bytes of standalone XML or of the complete PDF, from 1 through 512 MiB (default).</summary>
    public int MaximumInputBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, InputCeiling);
            field = value;
        }
    } = InputCeiling;

    /// <summary>Maximum bytes of standalone XML or a decoded invoice attachment, from 1 through 64 MiB (default).</summary>
    public int MaximumXmlBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, XmlCeiling);
            field = value;
        }
    } = XmlCeiling;
}
