using Rechnungswerk.Schematron;

namespace Rechnungswerk.Validation.Internal;

/// <summary>A Schematron rule set of a scenario: embedded in this assembly, or supplied at run time (CEN).</summary>
internal abstract class RuleSource
{
    private const string RulesPrefix = "Rechnungswerk.Validation/Rules/";

    private RuleSource(string name) => Name = name;

    public string Name { get; }

    public static RuleSource CenCii { get; } = new Cen("CEN EN 16931 CII", ubl: false);

    public static RuleSource CenUbl { get; } = new Cen("CEN EN 16931 UBL", ubl: true);

    public static RuleSource XRechnungCii { get; } = new Embedded("XRechnung CII", "2.6.0", "xrechnung/", "cii/XRechnung-CII-validation.sch");

    public static RuleSource XRechnungUbl { get; } = new Embedded("XRechnung UBL", "2.6.0", "xrechnung/", "ubl/XRechnung-UBL-validation.sch");

    /// <summary>The FeRD rules of a Factur-X profile (<c>MINIMUM</c>, <c>BASIC-WL</c>, ...).</summary>
    public static RuleSource Ferd(string profile) => new Embedded($"Factur-X {profile}", "1.09.2", "ferd/", $"FACTUR-X_{profile}.sch");

    /// <summary>The version of the rules that will run, or <see langword="null"/> when unknown.</summary>
    public abstract string? Version(InvoiceValidatorOptions options);

    /// <summary>The compiled rules, or <see langword="null"/> when they were not supplied.</summary>
    public abstract SchematronSchema? Resolve(InvoiceValidatorOptions options);

    private sealed class Embedded : RuleSource
    {
        private readonly string _version;
        private readonly Lazy<SchematronSchema> _saxon;
        private readonly Lazy<SchematronSchema> _specification;

        public Embedded(string name, string version, string directory, string path)
            : base(name)
        {
            _version = version;
            var resources = SchematronResources.FromEmbeddedResources(typeof(RuleSource).Assembly, RulesPrefix + directory);
            _saxon = new Lazy<SchematronSchema>(() => SchematronSchema.Load(resources, path, new SchematronOptions { SaxonCompatible = true }));
            _specification = new Lazy<SchematronSchema>(() => SchematronSchema.Load(resources, path, new SchematronOptions { SaxonCompatible = false }));
        }

        public override string? Version(InvoiceValidatorOptions options) => _version;

        public override SchematronSchema? Resolve(InvoiceValidatorOptions options) =>
            options.SaxonCompatible ? _saxon.Value : _specification.Value;
    }

    private sealed class Cen(string name, bool ubl) : RuleSource(name)
    {
        public override string? Version(InvoiceValidatorOptions options) => Rules(options)?.Version;

        public override SchematronSchema? Resolve(InvoiceValidatorOptions options) => Rules(options)?.Schema(options.SaxonCompatible);

        private CenRuleFile? Rules(InvoiceValidatorOptions options) => ubl ? options.CenRules?.Ubl : options.CenRules?.Cii;
    }
}
