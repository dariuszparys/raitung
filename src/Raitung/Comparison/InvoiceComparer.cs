using System.Globalization;
using Raitung.Calculation;

namespace Raitung;

/// <summary>A model property or group, with zero-based occurrences relative to an invoice.</summary>
/// <param name="Path">The path, for example <c>Lines[2].Price.NetPrice</c>. It contains no invoice values.</param>
/// <param name="Term">The business term or group, for example BT-146, when one exists.</param>
public sealed record InvoiceField(string Path, string? Term = null);

/// <summary>How the original and revised invoice differ.</summary>
public enum InvoiceDifferenceKind
{
    /// <summary>A value is present only in the revised invoice.</summary>
    Added,
    /// <summary>A value is present only in the original invoice.</summary>
    Removed,
    /// <summary>Both values are present but unequal.</summary>
    Changed,
    /// <summary>This occurrence could not be matched reliably. Its contents were not compared.</summary>
    Ambiguous,
}

/// <summary>A difference identified by reference, without copying invoice values into diagnostics.</summary>
/// <param name="Kind">The comparison outcome.</param>
/// <param name="Before">The original occurrence, absent for additions and unmatched revised occurrences.</param>
/// <param name="After">The revised occurrence, absent for removals and unmatched original occurrences.</param>
public sealed record InvoiceDifference(InvoiceDifferenceKind Kind, InvoiceField? Before, InvoiceField? After);

/// <summary>Compares stored business terms independently of XML syntax and validation.</summary>
public static partial class InvoiceComparer
{
    /// <summary>Compares the supplied models without recalculating amounts or comparing XML or PDF content.</summary>
    /// <param name="before">The original invoice.</param>
    /// <param name="after">The revised invoice.</param>
    /// <returns>Differences in traversal order. An ambiguous occurrence needs separate review.</returns>
    /// <exception cref="InvalidOperationException">The line hierarchy exceeds 256 levels or the available stack.</exception>
    /// <remarks>
    /// Lines match by ID within their parent, VAT breakdowns by category and rate (and exemption for splits),
    /// multiple transfers by account. Other collections represent ordered slots. Strings compare ordinally,
    /// decimals numerically. Empty groups with no populated terms carry no values.
    /// </remarks>
    public static ValueList<InvoiceDifference> Compare(Invoice before, Invoice after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        List<InvoiceDifference> differences = [];
        CompareInvoice(new Scope(differences, "", ""), before, after);
        return differences.ToValueList();
    }

    // Keep the two paths separate all the way down. A line can move, as can a child inside it.
    private sealed class Scope(List<InvoiceDifference> differences, string before, string after)
    {
        private static string Path(string parent, string property) => parent.Length == 0 ? property : parent + "." + property;

        public Scope Child(string property) => new(differences, Path(before, property), Path(after, property));

        public void Value(string property, string? term, object? a, object? b)
        {
            if (Equals(a, b))
            {
                return;
            }

            var kind = a is null ? InvoiceDifferenceKind.Added : b is null ? InvoiceDifferenceKind.Removed : InvoiceDifferenceKind.Changed;
            differences.Add(new(kind, a is null ? null : new(Path(before, property), term), b is null ? null : new(Path(after, property), term)));
        }

        public void Ordered<T>(string property, ValueList<T>? a, ValueList<T>? b, Action<Scope, T?, T?> compare) where T : class
        {
            a ??= [];
            b ??= [];
            for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
            {
                compare(Child(At(property, i)), i < a.Count ? a[i] : null, i < b.Count ? b[i] : null);
            }
        }

        private static string At(string property, int i) => string.Create(CultureInfo.InvariantCulture, $"{property}[{i}]");

        // A missing key or a duplicate on either side makes the whole set of candidates indeterminate.
        // Visit in model order, never in hash order. Each ambiguous occurrence gets its own one-sided reference.
        public void Match<T>(string property, string group, ValueList<T> a, ValueList<T> b,
            Func<T, object?> key, Action<Scope, T?, T?> compare) where T : class
        {
            var left = Index(a);
            var right = Index(b);
            for (var i = 0; i < a.Count; i++)
            {
                var path = At(property, i);
                if (key(a[i]) is not { } id || left[id] < 0 || right.GetValueOrDefault(id) < 0)
                {
                    differences.Add(new(InvoiceDifferenceKind.Ambiguous, new(Path(before, path), group), null));
                }
                else if (right.TryGetValue(id, out var j))
                {
                    compare(new Scope(differences, Path(before, path), Path(after, At(property, j))), a[i], b[j]);
                }
                else
                {
                    compare(Child(path), a[i], null);
                }
            }

            for (var j = 0; j < b.Count; j++)
            {
                var path = At(property, j);
                if (key(b[j]) is not { } id || right[id] < 0 || left.GetValueOrDefault(id) < 0)
                {
                    differences.Add(new(InvoiceDifferenceKind.Ambiguous, null, new(Path(after, path), group)));
                }
                else if (!left.ContainsKey(id))
                {
                    compare(Child(path), null, b[j]);
                }
            }

            Dictionary<object, int> Index(ValueList<T> items)
            {
                Dictionary<object, int> index = [];
                for (var i = 0; i < items.Count; i++)
                {
                    if (key(items[i]) is { } id && !index.TryAdd(id, i))
                    {
                        index[id] = -1;
                    }
                }

                return index;
            }
        }
    }

    private static void CompareVat(Scope scope, ValueList<VatBreakdown> a, ValueList<VatBreakdown> b)
    {
        // Only use the exemption as identity for a split. Otherwise a corrected reason is a changed BT-120/121.
        var splits = a.GroupBy(RateKey).Concat(b.GroupBy(RateKey))
            .Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet();
        scope.Match("VatBreakdown", "BG-23", a, b, Key, static (s, x, y) =>
        {
            s.Value("CategoryCode", "BT-118", x?.CategoryCode, y?.CategoryCode);
            s.Value("Rate", "BT-119", x?.Rate, y?.Rate);
            s.Value("ExemptionReason", "BT-120", x?.ExemptionReason, y?.ExemptionReason);
            s.Value("ExemptionReasonCode", "BT-121", x?.ExemptionReasonCode, y?.ExemptionReasonCode);
            s.Value("TaxableAmount", "BT-116", x?.TaxableAmount, y?.TaxableAmount);
            s.Value("TaxableAmountIncludingVat", "BT-X-629", x?.TaxableAmountIncludingVat, y?.TaxableAmountIncludingVat);
            s.Value("TaxAmount", "BT-117", x?.TaxAmount, y?.TaxAmount);
        });

        static (string, decimal?) RateKey(VatBreakdown entry) => (entry.CategoryCode, VatKey.GroupRate(entry.CategoryCode, entry.Rate));

        object? Key(VatBreakdown entry) => string.IsNullOrWhiteSpace(entry.CategoryCode) ? null
            : splits.Contains(RateKey(entry)) ? VatKey.Of(entry).Group : RateKey(entry);
    }
}
