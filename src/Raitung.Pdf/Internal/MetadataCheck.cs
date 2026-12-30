using Raitung.CodeLists;

namespace Raitung.Pdf.Internal;

/// <summary>Compares the labels of a hybrid PDF (XMP, attachment name, association) with the invoice XML.</summary>
internal static class MetadataCheck
{
    private const string AssociatedFile = "/AF";

    /// <param name="selection">The selected invoice.</param>
    /// <param name="aliases">Every name of the selected attachment.</param>
    /// <param name="declared">The invoice properties of the XMP, or <see langword="null"/> without readable XMP.</param>
    internal static PdfMetadataReport Run(InvoiceExtractionResult selection, IReadOnlyCollection<string> aliases, DeclaredMetadata? declared)
    {
        if (selection.Invoice is not { } invoice)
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
        var level = Single(declared?.ConformanceLevel);

        // Without a known BT-24 the declared level still tells which file name and relationship belong together.
        var basis = profile ?? InvoiceProfiles.All.FirstOrDefault(x => SameLevel(x.FacturXConformanceLevel, level));
        var isFacturX = declared is null || declared.IsFacturX;
        ValueList<PdfMetadataCheck> checks =
        [
            Level(declared, profile),
            Xmp(PdfMetadataField.DocumentFileName, declared?.DocumentFileName, invoice.FileName,
                value => aliases.Contains(value, StringComparer.OrdinalIgnoreCase),
                "The XMP metadata names another file than the invoice attachment."),
            Xmp(PdfMetadataField.DocumentType, declared?.DocumentType, "INVOICE", value => value == "INVOICE",
                "The XMP metadata does not describe the attachment as an invoice."),
            Version(declared, profile, basis),
            Name(invoice, basis, isFacturX),
            invoice.IsAssociatedFile
                ? Matched(PdfMetadataField.AssociatedFile, AssociatedFile, AssociatedFile)
                : Finding(PdfMetadataField.AssociatedFile, PdfMetadataOutcome.Missing, IssueSeverity.Warning, AssociatedFile, null,
                    "The document catalog does not list the attachment as an associated file, as PDF/A-3 requires."),
            Relationship(invoice, basis, isFacturX),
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
            Notices = basis == InvoiceProfiles.XRechnung || IsXRechnung(identifier)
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

    private static PdfMetadataCheck Level(DeclaredMetadata? declared, InvoiceProfile? profile)
    {
        const PdfMetadataField field = PdfMetadataField.ConformanceLevel;
        if (profile is null)
        {
            return declared?.ConformanceLevel is not { Count: > 0 } values
                ? Absent(field, null)
                : Finding(field, values.Count > 1 ? PdfMetadataOutcome.Mismatch : PdfMetadataOutcome.NotAssessed, IssueSeverity.Warning,
                    null, Join(values), values.Count > 1
                        ? SeveralValues
                        : "The invoice XML has no specification identifier (BT-24) of a known profile, so the level cannot be compared.");
        }

        var expected = profile.FacturXConformanceLevel;
        var check = Xmp(field, declared?.ConformanceLevel, expected, value => value == expected,
            $"The XMP metadata names another profile than the invoice XML, whose specification identifier (BT-24) denotes {profile.Name}.");
        return check.Outcome == PdfMetadataOutcome.Mismatch && SameLevel(expected, Single(declared?.ConformanceLevel))
            ? check with { Severity = IssueSeverity.Information, Message = "The XMP metadata names the right profile but spells it differently." }
            : check;
    }

    private static PdfMetadataCheck Version(DeclaredMetadata? declared, InvoiceProfile? profile, InvoiceProfile? basis)
    {
        // Only the Factur-X block has a documented value, and an older XRechnung has the version of its own release.
        const PdfMetadataField field = PdfMetadataField.Version;
        var known = basis == InvoiceProfiles.XRechnung ? profile : basis;
        if (declared is { IsFacturX: false } || known is null)
        {
            return declared?.Version is { Count: > 0 } values
                ? Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Information, null, Join(values),
                    "The expected version is not known for this kind of invoice.")
                : Absent(field, null) with { Severity = IssueSeverity.Information };
        }

        return Xmp(field, declared?.Version, known.FacturXVersion, value => value == known.FacturXVersion,
            "The XMP metadata states another version than expected. This does not affect the invoice XML.") with { Severity = IssueSeverity.Information };
    }

    private static PdfMetadataCheck Name(EmbeddedInvoice invoice, InvoiceProfile? basis, bool isFacturX)
    {
        const PdfMetadataField field = PdfMetadataField.AttachmentName;
        var expected = isFacturX ? basis?.FacturXFileName : "zugferd-invoice.xml";
        if (expected is null)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Warning, null, invoice.FileName,
                "The profile is not known, so the file name cannot be compared.");
        }

        return string.Equals(invoice.FileName.Trim(), expected, StringComparison.OrdinalIgnoreCase)
            ? Matched(field, expected, invoice.FileName)
            : Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, invoice.FileName,
                "The attachment does not have the file name that its profile uses.");
    }

    private static PdfMetadataCheck Relationship(EmbeddedInvoice invoice, InvoiceProfile? basis, bool isFacturX)
    {
        const PdfMetadataField field = PdfMetadataField.Relationship;
        var expected = basis?.FacturXRelationship;
        if (invoice.Relationship is not { } relationship)
        {
            return Finding(field, PdfMetadataOutcome.Missing, IssueSeverity.Warning, expected, null,
                "The attachment has no known relationship to the PDF (/AFRelationship).");
        }

        var actual = relationship.ToString();
        if (actual == expected)
        {
            return Matched(field, expected, actual);
        }

        if (expected is null || !isFacturX)
        {
            return Finding(field, PdfMetadataOutcome.NotAssessed, IssueSeverity.Information, expected, actual,
                "The expected relationship is not known for this kind of invoice.");
        }

        // MINIMUM and BASIC WL are always data. The other profiles have more than one accepted relationship.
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
        values is not { Count: > 0 } ? Absent(field, expected)
        : values.Count > 1 ? Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, Join(values), SeveralValues)
        : matches(values[0]) ? Matched(field, expected, values[0])
        : Finding(field, PdfMetadataOutcome.Mismatch, IssueSeverity.Warning, expected, values[0], message);

    private static PdfMetadataCheck Absent(PdfMetadataField field, string? expected) =>
        Finding(field, PdfMetadataOutcome.Missing, IssueSeverity.Warning, expected, null, "The PDF has no readable XMP metadata with this value.");

    private static PdfMetadataCheck Matched(PdfMetadataField field, string expected, string actual) =>
        new() { Field = field, Outcome = PdfMetadataOutcome.Match, Severity = IssueSeverity.Warning, Expected = expected, Actual = actual };

    private static PdfMetadataCheck Finding(
        PdfMetadataField field, PdfMetadataOutcome outcome, IssueSeverity severity, string? expected, string? actual, string message) =>
        new() { Field = field, Outcome = outcome, Severity = severity, Expected = expected, Actual = actual, Message = message };

    private static string? Single(IReadOnlyList<string>? values) => values is { Count: 1 } ? values[0] : null;

    private static string Join(IReadOnlyList<string> values) => string.Join(", ", values);

    private static bool SameLevel(string expected, string? actual) =>
        actual is not null && string.Equals(Compact(expected), Compact(actual), StringComparison.OrdinalIgnoreCase);

    private static string Compact(string level) => string.Concat(level.Where(char.IsAsciiLetterOrDigit));
}
