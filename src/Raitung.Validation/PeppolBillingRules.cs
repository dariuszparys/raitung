using Raitung.Validation.Internal;

namespace Raitung.Validation;

/// <summary>The OpenPeppol BIS Billing release used to verify the CEN and Peppol UBL rule files.</summary>
public enum PeppolBillingRelease
{
    /// <summary>BIS Billing 3.0.22 with the CEN 1.3.16 UBL layer.</summary>
    V3022,

    /// <summary>BIS Billing 3.1.0 with OpenPeppol's CEN 1.3.17 UBL layer.</summary>
    V310,
}

/// <summary>The caller-supplied UBL Schematron files for an OpenPeppol BIS Billing release.</summary>
/// <remarks>Each file must match the selected release byte for byte. An instance can be shared across validators and threads.</remarks>
public sealed class PeppolBillingRules
{
    /// <summary>The OpenPeppol BIS Billing release used by the overloads without a release argument.</summary>
    public const string TestedVersion = "3.0.22";

    private const string CenFile = "CEN-EN16931-UBL.sch";
    private const string PeppolFile = "PEPPOL-EN16931-UBL.sch";

    private PeppolBillingRules(byte[]? cen, byte[]? peppol, PeppolBillingRelease release)
    {
        if (cen is null && peppol is null)
        {
            throw new ArgumentException("Supply at least one of the CEN and Peppol UBL rule files.");
        }

        var (cenVersion, cenSha256, peppolVersion, peppolSha256) = release switch
        {
            PeppolBillingRelease.V3022 => (
                "1.3.16", CenRules.Ubl1316Sha256,
                TestedVersion, "f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148"),
            PeppolBillingRelease.V310 => (
                "1.3.17", "a292cf3f33688432e37aa66da1d03aaacb4eaecbdd8ad6040f30e6310d4634d5",
                "3.1.0", "6436303f7a2c1a4bf5eddd5c89fb0c60e2d563cd725f2ab12b2fd5ad98680ad6"),
            _ => throw new ArgumentOutOfRangeException(nameof(release), release, "Unsupported Peppol BIS Billing release."),
        };
        Cen = cen is null ? null : RuleFile.LoadPeppol(cen, CenFile, cenSha256, cenVersion);
        Peppol = peppol is null ? null : RuleFile.LoadPeppol(peppol, PeppolFile, peppolSha256, peppolVersion);
    }

    internal RuleFile? Cen { get; }

    internal RuleFile? Peppol { get; }

    /// <summary>Loads the available layers of release 3.0.22 from a directory.</summary>
    /// <param name="directory">The local directory containing the unmodified OpenPeppol rule files.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="FileNotFoundException">Neither layer was found.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the pinned release.</exception>
    public static PeppolBillingRules FromDirectory(string directory) => FromDirectory(directory, PeppolBillingRelease.V3022);

    /// <summary>Loads the selected release's <c>CEN-EN16931-UBL.sch</c> and <c>PEPPOL-EN16931-UBL.sch</c> from one directory.</summary>
    /// <param name="directory">The local directory containing the unmodified OpenPeppol rule files.</param>
    /// <param name="release">The release both layers must belong to.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="FileNotFoundException">Neither layer was found.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the selected release.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is an unknown release.</exception>
    public static PeppolBillingRules FromDirectory(string directory, PeppolBillingRelease release)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var cen = Path.Combine(directory, CenFile);
        var peppol = Path.Combine(directory, PeppolFile);
        var cenBytes = File.Exists(cen) ? File.ReadAllBytes(cen) : null;
        var peppolBytes = File.Exists(peppol) ? File.ReadAllBytes(peppol) : null;
        if (cenBytes is null && peppolBytes is null)
        {
            throw new FileNotFoundException($"Expected {CenFile} or {PeppolFile} in '{directory}'.");
        }

        return new PeppolBillingRules(cenBytes, peppolBytes, release);
    }

    /// <summary>Loads the rule files of release 3.0.22 from the current stream positions. Both streams remain open.</summary>
    /// <param name="cen">The CEN UBL layer, or null. The preprocessed UBL file from CEN 1.3.16 has the same bytes.</param>
    /// <param name="peppol">The Peppol UBL layer, or null.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="ArgumentException">Both streams are null.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the pinned release.</exception>
    public static PeppolBillingRules FromSchematron(Stream? cen, Stream? peppol) => FromSchematron(cen, peppol, PeppolBillingRelease.V3022);

    /// <summary>Loads the selected release's rule files from the current stream positions. Both streams remain open.</summary>
    /// <param name="cen">The CEN UBL layer, or null.</param>
    /// <param name="peppol">The Peppol UBL layer, or null.</param>
    /// <param name="release">The release both layers must belong to.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="ArgumentException">Both streams are null.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the selected release.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is an unknown release.</exception>
    public static PeppolBillingRules FromSchematron(Stream? cen, Stream? peppol, PeppolBillingRelease release) =>
        new(cen is null ? null : RuleFile.ReadAll(cen), peppol is null ? null : RuleFile.ReadAll(peppol), release);
}
