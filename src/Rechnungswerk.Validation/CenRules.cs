using System.IO.Compression;
using System.Security.Cryptography;
using Rechnungswerk.Schematron;

namespace Rechnungswerk.Validation;

/// <summary>
/// The CEN EN 16931 validation rules for CII and UBL, which the XRechnung and EN 16931 scenarios need. They are
/// licensed under EUPL-1.2 and therefore not part of this package: download the release
/// <see cref="TestedVersion"/> from https://github.com/ConnectingEurope/eInvoicing-EN16931/releases
/// (<c>en16931-cii-1.3.16.zip</c>, <c>en16931-ubl-1.3.16.zip</c>) and pass it in.
/// </summary>
/// <remarks>
/// The preprocessed Schematron of each syntax (<c>schematron/preprocessed/EN16931-CII-validation-preprocessed.sch</c>)
/// is loaded and compiled once; an instance is immutable and can be shared across threads and validators. Rules other
/// than the tested release are accepted; their <see cref="CiiVersion"/> or <see cref="UblVersion"/> is then
/// <see langword="null"/> and every report notes it.
/// </remarks>
public sealed class CenRules
{
    /// <summary>The release the package was tested with and whose verdicts match the KoSIT validator.</summary>
    public const string TestedVersion = "1.3.16";

    private const string CiiFile = "EN16931-CII-validation-preprocessed.sch";
    private const string UblFile = "EN16931-UBL-validation-preprocessed.sch";

    // SHA-256 of the preprocessed Schematron files of release 1.3.16.
    private const string CiiSha256 = "54e0dc6d06cd7f17d268bb9696ff56f58d386ee28961c9bbef0a56718c400c89";
    private const string UblSha256 = "268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3";

    private CenRules(CenRuleFile? cii, CenRuleFile? ubl)
    {
        if (cii is null && ubl is null)
        {
            throw new ArgumentException("Neither CII nor UBL rules were given.");
        }

        Cii = cii;
        Ubl = ubl;
    }

    /// <summary>The release of the CII rules (<see cref="TestedVersion"/>), or <see langword="null"/> when absent or another release.</summary>
    public string? CiiVersion => Cii?.Version;

    /// <summary>The release of the UBL rules (<see cref="TestedVersion"/>), or <see langword="null"/> when absent or another release.</summary>
    public string? UblVersion => Ubl?.Version;

    /// <summary>Whether CII rules were given.</summary>
    public bool HasCii => Cii is not null;

    /// <summary>Whether UBL rules were given.</summary>
    public bool HasUbl => Ubl is not null;

    internal CenRuleFile? Cii { get; }

    internal CenRuleFile? Ubl { get; }

    /// <summary>
    /// Loads the rules from unpacked release archives: <c>&lt;directory&gt;/cii/schematron/preprocessed/</c> and
    /// <c>&lt;directory&gt;/ubl/schematron/preprocessed/</c> (the layout <c>eng/fetch-cen-rules.sh</c> creates), or a
    /// single unpacked archive with <c>&lt;directory&gt;/schematron/preprocessed/</c>.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <returns>The rules for every syntax found.</returns>
    /// <exception cref="FileNotFoundException">No preprocessed CEN Schematron file was found.</exception>
    /// <exception cref="SchematronLoadException">A rule file cannot be compiled.</exception>
    public static CenRules FromDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var cii = Find(directory, "cii", CiiFile);
        var ubl = Find(directory, "ubl", UblFile);
        if (cii is null && ubl is null)
        {
            throw new FileNotFoundException(
                $"No CEN EN 16931 rules in \"{directory}\": expected cii/schematron/preprocessed/{CiiFile} or ubl/schematron/preprocessed/{UblFile}.");
        }

