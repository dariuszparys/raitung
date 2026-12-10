namespace Raitung.Pdf;

/// <summary>A hybrid invoice and the carrier dictionaries changed by the selected repairs.</summary>
/// <param name="Pdf">The finished hybrid invoice, including the original carrier as its prefix.</param>
/// <param name="AppliedRepairs">One entry per repair kind and updated object, in the order reported by the writer.</param>
public sealed record HybridPdfResult(byte[] Pdf, ValueList<PdfAppliedRepair> AppliedRepairs);
