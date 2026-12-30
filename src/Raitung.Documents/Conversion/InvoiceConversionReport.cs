using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.XRechnung;

namespace Raitung.Documents;

/// <summary>The extent to which conversion fidelity could be established, independently of validity.</summary>
public enum ConversionStatus
{
    /// <summary>The source could not be read or the target could not be written.</summary>
    Blocked,
    /// <summary>The target was written but some content, profile or correspondence needs review.</summary>
    Incomplete,
    /// <summary>At least one change was found within the checked scope.</summary>
    ChangesDetected,
    /// <summary>The covered source information and compared model values showed no changes.</summary>
    NoChangesWithinScope,
}

/// <summary>A stage that failed before the comparison could be completed.</summary>
public enum ConversionFailure
{
    /// <summary>The original XML could not be read into a model.</summary>
    SourceRead,
    /// <summary>The writer could not export the model to the target binding.</summary>
    Write,
    /// <summary>The writer produced XML but the target reader could not build a model from it.</summary>
    TargetRead,
}

/// <summary>Evidence from converting one original invoice or credit note to the other XML binding.</summary>
/// <remarks>Incomplete assessments can include known losses. Inspect <see cref="Groups"/> and
/// <see cref="PrecisionFindings"/> separately and validate both documents before relying on them.</remarks>
public sealed class InvoiceConversionReport
{
    private InvoiceConversionReport(InvoiceDocument source) => Source = source;

    /// <summary>The original document with its syntax, first BT-24 and unchanged XML.</summary>
    public InvoiceDocument Source { get; }

    /// <summary>The target root, or null if an unreadable CII source prevented UBL type selection.</summary>
    public InvoiceXmlSyntax? TargetSyntax { get; private set; }

    /// <summary>The selected BT-24, or null when no identifier was supplied or could be read.</summary>
    public string? TargetSpecificationIdentifier { get; private set; }

    /// <summary>The selected CII release, or null for UBL. XRechnung keeps D16B for either selection.</summary>
    public FacturXRelease? TargetRelease { get; private init; }

    /// <summary>Whether conversion was blocked, needs review, or completed with or without detected changes.</summary>
    public ConversionStatus Status { get; private set; }

    /// <summary>The failed operation, if any. An ambiguous comparison has no failed operation.</summary>
    public ConversionFailure? Failure { get; private set; }

    /// <summary>Known source omissions, changes, collapsed repetitions or observed model differences,
    /// even if other content is unassessed. Predictions and ambiguous matches alone do not set this flag.</summary>
    public bool HasChanges { get; private set; }

    /// <summary>The original model and import findings, or null on a source read failure.</summary>
    public InvoiceImportReport? Import { get; private set; }

    /// <summary>Predictions for the selected target, or null on a source read failure.</summary>
    public InvoiceExportReport? Export { get; private set; }

    /// <summary>Target amount precision issues. These do not imply a change or affect the conversion status.</summary>
    public ValueList<AmountPrecisionFinding> PrecisionFindings { get; private set; } = [];

    /// <summary>The actual writer output, empty if blocked. A written document may still be invalid or unreadable.</summary>
    public ReadOnlyMemory<byte> TargetXml { get; private set; }

    /// <summary>The model read back from <see cref="TargetXml"/>, or null if unavailable.</summary>
    public Invoice? ReadBack { get; private set; }

    /// <summary>Differences from the original imported model, including any selected change of BT-24.
    /// Empty if the comparison could not run. Check <see cref="Status"/> first.</summary>
    public ValueList<InvoiceDifference> Differences { get; private set; } = [];

    /// <summary>Import, prediction and observation evidence grouped by occurrence in first-seen stage order.</summary>
    public ValueList<ConversionGroup> Groups { get; private set; } = [];