        return new CenRules(
            cii is null ? null : CenRuleFile.Load(File.ReadAllBytes(cii), CiiFile, CiiSha256),
            ubl is null ? null : CenRuleFile.Load(File.ReadAllBytes(ubl), UblFile, UblSha256));
    }

    /// <summary>Loads the rules from the release archives as downloaded (<c>en16931-cii-1.3.16.zip</c>, <c>en16931-ubl-1.3.16.zip</c>).</summary>
    /// <param name="ciiArchive">The CII archive, or <see langword="null"/>.</param>
    /// <param name="ublArchive">The UBL archive, or <see langword="null"/>.</param>
    /// <returns>The rules.</returns>
    /// <exception cref="InvalidDataException">An archive does not contain the preprocessed Schematron file.</exception>
    /// <exception cref="SchematronLoadException">A rule file cannot be compiled.</exception>
    public static CenRules FromArchives(Stream? ciiArchive, Stream? ublArchive) => new(
        ciiArchive is null ? null : CenRuleFile.Load(FromArchive(ciiArchive, CiiFile), CiiFile, CiiSha256),
        ublArchive is null ? null : CenRuleFile.Load(FromArchive(ublArchive, UblFile), UblFile, UblSha256));

    /// <summary>Loads the rules from the preprocessed Schematron files themselves (single files without includes).</summary>
    /// <param name="cii">The CII file (<c>EN16931-CII-validation-preprocessed.sch</c>), or <see langword="null"/>.</param>
    /// <param name="ubl">The UBL file (<c>EN16931-UBL-validation-preprocessed.sch</c>), or <see langword="null"/>.</param>
    /// <returns>The rules.</returns>
    /// <exception cref="SchematronLoadException">A rule file cannot be compiled.</exception>
    public static CenRules FromSchematron(Stream? cii, Stream? ubl) => new(
        cii is null ? null : CenRuleFile.Load(ReadAll(cii), CiiFile, CiiSha256),
        ubl is null ? null : CenRuleFile.Load(ReadAll(ubl), UblFile, UblSha256));

    private static string? Find(string directory, string syntax, string file)
    {
        foreach (var candidate in new[]
                 {
                     Path.Combine(directory, syntax, "schematron", "preprocessed", file),
                     Path.Combine(directory, "schematron", "preprocessed", file),
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static byte[] FromArchive(Stream archive, string file)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').EndsWith("schematron/preprocessed/" + file, StringComparison.Ordinal))
            ?? throw new InvalidDataException($"The archive does not contain schematron/preprocessed/{file}.");
        using var stream = entry.Open();
        return ReadAll(stream);
    }

    private static byte[] ReadAll(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

/// <summary>One preprocessed CEN Schematron file, compiled on first use for each evaluation mode.</summary>
internal sealed class CenRuleFile
{
    private readonly Lazy<SchematronSchema> _saxon;
    private readonly Lazy<SchematronSchema> _specification;

    private CenRuleFile(byte[] content, string path, string? version)
    {
        Version = version;
        _saxon = new Lazy<SchematronSchema>(() => Load(content, path, saxonCompatible: true));
        _specification = new Lazy<SchematronSchema>(() => Load(content, path, saxonCompatible: false));
    }

    public string? Version { get; }

    /// <summary>Compiles the file at once in the default mode, so a broken file fails when it is supplied.</summary>
    public static CenRuleFile Load(byte[] content, string path, string pinnedSha256)
    {
        var version = Convert.ToHexStringLower(SHA256.HashData(content)) == pinnedSha256 ? CenRules.TestedVersion : null;
        var file = new CenRuleFile(content, path, version);
        _ = file.Schema(saxonCompatible: true);
        return file;
    }

    public SchematronSchema Schema(bool saxonCompatible) => saxonCompatible ? _saxon.Value : _specification.Value;

    private static SchematronSchema Load(byte[] content, string path, bool saxonCompatible)
    {
        using var stream = new MemoryStream(content, writable: false);
        return SchematronSchema.Load(stream, SchematronResources.Empty, path, new SchematronOptions { SaxonCompatible = saxonCompatible });
    }
}
