using Rechnungswerk.Schematron.Engine;

namespace Rechnungswerk.Schematron;

/// <summary>
/// A compiled ISO Schematron schema with XPath 2.0 expressions (query binding <c>xslt2</c>), including
/// <c>xsl:function</c>. Load it once and validate any number of documents, also from several threads at once.
/// </summary>
/// <remarks>
/// Every construct the engine cannot evaluate is a load error (<see cref="SchematronLoadException"/>), never a rule
/// that silently passes. Where Saxon-HE departs from the XPath specification the engine follows Saxon by default and
/// reports the departure (see <see cref="SchematronOptions.SaxonCompatible"/>).
/// </remarks>
public sealed class SchematronSchema
{
    private readonly CompiledSchema _schema;
    private readonly SchematronOptions _options;

    private SchematronSchema(CompiledSchema schema, SchematronOptions options)
    {
        _schema = schema;
        _options = options;
    }

    internal CompiledSchema Compiled => _schema;

    /// <summary>The schema's title, if it has one.</summary>
    public string? Title => _schema.Title;

    /// <summary>The schema's <c>schemaVersion</c>, if it has one.</summary>
    public string? SchemaVersion => _schema.SchemaVersion;

    /// <summary>The phase that runs: a phase id or <c>#ALL</c>.</summary>
    public string Phase => _schema.Phase;

    /// <summary>The ids of the phases the schema declares.</summary>
    public IReadOnlyList<string> Phases => _schema.Phases;

    /// <summary>How many patterns run in the selected phase.</summary>
    public int PatternCount => _schema.Patterns.Count;

    /// <summary>How many rules run in the selected phase.</summary>
    public int RuleCount => _schema.Patterns.Sum(p => p.Rules.Count);

    /// <summary>How many asserts and reports run in the selected phase.</summary>
    public int AssertionCount => _schema.Patterns.Sum(p => p.Rules.Sum(r => r.Assertions.Count));

    /// <summary>
    /// Loads a rule file. Includes and <c>document()</c> may reach every file in the file's directory and below,
    /// nothing else; use <see cref="Load(SchematronResources, string, SchematronOptions?)"/> for other layouts.
    /// </summary>
    /// <param name="path">The rule file.</param>
    /// <param name="options">Options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The compiled schema.</returns>
    /// <exception cref="SchematronLoadException">The rules contain errors or unsupported constructs.</exception>
    public static SchematronSchema Load(string path, SchematronOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        return Load(SchematronResources.FromDirectory(Path.GetDirectoryName(full)!), Path.GetFileName(full), options);
    }

    /// <summary>Loads the rule file at <paramref name="path"/> within <paramref name="resources"/>.</summary>
    /// <param name="resources">The files the schema may read.</param>
    /// <param name="path">The relative path of the rule file, such as <c>cii/XRechnung-CII-validation.sch</c>.</param>
    /// <param name="options">Options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The compiled schema.</returns>
    /// <exception cref="SchematronLoadException">The rules contain errors or unsupported constructs.</exception>
    public static SchematronSchema Load(SchematronResources resources, string path, SchematronOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new SchematronOptions();
        return new SchematronSchema(SchemaLoader.Load(resources, path, null, options), options);
    }

    /// <summary>Loads a rule file from a stream; its includes and documents come from <paramref name="resources"/>.</summary>
    /// <param name="schema">The rule file.</param>
    /// <param name="resources">The files the schema may read, or <see langword="null"/> for none.</param>
    /// <param name="path">The relative path the rule file stands for, which includes resolve against.</param>
    /// <param name="options">Options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The compiled schema.</returns>
    /// <exception cref="SchematronLoadException">The rules contain errors or unsupported constructs.</exception>
    public static SchematronSchema Load(Stream schema, SchematronResources? resources = null, string path = "schema.sch", SchematronOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new SchematronOptions();
        return new SchematronSchema(SchemaLoader.Load(resources ?? SchematronResources.Empty, path, schema, options), options);
    }

    /// <summary>Validates a document.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The failed assertions, successful reports and evaluation errors.</returns>
    public SchematronResult Validate(XdmDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Runner.Run(_schema, document, _options.SaxonCompatible);
    }
}
