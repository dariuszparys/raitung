using Raitung.CodeLists;

namespace Raitung.Pdf.Internal;

/// <summary>Compares the labels of a hybrid PDF (XMP, attachment name, association) with the invoice XML.</summary>
internal static class MetadataCheck
{
    private const string AssociatedFile = "/AF";
    private const string ZugferdFileName = "zugferd-invoice.xml";

    /// <param name="selection">The selected invoice.</param>
    /// <param name="file">The file specification that supplied it.</param>
    /// <param name="declared">The invoice properties of the XMP, or <see langword="null"/> without readable XMP.</param>
    internal static PdfMetadataReport Run(InvoiceExtractionResult selection, InvoiceAttachment? file, DeclaredMetadata? declared)
    {
        if (selection.Invoice is not { } invoice || file is null)
        {
            return new PdfMetadataReport
            {
                Status = PdfMetadataStatus.NotCheckable,
                CompetingFileNames = selection.CompetingFileNames,
                Notices = [selection.CompetingFileNames.Count == 0
                    ? "The PDF has no invoice attachment."
                    : "XMP does not identify a unique invoice attachment."],
            };
        }

        var identifier = ReadIdentifier(invoice);
        var profile = InvoiceProfiles.Find(identifier);
        var levels = Present(declared?.ConformanceLevel).DistinctBy(Compact).ToList();
        var level = levels is [var single] ? single : null;
        var isFacturX = declared is { HasFacturX: true }
            || (declared is not { HasZugferd: true } && !file.Names.Contains(ZugferdFileName, StringComparer.OrdinalIgnoreCase));
        var basis = profile ?? Basis(identifier, level, file);
        ValueList<PdfMetadataCheck> checks =
        [
            Level(Present(declared?.ConformanceLevel), profile, identifier),
            Xmp(PdfMetadataField.DocumentFileName, declared?.DocumentFileName, invoice.FileName,
                value => file.Names.Contains(value, StringComparer.OrdinalIgnoreCase),
                "The XMP metadata names another file than the invoice attachment."),
            Xmp(PdfMetadataField.DocumentType, declared?.DocumentType, "INVOICE", value => value == "INVOICE",
                "The XMP metadata does not describe the attachment as an invoice."),
            Version(declared, isFacturX, profile, basis),
            Name(invoice, file, declared, basis, isFacturX),
            invoice.IsAssociatedFile
                ? Matched(PdfMetadataField.AssociatedFile, AssociatedFile, AssociatedFile)
                : Finding(PdfMetadataField.AssociatedFile, PdfMetadataOutcome.Missing, IssueSeverity.Warning, AssociatedFile, null,
                    "The document catalog does not list the attachment as an associated file, as PDF/A-3 requires."),
            Relationship(file, basis, isFacturX),
        ];

        var tier = checks.Where(x => x.Severity == IssueSeverity.Warning).ToList();
        return new PdfMetadataReport
        {
            Status = tier.Any(x => x.Outcome == PdfMetadataOutcome.Mismatch) ? PdfMetadataStatus.Contradictory
                : tier.Any(x => x.Outcome != PdfMetadataOutcome.Match) ? PdfMetadataStatus.Incomplete
                : PdfMetadataStatus.Consistent,
            AttachmentName = invoice.FileName,
            SpecificationIdentifier = identifier,
            Checks = checks,
            Notices = IsXRechnung(identifier)
                ? ["The PDF carries an XRechnung but is not one itself. The specification accepts only the XML file on its own."]
                : [],
        };
    }

    private static string? ReadIdentifier(EmbeddedInvoice invoice)
    {
        try
        {
            return InvoiceXml.SpecificationIdentifier(invoice.Xml.ToArray()) is { Length: > 0 } identifier ? identifier : null;
        }
        catch (ArgumentException)
        {
            // ZUGFeRD 1.0, UBL or damaged XML. Validation reports what is wrong with it.
            return null;
        }
    }

    private static bool IsXRechnung(string? identifier) => identifier?.Contains(":xrechnung", StringComparison.Ordinal) == true;

    /// <summary>
    /// The profile whose file name and relationship an unknown BT-24 is compared with. ZUGFeRD 2.1 labelled an XRechnung as
    /// EN 16931 in a <c>factur-x.xml</c>. Without an XRechnung identifier only the declared level is left to go by.
    /// </summary>
    private static InvoiceProfile? Basis(string? identifier, string? level, InvoiceAttachment file)
    {
        if (!IsXRechnung(identifier))
        {
            return InvoiceProfiles.All.FirstOrDefault(x => SameLevel(x.FacturXConformanceLevel, level));
        }

        var inFacturXFile = file.Names.Contains(InvoiceProfiles.En16931.FacturXFileName, StringComparer.OrdinalIgnoreCase);
        return inFacturXFile && (level is null || SameLevel(InvoiceProfiles.En16931.FacturXConformanceLevel, level))
            ? InvoiceProfiles.En16931
            : InvoiceProfiles.XRechnung;
    }

    private static PdfMetadataCheck Level(List<string> values, InvoiceProfile? profile, string? identifier)
    {
        const PdfMetadataField field = PdfMetadataField.ConformanceLevel;
        var expected = profile?.FacturXConformanceLevel;
        if (values.Count == 0)
        {
            return Absent(field, expected);
        }

        if (values.DistinctBy(Compact).Count() > 1)
        {
            return Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, Join(values), SeveralValues);
        }

