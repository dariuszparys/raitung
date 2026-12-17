namespace Raitung.Pdf;

/// <summary>Dictionary changes a caller permits when turning a carrier into a hybrid invoice.</summary>
[Flags]
public enum PdfRepairs
{
    /// <summary>Keep the original dictionaries. This is the default.</summary>
    None = 0,

    /// <summary>Switch off interpolation in image XObjects, copying their encoded pixels into the update.</summary>
    Interpolate = 1,

    /// <summary>Set the Print bit on indirect page annotations other than popups, preserving the other flags.</summary>
    AnnotationFlags = 2,

    /// <summary>Remove action chains containing JavaScript or Launch, and additional actions, from supported owners.</summary>
    Actions = 4,

    /// <summary>Embed compatible static TrueType programs supplied by <see cref="HybridPdfOptions.FontResolver"/>.</summary>
    EmbedTrueTypeFonts = 8,
}
