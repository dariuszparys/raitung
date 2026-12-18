using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Xml;
using System.Xml.Schema;
using Raitung.CodeLists;

namespace Raitung.Cii;

/// <summary>
/// Validates a CII document against the XSD of its profile. The schemas are embedded in the assembly; nothing is
/// loaded from the network or the file system.
/// </summary>
/// <remarks>
/// Every finding is an <see cref="IssueKind.Format"/> error with line and position: a document that is not
/// well-formed, has a root other than a CII invoice, or violates the schema is not an e-invoice.
/// The Factur-X profiles have one schema for each <see cref="FacturXRelease"/>. The overloads without a release use
/// <see cref="FacturXRelease.V1092"/>. The release does not change the schema of the XRechnung profile.
/// </remarks>
public static class CiiSchemaValidator
{
    private const string FacturX = "Raitung/Schemas/FacturX/";
    private const string FacturX110 = "Raitung/Schemas/FacturX-1.10/";

    private static readonly ConcurrentDictionary<string, XmlSchemaSet> s_schemas = new(StringComparer.Ordinal);

    /// <summary>The Factur-X 1.10 schema of each profile, by the resource name of its 1.09.2 schema.</summary>
    private static readonly FrozenDictionary<string, string> s_release110 = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [FacturX + "MINIMUM/FACTUR-X_MINIMUM.xsd"] = FacturX110 + "MINIMUM/Factur-X_MINIMUM.xsd",
        [FacturX + "BASIC-WL/FACTUR-X_BASICWL.xsd"] = FacturX110 + "BASIC-WL/Factur-X_BASICWL.xsd",
        [FacturX + "BASIC/FACTUR-X_BASIC.xsd"] = FacturX110 + "BASIC/Factur-X_BASIC.xsd",
        [FacturX + "EN16931/FACTUR-X_EN16931.xsd"] = FacturX110 + "EN16931/Factur-X_EN16931.xsd",
        [FacturX + "EXTENDED/FACTUR-X_EXTENDED.xsd"] = FacturX110 + "EXTENDED/Factur-X_EXTENDED.xsd",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// Validates a document against the schema of the profile its specification identifier (BT-24) names.
    /// </summary>
    /// <param name="xml">The XML document.</param>
    /// <returns>The report; format errors only.</returns>
    public static ValidationReport Validate(byte[] xml) => Validate(xml, FacturXRelease.V1092);

    /// <summary>
    /// Validates a document against the schema of the profile its specification identifier (BT-24) names, in the
    /// given Factur-X release.
    /// </summary>
    /// <param name="xml">The XML document.</param>
    /// <param name="release">The Factur-X release whose schema checks a Factur-X profile.</param>
    /// <returns>The report; format errors only.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is an unknown release.</exception>
    public static ValidationReport Validate(byte[] xml, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(xml);
        CheckRelease(release);
        string? identifier;
        try
        {
            identifier = ReadSpecificationIdentifier(xml);
        }
        catch (XmlException exception)
        {
            return Report(NotWellFormed(exception));
        }

        var profile = InvoiceProfiles.Find(identifier);
        if (profile?.CiiSchemaResource is null)
        {
            return Report(new ValidationIssue
            {
                Kind = IssueKind.Format,
                Severity = IssueSeverity.Error,
                Message = profile is null
                    ? $"The specification identifier (BT-24) '{identifier}' names no known profile; no schema to validate against."
                    : $"No CII schema is bundled for profile {profile.Name}.",
            });
        }

        return Validate(xml, profile, release);
    }

    /// <summary>Validates a document against the schema of the given profile.</summary>
    /// <param name="xml">The XML document.</param>
    /// <param name="profile">The profile; it must bundle a CII schema.</param>
    /// <returns>The report; format errors only.</returns>
    public static ValidationReport Validate(byte[] xml, InvoiceProfile profile) => Validate(xml, profile, FacturXRelease.V1092);

    /// <summary>Validates a document against the schema of the given profile in the given Factur-X release.</summary>
    /// <param name="xml">The XML document.</param>
    /// <param name="profile">The profile; it must bundle a CII schema.</param>
    /// <param name="release">The Factur-X release whose schema checks a Factur-X profile.</param>
    /// <returns>The report; format errors only.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is an unknown release.</exception>
    public static ValidationReport Validate(byte[] xml, InvoiceProfile profile, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(xml);
        using var stream = new MemoryStream(xml, writable: false);
        return Validate(stream, profile, release);
    }

