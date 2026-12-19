namespace Raitung.Documents;

/// <summary>Related evidence for one model occurrence, preserving each stage and original XML location.</summary>
/// <param name="Field">The source property or group, or the target occurrence for a target-only group.
/// An unmapped source finding without a field gets its own group.</param>
/// <param name="TargetOnly">The observation has no known source occurrence.</param>
/// <param name="Imports">Findings while reading the original XML.</param>
/// <param name="Predictions">Forecasts for this occurrence on the selected target.</param>
/// <param name="Observations">Differences actually observed between the imported and read-back models.</param>
public sealed record ConversionGroup(InvoiceField? Field, bool TargetOnly, ValueList<ImportFinding> Imports,
    ValueList<ExportFinding> Predictions, ValueList<InvoiceDifference> Observations)
{
    internal static ValueList<ConversionGroup> Collect(InvoiceConversionReport report)
    {
        List<Builder> groups = [];
        Dictionary<InvoiceField, Builder> bySource = [];
        Dictionary<InvoiceField, Builder?> destinations = [];

        Builder New(InvoiceField? field, bool targetOnly = false)
        {
            var group = new Builder(field, targetOnly);
            groups.Add(group);
            return group;
        }

        Builder Source(InvoiceField? field)
        {
            if (field is null)
            {
                return New(null);
            }

            if (!bySource.TryGetValue(field, out var group))
            {
                group = New(field);
                bySource.Add(field, group);
            }

            return group;
        }

        foreach (var import in report.Import?.Findings ?? [])
        {
            Source(import.Field).Imports.Add(import);
        }

        foreach (var prediction in report.Export?.Findings ?? [])
        {
            var group = Source(prediction.Field);
            group.Predictions.Add(prediction);
            if (prediction.TargetField is { } target && !destinations.TryAdd(target, group) && destinations[target] != group)
            {
                destinations[target] = null;
            }
        }

        foreach (var difference in report.Differences)
        {
            // Moving a value (for example BT-84) produces a removal and an addition. Link an
            // addition only through an explicit unique destination. Never pair ambiguous sides by index.
            var group = difference.Before is { } before ? Source(before)
                : difference.Kind == InvoiceDifferenceKind.Added && destinations.GetValueOrDefault(difference.After!) is { } origin
                    ? origin : New(difference.After, targetOnly: true);
            group.Observations.Add(difference);
        }

        return groups.Select(g => g.Build()).ToValueList();
    }

    private sealed class Builder(InvoiceField? field, bool targetOnly)
    {
        public List<ImportFinding> Imports { get; } = [];
        public List<ExportFinding> Predictions { get; } = [];
        public List<InvoiceDifference> Observations { get; } = [];

        public ConversionGroup Build() => new(field, targetOnly, Imports.ToValueList(), Predictions.ToValueList(), Observations.ToValueList());
    }
}
