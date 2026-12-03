using System.Net;
using System.Xml;

namespace Rechnungswerk.Cii;

/// <summary>
/// Resolves schema imports to the XSD files embedded in this assembly. Any other URI is refused, so compiling a schema
/// never touches the network or the file system.
/// </summary>
internal sealed class EmbeddedSchemaResolver : XmlResolver
{
    public const string Scheme = "embedded";

    public static Uri ToUri(string resourceName) => new($"{Scheme}:///{resourceName}");

    public override ICredentials Credentials
    {
        set { }
    }

    public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
    {
        ArgumentNullException.ThrowIfNull(absoluteUri);
        if (absoluteUri.Scheme != Scheme)
        {
            throw new XmlException($"Refused to load '{absoluteUri}': only embedded schemas are resolved.");
        }

        if (ofObjectToReturn is not null && ofObjectToReturn != typeof(Stream) && ofObjectToReturn != typeof(object))
        {
            throw new XmlException($"Cannot return {ofObjectToReturn} for '{absoluteUri}'.");
        }

        var name = Uri.UnescapeDataString(absoluteUri.AbsolutePath.TrimStart('/'));
        return typeof(EmbeddedSchemaResolver).Assembly.GetManifestResourceStream(name)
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
