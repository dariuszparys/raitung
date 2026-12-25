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
        var sources = new FieldIndex();
        var destinations = new FieldIndex();
        var predictions = report.Export?.Findings ?? [];
        foreach (var prediction in predictions)
        {
            sources.Add(prediction.Field, prediction);
            if (prediction.TargetField is { } target)
            {
                destinations.Add(target, prediction);
            }
        }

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

            field = sources.Match(field) ?? field;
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

        foreach (var prediction in predictions)
        {
            Source(prediction.Field).Predictions.Add(prediction);
        }

        foreach (var difference in report.Differences)
        {
            // Moving a value (for example BT-84) produces a removal and an addition. Link an
            // addition only through an explicit unique destination. Never pair ambiguous sides by index.
            var group = difference.Before is { } before ? Source(before)
                : difference.Kind == InvoiceDifferenceKind.Added && destinations.Match(difference.After!) is { } origin
                    ? Source(origin) : New(difference.After, targetOnly: true);
            group.Observations.Add(difference);
        }

        return groups.Select(g => g.Build()).ToValueList();
    }

    // Prefer an exact prediction, then the nearest composite term such as an attachment (BT-125).
    // Only an explicit group move (for example BG-3) can link children with different term numbers.
    private sealed class FieldIndex
    {
        private readonly Dictionary<InvoiceField, InvoiceField?> _terms = [];
        private readonly Dictionary<string, InvoiceField?> _movedGroups = new(StringComparer.Ordinal);
        private readonly HashSet<int> _lengths = [];

        public void Add(InvoiceField key, ExportFinding prediction)
        {
            Link(_terms, key, prediction.Field);
            _lengths.Add(key.Path.Length);
            if (prediction.TargetField is not null && key.Term?.StartsWith("BG-", StringComparison.Ordinal) == true)
            {
                Link(_movedGroups, key.Path, prediction.Field);
            }
        }

        private static void Link<T>(Dictionary<T, InvoiceField?> links, T key, InvoiceField origin) where T : notnull
        {
            if (!links.TryAdd(key, origin) && links[key] != origin)
            {
                links[key] = null;
            }
        }

        public InvoiceField? Match(InvoiceField field)
        {
            // A deeply nested sub-line has hundreds of parents. Copy only a parent path as long as an indexed one.
            for (var length = field.Path.Length; length > 0; length = field.Path.LastIndexOf('.', length - 1))
            {
                if (!_lengths.Contains(length))
                {
                    continue;
                }

                var path = field.Path[..length];
                if ((length < field.Path.Length && _movedGroups.TryGetValue(path, out var origin))
                    || _terms.TryGetValue(field with { Path = path }, out origin))
                {
                    return origin;
                }
            }

            return null;
        }
    }

    private sealed class Builder(InvoiceField? field, bool targetOnly)
    {
        public List<ImportFinding> Imports { get; } = [];
        public List<ExportFinding> Predictions { get; } = [];
        public List<InvoiceDifference> Observations { get; } = [];

        public ConversionGroup Build() => new(field, targetOnly, Imports.ToValueList(), Predictions.ToValueList(), Observations.ToValueList());
    }
}