    internal static InvoiceConversionReport Assess(InvoiceDocument source, string? targetSpecificationIdentifier, FacturXRelease? targetRelease)
    {
        if (targetSpecificationIdentifier is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(targetSpecificationIdentifier);
        }

        var toCii = source.Syntax != InvoiceXmlSyntax.Cii;
        if (!toCii && targetRelease is not null)
        {
            throw new ArgumentException("A UBL target has no Factur-X release.", nameof(targetRelease));
        }

        if (targetRelease is not (null or FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(targetRelease));
        }

        var report = new InvoiceConversionReport(source)
        {
            TargetSyntax = toCii ? InvoiceXmlSyntax.Cii : null,
            TargetRelease = toCii ? targetRelease ?? FacturXRelease.V1092 : null,
        };
        report.Convert(targetSpecificationIdentifier);
        report.Groups = ConversionGroup.Collect(report);
        report.HasChanges = report.Import?.Findings.Any(f => f.Effect is ImportEffect.Changed or ImportEffect.Omitted or ImportEffect.Collapsed) == true
            || report.Differences.Any(d => d.Kind != InvoiceDifferenceKind.Ambiguous);
        report.Status = report.Outcome();
        return report;
    }

    private void Convert(string? identifier)
    {
        try
        {
            Import = Source.ReadWithReport();
        }
        catch (InvoiceReadException)
        {
            TargetSpecificationIdentifier = identifier ?? Source.SpecificationIdentifier;
            Failure = ConversionFailure.SourceRead;
            return;
        }

        var original = Import.Invoice;
        TargetSpecificationIdentifier = identifier ?? original.SpecificationIdentifier;
        var candidate = original with { SpecificationIdentifier = TargetSpecificationIdentifier };
        if (TargetRelease is { } release)
        {
            Export = CiiWriter.Preview(candidate, release);
            PrecisionFindings = AmountPrecision.CheckCii(candidate);
        }
        else
        {
            var extension = candidate.SpecificationIdentifier == XRechnungInvoice.ExtensionSpecificationIdentifier;
            var credit = UblDocumentTypes.IsCreditNote(candidate.TypeCode) && !(extension && candidate.TypeCode.Trim() == "81");
            TargetSyntax = credit ? InvoiceXmlSyntax.UblCreditNote : InvoiceXmlSyntax.UblInvoice;
            Export = PreviewUbl(candidate);
            PrecisionFindings = AmountPrecision.CheckUbl(candidate);
        }

        // Try the real writer even for a predicted refusal. A prediction alone cannot establish the outcome.
        byte[] xml;
        try
        {
            xml = TargetRelease is { } selected ? CiiWriter.ToBytes(candidate, selected) : UblWriter.ToBytes(candidate);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // Writer and reader exception text can contain supplier data.
            Failure = ConversionFailure.Write;
            return;
        }

        TargetXml = xml;
        try
        {
            ReadBack = TargetSyntax == InvoiceXmlSyntax.Cii ? CiiReader.Read(xml) : UblReader.Read(xml);
        }
        catch (InvoiceReadException)
        {
            Failure = ConversionFailure.TargetRead;
            return;
        }

        Differences = InvoiceComparer.Compare(original, ReadBack);
    }

    private static InvoiceExportReport PreviewUbl(Invoice candidate)
    {
        var preview = UblWriter.Preview(candidate);
        if (InvoiceProfiles.Find(candidate.SpecificationIdentifier) is not null || XRechnungInvoice.IsXRechnung(candidate.SpecificationIdentifier))
        {
            // The preview itself reports a profile that exists only in CII.
            return preview;
        }

        // The UBL writer accepts arbitrary customization IDs.
        var unknown = new ExportFinding(ExportEffect.Unassessed, new("SpecificationIdentifier", "BT-24"),
            "The UBL assessment covers EN 16931 and XRechnung identifiers only.");
        return preview with { Findings = [.. preview.Findings, unknown] };
    }

    private ConversionStatus Outcome()
    {
        if (TargetXml.IsEmpty)
        {
            return ConversionStatus.Blocked;
        }

        if (Failure is not null || Import?.IsComplete != true || Differences.Any(d => d.Kind == InvoiceDifferenceKind.Ambiguous)
            || Export!.Findings.Any(f => f.Effect is ExportEffect.Unassessed or ExportEffect.UnsupportedByProfile) || Export.HasWriteBlocker)
        {
            return ConversionStatus.Incomplete;
        }

        if (HasChanges)
        {
            return ConversionStatus.ChangesDetected;
        }

        // A prediction without a confirmed difference still deserves review.
        return Export.Findings.Count == 0 ? ConversionStatus.NoChangesWithinScope : ConversionStatus.Incomplete;
    }
}