        if (expected is not null)
        {
            return values is [var value] && value == expected ? Matched(field, expected, value)
                : SameLevel(expected, values[0]) ? Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Information, expected, Join(values),
                    "The XMP metadata names the right profile but spells it differently.")
                : Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, Join(values),
                    $"The XMP metadata names another profile than the invoice XML, whose specification identifier (BT-24) denotes {profile!.Name}.");
        }

        // How an older XRechnung, the extension or a CVD is labelled is not settled, but it is none of the other profiles.
        return IsXRechnung(identifier) && !SameLevel(InvoiceProfiles.XRechnung.FacturXConformanceLevel, values[0])
            && !SameLevel(InvoiceProfiles.En16931.FacturXConformanceLevel, values[0])
            ? Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, InvoiceProfiles.XRechnung.FacturXConformanceLevel, Join(values),
                "The XMP metadata names another profile than the invoice XML, which is an XRechnung.")
            : Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Warning, null, Join(values),
                "The invoice XML has no specification identifier (BT-24) of a known profile, so the level cannot be compared.");
    }

    private static PdfMetadataCheck Version(DeclaredMetadata? declared, bool isFacturX, InvoiceProfile? profile, InvoiceProfile? basis)
    {
        // Only the Factur-X block has a documented value, and an older XRechnung has the version of its own release.
        const PdfMetadataField field = PdfMetadataField.Version;
        var known = basis == InvoiceProfiles.XRechnung ? profile : basis;
        if (!isFacturX || known is null)
        {
            return Present(declared?.Version) is { Count: > 0 } values
                ? Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Information, null, Join(values),
                    "The expected version is not known for this kind of invoice.")
                : Absent(field, null) with { Severity = IssueSeverity.Information };
        }

        return Xmp(field, declared?.Version, known.FacturXVersion, value => value == known.FacturXVersion,
            "The XMP metadata states another version than expected. This does not affect the invoice XML.") with { Severity = IssueSeverity.Information };
    }

    private static PdfMetadataCheck Name(
        EmbeddedInvoice invoice, InvoiceAttachment file, DeclaredMetadata? declared, InvoiceProfile? basis, bool isFacturX)
    {
        const PdfMetadataField field = PdfMetadataField.AttachmentName;
        var expected = isFacturX ? basis?.FacturXFileName : declared is { HasZugferd: true } ? ZugferdFileName : null;
        if (expected is null)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Warning, null, invoice.FileName,
                "The PDF does not say which profile and standard it follows, so the file name cannot be compared.");
        }

        return file.Names.FirstOrDefault(name => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase)) is { } match
            ? Matched(field, expected, match)
            : Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, invoice.FileName,
                "The attachment does not have the file name that its profile uses.");
    }

    private static PdfMetadataCheck Relationship(InvoiceAttachment file, InvoiceProfile? basis, bool isFacturX)
    {
        const PdfMetadataField field = PdfMetadataField.Relationship;
        var expected = basis?.FacturXRelationship;
        if (file.RelationshipName is not { } actual)
        {
            return Finding(field, PdfMetadataOutcome.Missing, IssueSeverity.Warning, expected, null,
                "The attachment does not state its relationship to the PDF (/AFRelationship).");
        }

        if (file.Relationship is not { } relationship)
        {
            return Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, actual,
                "The attachment states a relationship that PDF does not define.");
        }

        if (actual == expected)
        {
            return Matched(field, expected, actual);
        }

        if (expected is null || !isFacturX)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Information, expected, actual,
                "The expected relationship is not known for this kind of invoice.");
        }

        if (relationship == AttachmentRelationship.Unspecified)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Warning, expected, actual,
                "The attachment leaves its relationship to the PDF open.");
        }

        // MINIMUM and BASIC WL accept only data. The other profiles have more than one accepted relationship.
        if (expected == nameof(AttachmentRelationship.Alternative)
            && relationship is AttachmentRelationship.Source or AttachmentRelationship.Data)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Information, expected, actual,
                basis == InvoiceProfiles.XRechnung
                    ? "Official examples for XRechnung 3.0 use Alternative, and older ones also Source or Data."
                    : "Germany requires Alternative for this profile. France also allows Source and Data.");
        }

        return Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, actual,
            "The relationship does not fit the profile of the invoice.");
    }

    private const string SeveralValues = "The XMP metadata states several different values.";

    private static PdfMetadataCheck Xmp(PdfMetadataField field, IReadOnlyList<string>? values, string expected, Func<string, bool> matches, string message) =>
        Present(values) is not { Count: > 0 } present ? Absent(field, expected)
        : present.Count > 1 ? Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, Join(present), SeveralValues)
        : matches(present[0]) ? Matched(field, expected, present[0])
        : Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, present[0], message);

    private static PdfMetadataCheck Absent(PdfMetadataField field, string? expected) =>
        Finding(field, PdfMetadataOutcome.Missing, IssueSeverity.Warning, expected, null, "The PDF has no readable XMP metadata with this value.");

    private static PdfMetadataCheck Matched(PdfMetadataField field, string expected, string actual) =>
        new() { Field = field, Outcome = PdfMetadataOutcome.Match, Severity = IssueSeverity.Warning, Expected = expected, Actual = actual };

    private static PdfMetadataCheck Finding(
        PdfMetadataField field, PdfMetadataOutcome outcome, IssueSeverity severity, string? expected, string? actual, string message) =>
        new() { Field = field, Outcome = outcome, Severity = severity, Expected = expected, Actual = actual, Message = message };

    /// <summary>The values without empty ones, which say no more than a missing property.</summary>
    private static List<string> Present(IReadOnlyList<string>? values) => values?.Where(value => value.Length > 0).ToList() ?? [];

    private static string Join(IReadOnlyList<string> values) => string.Join(", ", values);

    private static bool SameLevel(string expected, string? actual) =>
        actual is not null && Compact(expected) == Compact(actual);

    private static string Compact(string level) => string.Concat(level.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
}