    /// <summary>Validates a document against the schema of the given profile.</summary>
    /// <param name="xml">The stream with the XML document.</param>
    /// <param name="profile">The profile; it must bundle a CII schema.</param>
    /// <returns>The report; format errors only.</returns>
    public static ValidationReport Validate(Stream xml, InvoiceProfile profile) => Validate(xml, profile, FacturXRelease.V1092);

    /// <summary>Validates a document against the schema of the given profile in the given Factur-X release.</summary>
    /// <param name="xml">The stream with the XML document.</param>
    /// <param name="profile">The profile; it must bundle a CII schema.</param>
    /// <param name="release">The Factur-X release whose schema checks a Factur-X profile.</param>
    /// <returns>The report; format errors only.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is an unknown release.</exception>
    public static ValidationReport Validate(Stream xml, InvoiceProfile profile, FacturXRelease release)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(profile);
        CheckRelease(release);
        var resource = profile.CiiSchemaResource
            ?? throw new ArgumentException($"No CII schema is bundled for profile {profile.Name}.", nameof(profile));
        if (release == FacturXRelease.V110 && s_release110.TryGetValue(resource, out var release110))
        {
            resource = release110;
        }

        var issues = new List<ValidationIssue>();
        var settings = SecureXml.ReaderSettings();
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = s_schemas.GetOrAdd(resource, Compile);
        // Without this flag, an element that no schema declares (a wrong root, for example) passes silently.
        settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, e) => issues.Add(new ValidationIssue
        {
            Kind = IssueKind.Format,
            Severity = IssueSeverity.Error,
            Message = e.Message,
            LineNumber = e.Exception?.LineNumber,
            LinePosition = e.Exception?.LinePosition,
        });

        try
        {
            using var reader = XmlReader.Create(xml, settings);
            if (reader.MoveToContent() == XmlNodeType.Element
                && (reader.LocalName != CiiNamespaces.RootElement || reader.NamespaceURI != CiiNamespaces.Rsm))
            {
                var line = reader as IXmlLineInfo;
                issues.Add(new ValidationIssue
                {
                    Kind = IssueKind.Format,
                    Severity = IssueSeverity.Error,
                    Message = $"The root element is {{{reader.NamespaceURI}}}{reader.LocalName}, not a CII invoice ({{{CiiNamespaces.Rsm}}}{CiiNamespaces.RootElement}).",
                    LineNumber = line?.LineNumber,
                    LinePosition = line?.LinePosition,
                });
            }

            while (reader.Read())
            {
            }
        }
        catch (XmlException exception)
        {
            issues.Add(NotWellFormed(exception));
        }

        return new ValidationReport(issues.ToValueList());
    }

    private static void CheckRelease(FacturXRelease release)
    {
        if (release is not (FacturXRelease.V1092 or FacturXRelease.V110))
        {
            throw new ArgumentOutOfRangeException(nameof(release), release, "Unsupported Factur-X release.");
        }
    }

    private static XmlSchemaSet Compile(string resource)
    {
        var resolver = new EmbeddedSchemaResolver();
        var set = new XmlSchemaSet { XmlResolver = resolver };
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = resolver };
        using (var reader = XmlReader.Create(
                   (Stream)resolver.GetEntity(EmbeddedSchemaResolver.ToUri(resource), null, typeof(Stream))!,
                   settings,
                   EmbeddedSchemaResolver.ToUri(resource).AbsoluteUri))
        {
            set.Add(null, reader);
        }

        set.Compile();
        return set;
    }

    private static string? ReadSpecificationIdentifier(byte[] xml)
    {
        using var stream = new MemoryStream(xml, writable: false);
        using var reader = XmlReader.Create(stream, SecureXml.ReaderSettings());
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element
                && reader.LocalName == "GuidelineSpecifiedDocumentContextParameter"
                && reader.NamespaceURI == CiiNamespaces.Ram)
            {
                var depth = reader.Depth;
                while (reader.Read() && reader.Depth > depth)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "ID" && reader.NamespaceURI == CiiNamespaces.Ram)
                    {
                        return reader.ReadElementContentAsString().Trim();
                    }
                }

                return null;
            }
        }

        return null;
    }

    private static ValidationIssue NotWellFormed(XmlException exception) => new()
    {
        Kind = IssueKind.Format,
        Severity = IssueSeverity.Error,
        Message = $"The document is not well-formed XML: {exception.Message}",
        LineNumber = exception.LineNumber,
        LinePosition = exception.LinePosition,
    };

    private static ValidationReport Report(ValidationIssue issue) => new([issue]);
}
