using Blattkern;

namespace Raitung.Pdf.Internal;

/// <summary>Translates caller permissions and engine reports using the same explicit flag pairs.</summary>
internal static class RepairAdapter
{
    private static readonly (PdfRepairs Permission, PdfCarrierRepairs Operation)[] s_flags =
    [
        (PdfRepairs.Interpolate, PdfCarrierRepairs.ImageInterpolation),
        (PdfRepairs.AnnotationFlags, PdfCarrierRepairs.AnnotationPrintFlag),
        (PdfRepairs.Actions, PdfCarrierRepairs.Actions),
        (PdfRepairs.EmbedTrueTypeFonts, PdfCarrierRepairs.EmbedTrueTypeFonts),
    ];

    internal static PdfCarrierRepairOptions? Requested(HybridPdfOptions? options)
    {
        var permissions = options?.GetRequestedRepairs() ?? PdfRepairs.None;
        if (permissions == PdfRepairs.None)
        {
            return null;
        }

        var requested = PdfCarrierRepairs.None;
        foreach (var (permission, operation) in s_flags)
        {
            if (permissions.HasFlag(permission))
            {
                requested |= operation;
            }
        }

        return new PdfCarrierRepairOptions
        {
            Repairs = requested,
            FontResolver = options?.FontResolver is { } resolve
                ? name => resolve(name) is { } bytes ? (ReadOnlyMemory<byte>?)bytes : null
                : null,
        };
    }

    internal static PdfRepairs Applied(PdfCarrierRepairs kind, PdfCarrierRepairs requested)
    {
        var remaining = kind;
        var applied = PdfRepairs.None;
        foreach (var (permission, operation) in s_flags)
        {
            if (remaining.HasFlag(operation) && requested.HasFlag(operation))
            {
                applied |= permission;
                remaining &= ~operation;
            }
        }

        if (remaining != PdfCarrierRepairs.None || applied == PdfRepairs.None)
        {
            throw new PdfException(PdfErrorCode.UnsupportedFeature, $"The PDF engine reported an unknown or unrequested repair ({kind}).");
        }

        return applied;
    }
}
