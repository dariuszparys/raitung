using System.Reflection;

namespace Rechnungswerk.Schematron;

/// <summary>
/// The files a schema may read: the rule file itself, the files it includes and the documents its expressions open
/// with <c>document()</c> or <c>doc()</c>. Nothing else is reachable: no network, no absolute path and no file
/// outside the registered directory. Paths are relative, separated by <c>/</c> and case-sensitive.
/// </summary>
/// <remarks>Instances are immutable; the <c>With</c> methods return a new set.</remarks>
public sealed class SchematronResources
{
    private readonly string? _directory;
    private readonly Dictionary<string, Func<Stream>> _entries;

    private SchematronResources(string? directory, Dictionary<string, Func<Stream>> entries)
    {
        _directory = directory;
        _entries = entries;
    }

    /// <summary>A set without any file.</summary>
    public static SchematronResources Empty { get; } = new(null, new Dictionary<string, Func<Stream>>(StringComparer.Ordinal));

    /// <summary>Serves the files below <paramref name="directory"/> and nothing outside it.</summary>
    /// <param name="directory">The root directory; relative paths resolve against it.</param>
    /// <returns>The resource set.</returns>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist.</exception>
    public static SchematronResources FromDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var full = Path.GetFullPath(directory);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"The directory \"{directory}\" does not exist.");
        }

        return new SchematronResources(Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar, new Dictionary<string, Func<Stream>>(StringComparer.Ordinal));
    }

    /// <summary>
    /// Serves the embedded resources of <paramref name="assembly"/> whose logical name starts with
    /// <paramref name="prefix"/>; the rest of the name is the path (embed with a <c>LogicalName</c> that uses <c>/</c>).
    /// </summary>
    /// <param name="assembly">The assembly that embeds the files.</param>
    /// <param name="prefix">The common prefix of the logical names, such as <c>rules/ferd/</c>.</param>
    /// <returns>The resource set.</returns>
    public static SchematronResources FromEmbeddedResources(Assembly assembly, string prefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(prefix);
        var entries = new Dictionary<string, Func<Stream>>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal) && Normalize(null, name[prefix.Length..]) is { } path)
            {
                entries[path] = () => assembly.GetManifestResourceStream(name)!;
            }
        }

        return new SchematronResources(null, entries);
    }

    /// <summary>Returns a set that also serves <paramref name="content"/> at <paramref name="path"/>.</summary>
    /// <param name="path">The relative path, such as <c>codelists/countries.xml</c>.</param>
    /// <param name="content">The file content.</param>
    /// <returns>The new resource set.</returns>
    public SchematronResources With(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var copy = content.ToArray();
        return With(path, () => new MemoryStream(copy, writable: false));
    }

    /// <summary>Returns a set that also serves the stream returned by <paramref name="open"/> at <paramref name="path"/>.</summary>
    /// <param name="path">The relative path.</param>
    /// <param name="open">Opens a new stream over the content on every call.</param>
    /// <returns>The new resource set.</returns>
    public SchematronResources With(string path, Func<Stream> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        var normalized = Normalize(null, path) ?? throw new ArgumentException($"\"{path}\" is not a relative path.", nameof(path));
        var entries = new Dictionary<string, Func<Stream>>(_entries, StringComparer.Ordinal) { [normalized] = open };
        return new SchematronResources(_directory, entries);
    }

    /// <summary>Whether a file exists at the path.</summary>
    /// <param name="path">The relative path.</param>
    /// <returns><see langword="true"/> if the file can be opened.</returns>
    public bool Contains(string path) => Normalize(null, path) is { } normalized && (_entries.ContainsKey(normalized) || DirectoryFile(normalized) is not null);

    internal Stream? Open(string normalizedPath)
    {
        if (_entries.TryGetValue(normalizedPath, out var open))
        {
            return open();
        }

        return DirectoryFile(normalizedPath) is { } file ? File.OpenRead(file) : null;
    }

    private string? DirectoryFile(string normalizedPath)
    {
        if (_directory is null)
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(_directory, normalizedPath.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(_directory, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    /// <summary>
    /// Resolves <paramref name="relative"/> against the directory of <paramref name="basePath"/>. Returns
    /// <see langword="null"/> for absolute paths, URIs with a scheme and paths that leave the root.
    /// </summary>
    internal static string? Normalize(string? basePath, string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Contains(':', StringComparison.Ordinal) || relative.Contains('\\', StringComparison.Ordinal)
            || relative.StartsWith('/') || relative.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        var segments = new List<string>();
        if (basePath is not null)
        {
            var directory = basePath.LastIndexOf('/');
            if (directory > 0)
            {
                segments.AddRange(basePath[..directory].Split('/'));
            }
        }

        foreach (var segment in relative.Split('/'))
        {
            switch (segment)
            {
                case "" or ".":
                    break;
                case "..":
                    if (segments.Count == 0)
                    {
                        return null;
                    }

                    segments.RemoveAt(segments.Count - 1);
                    break;
                default:
                    segments.Add(segment);
                    break;
            }
        }

        return segments.Count == 0 ? null : string.Join('/', segments);
    }
}
