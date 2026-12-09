using System.Security.Cryptography;
using Raitung.Schematron;

namespace Raitung.Validation.Internal;

/// <summary>One caller-supplied Schematron file, compiled on first use for each evaluation mode.</summary>
internal sealed class RuleFile
{
    private readonly Lazy<SchematronSchema> _saxon;
    private readonly Lazy<SchematronSchema> _specification;

    private RuleFile(byte[] content, string path, string? version, bool recoverMatchErrors)
    {
        Version = version;
        _saxon = new Lazy<SchematronSchema>(() => Load(content, path, new SchematronOptions { RecoverMatchErrors = recoverMatchErrors }));
        _specification = new Lazy<SchematronSchema>(() => Load(content, path, new SchematronOptions { SaxonCompatible = false }));
    }

    public string? Version { get; }

    /// <summary>Compiles the file at once in the default mode, so a broken file fails when it is supplied.</summary>
    public static RuleFile Load(byte[] content, string path, string pinnedSha256, string testedVersion) =>
        Create(content, path, pinnedSha256, testedVersion, peppolBilling: false);

    public static RuleFile LoadPeppol(byte[] content, string path, string pinnedSha256, string testedVersion) =>
        Create(content, path, pinnedSha256, testedVersion, peppolBilling: true);

    private static RuleFile Create(byte[] content, string path, string pinnedSha256, string testedVersion, bool peppolBilling)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(content));
        var version = digest == pinnedSha256 ? testedVersion : null;
        if (peppolBilling && version is null)
        {
            throw new InvalidDataException($"Unexpected SHA-256 for {path}. Expected {pinnedSha256}, got {digest}.");
        }

        var file = new RuleFile(content, path, version, recoverMatchErrors: peppolBilling);
        _ = file.Schema(saxonCompatible: true);
        return file;
    }

    public SchematronSchema Schema(bool saxonCompatible) => saxonCompatible ? _saxon.Value : _specification.Value;

    internal static byte[] ReadAll(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static SchematronSchema Load(byte[] content, string path, SchematronOptions options)
    {
        using var stream = new MemoryStream(content, writable: false);
        return SchematronSchema.Load(stream, SchematronResources.Empty, path, options);
    }
}
