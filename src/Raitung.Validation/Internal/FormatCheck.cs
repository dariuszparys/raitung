using System.Collections.Concurrent;
using System.Net;
using System.Xml;
using System.Xml.Schema;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Validation.Internal;

/// <summary>The schema check of a scenario: one XSD, embedded in a Raitung assembly.</summary>
internal abstract class FormatCheck
{
    private FormatCheck(string name) => Name = name;

    public string Name { get; }

    /// <summary>The CII D16B schema, as the KoSIT validator uses it for every CII scenario.</summary>
    public static FormatCheck CiiD16B { get; } = new Cii("UN/CEFACT CII D16B XSD", InvoiceProfiles.XRechnung);

    public static FormatCheck UblInvoice { get; } = new Ubl("OASIS UBL 2.1 Invoice XSD", "maindoc/UBL-Invoice-2.1.xsd", Query.UblInvoice, "Invoice");

    public static FormatCheck UblCreditNote { get; } = new Ubl("OASIS UBL 2.1 CreditNote XSD", "maindoc/UBL-CreditNote-2.1.xsd", Query.UblCreditNote, "CreditNote");

    /// <summary>
    /// The FeRD schema of a Factur-X profile, as Mustang uses it, in the release that
    /// <see cref="InvoiceValidatorOptions.FacturXRelease"/> selects.
    /// </summary>
    public static FormatCheck ForProfile(InvoiceProfile profile) => new Cii($"Factur-X {profile.Name} XSD", profile);

    /// <summary>The schema for a document no scenario matched: the one the KoSIT validator uses for its syntax.</summary>
    public static FormatCheck ForSyntax(InvoiceSyntax syntax) => syntax switch
    {
        InvoiceSyntax.Cii => CiiD16B,
        InvoiceSyntax.UblInvoice => UblInvoice,
        _ => UblCreditNote,
    };

    /// <summary>Checks the document; every finding is a format error.</summary>
    public abstract List<ValidationFinding> Check(byte[] xml, InvoiceValidatorOptions options);

    private sealed class Cii(string name, InvoiceProfile profile) : FormatCheck(name)
    {
        // The profile only selects the schema: XRECHNUNG's is the D16B one, whatever the Factur-X release.
        public override List<ValidationFinding> Check(byte[] xml, InvoiceValidatorOptions options) =>
            CiiSchemaValidator.Validate(xml, profile, options.FacturXRelease).Issues.Select(issue => new ValidationFinding
            {
                Kind = IssueKind.Format,
                Severity = IssueSeverity.Error,
                Outcome = FindingOutcome.Failed,
                Message = issue.Message,
                Source = Name,
                LineNumber = issue.LineNumber,
                LinePosition = issue.LinePosition,
            }).ToList();
    }

    /// <summary>
    /// The UBL 2.1 schemas of the KoSIT configuration. Only schema errors count: the extension content is validated
    /// laxly, and the warnings .NET reports for undeclared extension elements are not findings, as in Xerces.
    /// </summary>
    private sealed class Ubl(string name, string resource, string rootNamespace, string rootName) : FormatCheck(name)
    {
        private const string Prefix = "Raitung.Validation/Schemas/UBL/2.1/";

        // The W3C signature schema carries a DOCTYPE with an internal subset that only declares a fixed namespace
        // attribute (also declared on the element) and unused entities; it is read with the DTD ignored.
        private const string Signature = "common/UBL-xmldsig-core-schema-2.1.xsd";

        private static readonly ConcurrentDictionary<string, XmlSchemaSet> Schemas = new(StringComparer.Ordinal);

        public override List<ValidationFinding> Check(byte[] xml, InvoiceValidatorOptions options)
        {
            var findings = new List<ValidationFinding>();
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                ValidationType = ValidationType.Schema,
                Schemas = Schemas.GetOrAdd(resource, Compile),
            };
            settings.ValidationEventHandler += (_, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                {
                    findings.Add(Finding(e.Message, e.Exception?.LineNumber, e.Exception?.LinePosition));
                }
            };

            try
            {
                using var stream = new MemoryStream(xml, writable: false);
                using var reader = XmlReader.Create(stream, settings);
                if (reader.MoveToContent() == XmlNodeType.Element && (reader.LocalName != rootName || reader.NamespaceURI != rootNamespace))
                {
                    var line = (IXmlLineInfo)reader;
                    findings.Add(Finding(
                        $"The root element is {{{reader.NamespaceURI}}}{reader.LocalName}, not {{{rootNamespace}}}{rootName}.",
                        line.LineNumber,
                        line.LinePosition));
                    return findings;
                }

                while (reader.Read())
                {
                }
            }
            catch (XmlException exception)
            {
                findings.Add(Finding($"The document is not well-formed XML: {exception.Message}", exception.LineNumber, exception.LinePosition));
            }

            return findings;
        }

        private ValidationFinding Finding(string message, int? line, int? position) => new()
        {
            Kind = IssueKind.Format,
            Severity = IssueSeverity.Error,
            Outcome = FindingOutcome.Failed,
            Message = message,
            Source = Name,
            LineNumber = line,
            LinePosition = position,
        };

        private static XmlSchemaSet Compile(string resource)
        {
            var resolver = new EmbeddedResolver();
            var set = new XmlSchemaSet { XmlResolver = resolver };
            Add(set, resolver, Signature, DtdProcessing.Ignore);
            Add(set, resolver, resource, DtdProcessing.Prohibit);
            set.Compile();
            return set;
        }

        private static void Add(XmlSchemaSet set, EmbeddedResolver resolver, string resource, DtdProcessing dtd)
        {
            var uri = EmbeddedResolver.ToUri(Prefix + resource);
            using var stream = (Stream)resolver.GetEntity(uri, null, typeof(Stream));
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = dtd, XmlResolver = null }, uri.AbsoluteUri);
            set.Add(null, reader);
        }
    }

    /// <summary>Resolves schema imports to the XSD files embedded in this assembly and refuses everything else.</summary>
    private sealed class EmbeddedResolver : XmlResolver
    {
        private const string Scheme = "embedded";

        public static Uri ToUri(string resourceName) => new($"{Scheme}:///{resourceName}");

        public override ICredentials Credentials
        {
            set { }
        }

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            ArgumentNullException.ThrowIfNull(absoluteUri);
            if (absoluteUri.Scheme != Scheme)
            {
                throw new XmlException($"Refused to load '{absoluteUri}': only embedded schemas are resolved.");
            }

            var name = Uri.UnescapeDataString(absoluteUri.AbsolutePath.TrimStart('/'));
            return typeof(EmbeddedResolver).Assembly.GetManifestResourceStream(name)
                ?? throw new XmlException($"The embedded schema '{name}' does not exist.");
        }

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            if (baseUri is null || baseUri.Scheme != Scheme)
            {
                throw new XmlException($"Refused to resolve '{relativeUri}': only imports between embedded schemas are allowed.");
            }

            return new Uri(baseUri, relativeUri);
        }
    }
}
