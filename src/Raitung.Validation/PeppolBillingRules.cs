using Raitung.Validation.Internal;

namespace Raitung.Validation;

/// <summary>The caller-supplied UBL Schematron files for OpenPeppol BIS Billing release 3.0.22.</summary>
/// <remarks>Each file must match this release byte for byte. An instance can be shared across validators and threads.</remarks>
public sealed class PeppolBillingRules
{
    /// <summary>The OpenPeppol BIS Billing release these rules validate against.</summary>
    public const string TestedVersion = "3.0.22";

    private const string CenFile = "CEN-EN16931-UBL.sch";
    private const string PeppolFile = "PEPPOL-EN16931-UBL.sch";
    private const string PeppolSha256 = "f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148";

    private PeppolBillingRules(byte[]? cen, byte[]? peppol)
    {
        if (cen is null && peppol is null)
        {
            throw new ArgumentException("Supply at least one of the CEN and Peppol UBL rule files.");
        }

        Cen = cen is null ? null : RuleFile.LoadPeppol(cen, CenFile, CenRules.Ubl1316Sha256, "1.3.16");
        Peppol = peppol is null ? null : RuleFile.LoadPeppol(peppol, PeppolFile, PeppolSha256, TestedVersion);
    }

    internal RuleFile? Cen { get; }

    internal RuleFile? Peppol { get; }

    /// <summary>Loads the available layers from <c>CEN-EN16931-UBL.sch</c> and <c>PEPPOL-EN16931-UBL.sch</c> in one directory.</summary>
    /// <param name="directory">The local directory containing the unmodified OpenPeppol rule files.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="FileNotFoundException">Neither layer was found.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the pinned release.</exception>
    public static PeppolBillingRules FromDirectory(string directory)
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

        return new PeppolBillingRules(cenBytes, peppolBytes);
    }

    /// <summary>Loads rule files from the current stream positions. Both streams remain open.</summary>
    /// <param name="cen">The CEN UBL layer, or null. The preprocessed UBL file from CEN 1.3.16 has the same bytes.</param>
    /// <param name="peppol">The Peppol UBL layer, or null.</param>
    /// <returns>The rules. A missing layer prevents a valid verdict.</returns>
    /// <exception cref="ArgumentException">Both streams are null.</exception>
    /// <exception cref="InvalidDataException">A supplied file differs from the pinned release.</exception>
    public static PeppolBillingRules FromSchematron(Stream? cen, Stream? peppol) =>
        new(cen is null ? null : RuleFile.ReadAll(cen), peppol is null ? null : RuleFile.ReadAll(peppol));
}
