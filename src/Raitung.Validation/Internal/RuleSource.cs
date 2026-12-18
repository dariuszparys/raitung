using Raitung.Cii;
using Raitung.Schematron;

namespace Raitung.Validation.Internal;

/// <summary>A Schematron rule set of a scenario, embedded in this assembly or supplied by the caller.</summary>
internal abstract class RuleSource
{
    private const string RulesPrefix = "Raitung.Validation/Rules/";

    private RuleSource(string name, string? supplyHint = null)
    {
        Name = name;
        SupplyHint = supplyHint;
    }

    public string Name { get; }

    public string? SupplyHint { get; }

    private const string CenSupply = $"InvoiceValidatorOptions.CenRules, EUPL-1.2, release {CenRules.TestedVersion}";
    private const string PeppolSupply = "InvoiceValidatorOptions.PeppolBillingRules, from the same OpenPeppol release";

    public static RuleSource CenCii { get; } = new Supplied("CEN EN 16931 CII", CenSupply, o => o.CenRules?.Cii);

    public static RuleSource CenUbl { get; } = new Supplied("CEN EN 16931 UBL", CenSupply, o => o.CenRules?.Ubl);

    public static RuleSource PeppolCen { get; } = new Supplied("CEN EN 16931 UBL", PeppolSupply, o => o.PeppolBillingRules?.Cen);

    public static RuleSource PeppolBilling { get; } = new Supplied("Peppol BIS Billing UBL", PeppolSupply, o => o.PeppolBillingRules?.Peppol);

    public static RuleSource XRechnungCii { get; } = new Embedded("XRechnung CII", "2.6.0", "xrechnung/", "cii/XRechnung-CII-validation.sch");

    public static RuleSource XRechnungUbl { get; } = new Embedded("XRechnung UBL", "2.6.0", "xrechnung/", "ubl/XRechnung-UBL-validation.sch");

    /// <summary>
    /// The FeRD rules of a Factur-X profile (<c>MINIMUM</c>, <c>BASIC-WL</c>, ...), in the release that
    /// <see cref="InvoiceValidatorOptions.FacturXRelease"/> selects.
    /// </summary>
    public static RuleSource Ferd(string profile) => new FacturX(
        $"Factur-X {profile}",
        new Embedded($"Factur-X {profile}", "1.09.2", "ferd/", $"FACTUR-X_{profile}.sch"),
        new Embedded($"Factur-X {profile}", "1.10.0", "ferd-1.10/", $"FACTUR-X_{profile}.sch"));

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

    private sealed class FacturX(string name, Embedded release1092, Embedded release110) : RuleSource(name)
    {
        public override string? Version(InvoiceValidatorOptions options) => Select(options).Version(options);

        public override SchematronSchema? Resolve(InvoiceValidatorOptions options) => Select(options).Resolve(options);

        private Embedded Select(InvoiceValidatorOptions options) =>
            options.FacturXRelease == FacturXRelease.V110 ? release110 : release1092;
    }

    private sealed class Supplied(string name, string supplyHint, Func<InvoiceValidatorOptions, RuleFile?> file) : RuleSource(name, supplyHint)
    {
        public override string? Version(InvoiceValidatorOptions options) => file(options)?.Version;

        public override SchematronSchema? Resolve(InvoiceValidatorOptions options) => file(options)?.Schema(options.SaxonCompatible);
    }
}
