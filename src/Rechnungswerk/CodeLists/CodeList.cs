using System.Collections.Frozen;

namespace Rechnungswerk.CodeLists;

/// <summary>
/// A code list held as data: the codes come from an embedded resource, not from code, so a new list version is a
/// data change.
/// </summary>
public sealed class CodeList
{
    private readonly FrozenSet<string> _lookup;

    internal CodeList(string name, string title, string source, ValueList<string> codes)
    {
        Name = name;
        Title = title;
        Source = source;
        Codes = codes;
        _lookup = codes.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>The list name, for example <c>UNTDID-5305</c>.</summary>
    public string Name { get; }

    /// <summary>What the list is used for, with the business terms that use it.</summary>
    public string Title { get; }

    /// <summary>Where the codes come from, with version.</summary>
    public string Source { get; }

    /// <summary>The codes in the order of the source.</summary>
    public ValueList<string> Codes { get; }

    /// <summary>Tells whether the list contains a code. The comparison is case-sensitive, as in the official rules.</summary>
    /// <param name="code">The code.</param>
    /// <returns><see langword="true"/> when the code is in the list.</returns>
    public bool Contains(string? code) => code is not null && _lookup.Contains(code);

    /// <inheritdoc />
    public override string ToString() => $"{Name} ({Codes.Count} codes)";

    internal static CodeList Load(string name)
    {
        var resource = $"Rechnungswerk/CodeLists/{name}.txt";
        using var stream = typeof(CodeList).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The code list resource '{resource}' is missing.");
        using var reader = new StreamReader(stream);
        var comments = new List<string>();
        var codes = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                comments.Add(line[1..].Trim());
            }
            else if (line.Length > 0)
            {
                codes.Add(line);
            }
        }

        var title = comments.Count > 0 ? comments[0] : name;
        var source = string.Join("; ", comments.Skip(1));
        return new CodeList(name, title, source, codes.ToValueList());
    }
}
