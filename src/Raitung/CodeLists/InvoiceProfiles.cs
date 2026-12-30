namespace Raitung.CodeLists;

/// <summary>
/// An invoice profile: a specification identifier (BT-24) with the data that the syntax and container layers need.
/// Profiles are data, so a new profile or a new version of one is an addition to <see cref="InvoiceProfiles"/>.
/// </summary>
public sealed record InvoiceProfile
{
    /// <summary>A short display name, for example <c>EN 16931</c>.</summary>
    public required string Name { get; init; }

    /// <summary>BT-24 Specification identifier written into new documents.</summary>
    public required string SpecificationIdentifier { get; init; }

    /// <summary>Further identifiers that denote the same profile when reading (older ZUGFeRD or Factur-X versions).</summary>
    public ValueList<string> AlternativeIdentifiers { get; init; } = [];

    /// <summary>BT-23 Business process type the profile requires, if any.</summary>
    public string? BusinessProcessType { get; init; }

    /// <summary>The conformance level written into the XMP metadata of a Factur-X / ZUGFeRD PDF.</summary>
    public required string FacturXConformanceLevel { get; init; }

    /// <summary>The file name of the XML attachment in a hybrid PDF.</summary>
    public required string FacturXFileName { get; init; }

    /// <summary>The document type written into the XMP metadata of a hybrid PDF (<c>fx:DocumentType</c>).</summary>
    public string FacturXDocumentType { get; init; } = "INVOICE";

    /// <summary>
    /// The version written into the XMP metadata of a hybrid PDF (<c>fx:Version</c>): <c>1.0</c> for the Factur-X
    /// profiles in every release, and the version of the XRechnung standard for XRECHNUNG.
    /// </summary>
    public string FacturXVersion { get; init; } = "1.0";

    /// <summary>
    /// The default relationship of the XML attachment to the PDF (the PDF name of <c>/AFRelationship</c> without the
    /// slash): <c>Alternative</c> when the XML is an equivalent form of the invoice, <c>Data</c> for the profiles that
    /// are not a complete invoice (MINIMUM and BASIC WL).
    /// </summary>
    public string FacturXRelationship { get; init; } = "Alternative";

    /// <summary>
    /// The embedded resource name of the main CII XSD for this profile, or <see langword="null"/> when this version of
    /// the library does not bundle one. The Factur-X profiles use the FeRD schema of the profile (as Mustang does);
    /// XRechnung uses the UN/CEFACT CII D16B schema (as the KoSIT validator does).
    /// </summary>
    public string? CiiSchemaResource { get; init; }

    /// <summary>Tells whether an identifier denotes this profile.</summary>
    /// <param name="specificationIdentifier">A BT-24 value.</param>
    /// <returns><see langword="true"/> when the value is the profile's identifier or one of its alternatives.</returns>
    public bool Matches(string? specificationIdentifier)
    {
        if (specificationIdentifier is null)
        {
            return false;
        }

        var value = specificationIdentifier.Trim();
        if (value == SpecificationIdentifier)
        {
            return true;
        }

        foreach (var alternative in AlternativeIdentifiers)
        {
            if (value == alternative)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Known invoice profiles and their syntax, validation and attachment metadata.</summary>
public static class InvoiceProfiles
{
    /// <summary>Factur-X / ZUGFeRD MINIMUM. Not an EN 16931 invoice; data only.</summary>
    public static InvoiceProfile Minimum { get; } = new()
    {
        Name = "MINIMUM",
        SpecificationIdentifier = "urn:factur-x.eu:1p0:minimum",
        AlternativeIdentifiers = ["urn:zugferd.de:2p0:minimum"],
        FacturXConformanceLevel = "MINIMUM",
        FacturXFileName = "factur-x.xml",
        FacturXRelationship = "Data",
        CiiSchemaResource = "Raitung/Schemas/FacturX/MINIMUM/FACTUR-X_MINIMUM.xsd",
    };

    /// <summary>Factur-X / ZUGFeRD BASIC WL. Not an EN 16931 invoice; data only.</summary>
    public static InvoiceProfile BasicWl { get; } = new()
    {
        Name = "BASIC WL",
        SpecificationIdentifier = "urn:factur-x.eu:1p0:basicwl",
        AlternativeIdentifiers = ["urn:zugferd.de:2p0:basicwl"],
        FacturXConformanceLevel = "BASIC WL",
        FacturXFileName = "factur-x.xml",
        FacturXRelationship = "Data",
        CiiSchemaResource = "Raitung/Schemas/FacturX/BASIC-WL/FACTUR-X_BASICWL.xsd",
    };

    /// <summary>Factur-X / ZUGFeRD BASIC. Data only.</summary>
    public static InvoiceProfile Basic { get; } = new()
    {
        Name = "BASIC",
        SpecificationIdentifier = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
        AlternativeIdentifiers = ["urn:cen.eu:en16931:2017#compliant#urn:zugferd.de:2p0:basic"],
        FacturXConformanceLevel = "BASIC",
        FacturXFileName = "factur-x.xml",
        CiiSchemaResource = "Raitung/Schemas/FacturX/BASIC/FACTUR-X_BASIC.xsd",
    };

    /// <summary>EN 16931 (Factur-X / ZUGFeRD profile EN 16931, formerly COMFORT).</summary>
    public static InvoiceProfile En16931 { get; } = new()
    {
        Name = "EN 16931",
        SpecificationIdentifier = "urn:cen.eu:en16931:2017",
        FacturXConformanceLevel = "EN 16931",
        FacturXFileName = "factur-x.xml",
        CiiSchemaResource = "Raitung/Schemas/FacturX/EN16931/FACTUR-X_EN16931.xsd",
    };

    /// <summary>Factur-X / ZUGFeRD EXTENDED. Data only.</summary>
    public static InvoiceProfile Extended { get; } = new()
    {
        Name = "EXTENDED",
        SpecificationIdentifier = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended",
        AlternativeIdentifiers = ["urn:cen.eu:en16931:2017#conformant#urn:zugferd.de:2p0:extended"],
        FacturXConformanceLevel = "EXTENDED",
        FacturXFileName = "factur-x.xml",
        CiiSchemaResource = "Raitung/Schemas/FacturX/EXTENDED/FACTUR-X_EXTENDED.xsd",
    };

    /// <summary>XRechnung 3.0 (German CIUS of EN 16931). Data only.</summary>
    public static InvoiceProfile XRechnung { get; } = new()
    {
        Name = "XRECHNUNG",
        SpecificationIdentifier = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0",
        BusinessProcessType = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0",
        FacturXConformanceLevel = "XRECHNUNG",
        FacturXFileName = "xrechnung.xml",
        FacturXVersion = "3.0",
        CiiSchemaResource = "Raitung/Schemas/UNCEFACT/D16B/CrossIndustryInvoice_100pD16B.xsd",
    };

    /// <summary>All known profiles, from the smallest to the largest.</summary>
    public static ValueList<InvoiceProfile> All { get; } = [Minimum, BasicWl, Basic, En16931, Extended, XRechnung];

    /// <summary>Finds the profile a specification identifier (BT-24) denotes.</summary>
    /// <param name="specificationIdentifier">A BT-24 value.</param>
    /// <returns>The profile, or <see langword="null"/> when the identifier is unknown.</returns>
    public static InvoiceProfile? Find(string? specificationIdentifier)
    {
        foreach (var profile in All)
        {
            if (profile.Matches(specificationIdentifier))
            {
                return profile;
            }
        }

        return null;
    }
}
