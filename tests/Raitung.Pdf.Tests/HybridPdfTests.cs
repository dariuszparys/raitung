using System.Text;
using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf.Tests.Carriers;
using Raitung.Tests;
using Raitung.XRechnung;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace Raitung.Pdf.Tests;

public sealed class HybridPdfTests
{
    private static readonly DateTimeOffset s_timestamp = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly HybridPdfOptions s_options = new() { Timestamp = s_timestamp };

    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_pdfaid = "http://www.aiim.org/pdfa/ns/id/";
    private static readonly XNamespace s_fx = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";

    [Theory]
    [MemberData(nameof(CarrierFactory.AcceptedNames), MemberType = typeof(CarrierFactory))]
    public void Embedded_invoice_is_extracted_unchanged(string name)
    {
        var carrier = CarrierFactory.Get(name).Create();
        var invoice = TestInvoices.Full();

        var result = HybridPdf.CreateWithReport(carrier, invoice, s_options);
        Assert.Empty(result.AppliedRepairs);
        var extracted = HybridPdf.Extract(result.Pdf);

        Assert.NotNull(extracted);
        Assert.Equal("factur-x.xml", extracted.FileName);
        Assert.Equal(AttachmentRelationship.Alternative, extracted.Relationship);
        Assert.True(extracted.IsAssociatedFile);
        Assert.Equal(CiiWriter.ToBytes(invoice), extracted.Xml.ToArray());
        Assert.Equal(invoice, extracted.ReadInvoice());
    }

    [Theory]
    [MemberData(nameof(CarrierFactory.AcceptedNames), MemberType = typeof(CarrierFactory))]
    public void Carrier_bytes_stay_unchanged_in_front_of_the_update(string name)
    {
        var carrier = CarrierFactory.Get(name).Create();

        var hybrid = HybridPdf.Create(carrier, TestInvoices.Simple(), s_options);

        Assert.True(hybrid.Length > carrier.Length);
        Assert.True(hybrid.AsSpan(0, carrier.Length).SequenceEqual(carrier));
    }

    [Theory]
    [MemberData(nameof(CarrierFactory.AcceptedNames), MemberType = typeof(CarrierFactory))]
    public void A_hybrid_invoice_is_rejected_as_carrier_of_another_invoice(string name)
    {
        var hybrid = HybridPdf.Create(CarrierFactory.Get(name).Create(), TestInvoices.Simple(), s_options);

        Assert.Equal(PdfProblemKind.AlreadyHybridInvoice, Assert.Single(HybridPdf.Check(hybrid)).Kind);
    }

    [Theory]
    [MemberData(nameof(CarrierFactory.AcceptedNames), MemberType = typeof(CarrierFactory))]
    public void Same_input_gives_byte_identical_output(string name)
    {
        var carrier = CarrierFactory.Get(name).Create();
        var xml = CiiWriter.ToBytes(TestInvoices.MultiRate());

        var first = HybridPdf.Create(carrier, xml, s_options);
        var second = HybridPdf.Create(carrier.ToArray(), xml.ToArray(), s_options with { });

        Assert.Equal(first, second);
    }

    [Fact]
    public void Raised_parser_limit_applies_only_to_the_requested_carrier()
    {
        var carrier = CarrierFactory.ManyGrayOperators();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var options = s_options with { MaximumParsedValues = 2_000_000 };

        var refusal = Assert.Single(HybridPdf.Check(carrier));
        Assert.Equal(PdfProblemKind.Unreadable, refusal.Kind);
        Assert.Contains("total parsed value and operator limit", refusal.Message, StringComparison.Ordinal);

        Assert.Empty(HybridPdf.Check(carrier, options));
        var hybrid = HybridPdf.Create(carrier, xml, options);
        Assert.True(hybrid.AsSpan(0, carrier.Length).SequenceEqual(carrier));
        Assert.Equal(xml, HybridPdf.Extract(hybrid)!.Xml.ToArray());
        Assert.Equal(hybrid, HybridPdf.Create(carrier, xml, options));

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.Create(carrier, xml));
        Assert.Equal(refusal, Assert.Single(error.Problems));
        Assert.True(error.IsLimitExceeded);
        Assert.Equal(Blattkern.PdfErrorCode.LimitExceeded, Assert.IsType<Blattkern.PdfException>(error.InnerException).Code);
    }

    [Fact]
    public void Only_an_exceeded_limit_is_reported_as_one()
    {
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());

        var damaged = Assert.Throws<HybridPdfException>(() => HybridPdf.Create("not a PDF"u8.ToArray(), xml));

        Assert.False(damaged.IsLimitExceeded);
        Assert.Equal(Blattkern.PdfErrorCode.MalformedPdf, Assert.IsType<Blattkern.PdfException>(damaged.InnerException).Code);
    }

    [Theory]
    [InlineData(" \n")]
    [InlineData("\t\n")]
    [InlineData(" \r")]
    public void Padded_headers_block_archival_creation_but_preserve_invoice_reading(string ending)
    {
        var original = CarrierFactory.Classic(ending);
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var options = s_options with { Repairs = PdfRepairs.Actions | PdfRepairs.Interpolate | PdfRepairs.AnnotationFlags };
        var problem = Assert.Single(HybridPdf.Check(original, options));
        Assert.Equal(PdfProblemKind.UnsupportedHeader, problem.Kind);
        var refusal = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(original, xml, options));
        Assert.Equal(problem, Assert.Single(refusal.Problems));

        using var carrier = new MemoryStream(original);
        using var invoice = new MemoryStream(xml);
        using var output = new MemoryStream();
        Assert.Throws<HybridPdfException>(() => HybridPdf.Create(carrier, invoice, output, options));
        Assert.Equal(0, output.Length);

        // Keep the offset of every object fixed when emulating a hybrid written by another producer.
        var control = CarrierFactory.Classic();
        Assert.Equal(control.Length, original.Length);
        Assert.Equal(control[10..], original[10..]);
        var hybrid = HybridPdf.Create(control, xml, s_options);
        original.CopyTo(hybrid, 0);
        Assert.Equal(xml, HybridPdf.Extract(hybrid)!.Xml.ToArray());
        Assert.Equal(xml, HybridPdf.ExtractWithXmp(hybrid).Invoice!.Xml.ToArray());
    }

    [Fact]
    public void Object_delimiters_prevent_archiving_but_do_not_hide_an_existing_invoice()
    {
        var carrier = CarrierFactory.Classic();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var hybrid = HybridPdf.Create(carrier, xml, s_options);
        var existing = Assert.Single(HybridPdf.Check(hybrid));
        Assert.Equal(PdfProblemKind.AlreadyHybridInvoice, existing.Kind);

        // Use the correct xref offset but put endobj on the same line as the preceding value.
        var beforeEnd = carrier.AsSpan().IndexOf("null\nendobj"u8);
        Assert.True(beforeEnd >= 0);
        carrier[beforeEnd + 4] = (byte)' ';
        var refusal = Assert.Single(HybridPdf.Check(carrier));
        Assert.Equal(PdfProblemKind.Unreadable, refusal.Kind);
        Assert.Contains("6.1.9", refusal.Message, StringComparison.Ordinal);
        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(carrier, xml, s_options));
        Assert.Equal(refusal, Assert.Single(error.Problems));

        carrier.CopyTo(hybrid, 0);
        Assert.Equal(existing, Assert.Single(HybridPdf.Check(hybrid)));
        Assert.Equal(xml, HybridPdf.Extract(hybrid)!.Xml.ToArray());
        var duplicate = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateWithReport(hybrid, xml, s_options));
        Assert.Equal(existing, Assert.Single(duplicate.Problems));
    }

    [Fact]
    public void Writer_enforces_the_requested_limit_even_without_preflight()
    {
        var carrier = CarrierFactory.Simple();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var options = s_options with { MaximumParsedValues = 1 };

        var error = Assert.Throws<HybridPdfException>(() => HybridPdf.CreateCore(carrier, xml, options, checkCarrier: false));

        var problem = Assert.Single(error.Problems);
        Assert.Equal(PdfProblemKind.Unreadable, problem.Kind);
        Assert.Contains("total parsed value and operator limit", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Parser_limit_must_be_positive(int limit)
    {
        var carrier = CarrierFactory.Simple();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var options = new HybridPdfOptions { MaximumParsedValues = limit };

        Assert.Throws<ArgumentOutOfRangeException>(nameof(options.MaximumParsedValues), () => HybridPdf.Check(carrier, options));
        Assert.Throws<ArgumentOutOfRangeException>(nameof(options.MaximumParsedValues), () => HybridPdf.Create(carrier, xml, options));
    }

    [Fact]
    public void Timestamp_and_invoice_change_the_output_and_its_file_identifier()
    {
        var carrier = CarrierFactory.Simple();

        var original = HybridPdf.Create(carrier, TestInvoices.Simple(), s_options);
        var later = HybridPdf.Create(carrier, TestInvoices.Simple(), s_options with { Timestamp = s_timestamp.AddSeconds(1) });
        var otherInvoice = HybridPdf.Create(carrier, TestInvoices.MultiRate(), s_options);

        Assert.NotEqual(original, later);
        Assert.NotEqual(original, otherInvoice);
        var second = Identifier(original)!.Value.Second;
        Assert.NotEqual(second, Identifier(later)!.Value.Second);
        Assert.NotEqual(second, Identifier(otherInvoice)!.Value.Second);
    }

    [Fact]
    public void File_identifier_keeps_the_carriers_first_half()
    {
        var withIdentifier = CarrierFactory.Get("object-streams").Create();
        var withoutIdentifier = CarrierFactory.Simple();

        var (carrierFirst, carrierSecond) = Identifier(withIdentifier)!.Value;
        var (first, second) = Identifier(HybridPdf.Create(withIdentifier, TestInvoices.Simple(), s_options))!.Value;
        Assert.Equal(carrierFirst, first);
        Assert.NotEqual(carrierSecond, second);

        // A carrier without /ID gets one whose halves are equal, as for a new document.
        Assert.Null(Identifier(withoutIdentifier));
        var (newFirst, newSecond) = Identifier(HybridPdf.Create(withoutIdentifier, TestInvoices.Simple(), s_options))!.Value;
        Assert.Equal(newFirst, newSecond);
    }

    [Fact]
    public void Metadata_identifies_pdf_a_3b_and_the_factur_x_attachment()
    {
        var hybrid = HybridPdf.Create(CarrierFactory.Simple(), TestInvoices.Simple(), s_options);

        var xmp = Metadata(hybrid);

        Assert.Equal("3", Property(xmp, s_pdfaid + "part"));
        Assert.Equal("B", Property(xmp, s_pdfaid + "conformance"));
        Assert.Equal("INVOICE", Property(xmp, s_fx + "DocumentType"));
        Assert.Equal("factur-x.xml", Property(xmp, s_fx + "DocumentFileName"));
        Assert.Equal("1.0", Property(xmp, s_fx + "Version"));
        Assert.Equal("EN 16931", Property(xmp, s_fx + "ConformanceLevel"));
        Assert.Equal("2026-12-03T12:00:00+00:00", Property(xmp, XNamespace.Get("http://ns.adobe.com/xap/1.0/") + "MetadataDate"));
    }

    [Theory]
    [InlineData("existing-xmp")]
    [InlineData("indirect-names")]
    public void Existing_metadata_is_merged(string name)
    {
        var hybrid = HybridPdf.Create(CarrierFactory.Get(name).Create(), TestInvoices.Simple(), s_options);

        var xmp = Metadata(hybrid);
        var text = xmp.ToString();

        // The carrier's own properties stay, including the custom one and its extension schema.
        Assert.Contains("Rechnung RE-2026-1000", text, StringComparison.Ordinal);
        Assert.Contains("https://example.org/ns/archive/", text, StringComparison.Ordinal);
        // The PDF/A identification is replaced, the stale ZUGFeRD block is gone, the Factur-X block is added once.
        Assert.Equal("3", Property(xmp, s_pdfaid + "part"));
        Assert.Single(xmp.Descendants().Attributes().Concat<XObject>(xmp.Descendants()), x => Name(x) == s_pdfaid + "part");
        Assert.DoesNotContain("urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#", text, StringComparison.Ordinal);
        Assert.DoesNotContain("urn:zugferd:pdfa:CrossIndustryDocument:invoice:2p0#", text, StringComparison.Ordinal);
        Assert.Equal("factur-x.xml", Property(xmp, s_fx + "DocumentFileName"));
    }

    [Fact]
    public void Embedding_preserves_generated_report_metadata_and_source_xml()
    {
        var carrier = CarrierFactory.BlattkernReport();
        Assert.Null(HybridPdf.Extract(carrier));
        Assert.Null(HybridPdf.ExtractWithXmp(carrier).Invoice);

        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        var hybrid = HybridPdf.Create(carrier, xml, s_options);
        var invoice = HybridPdf.ExtractWithXmp(hybrid).Invoice;
        Assert.NotNull(invoice);
        Assert.Equal("factur-x.xml", invoice.FileName);
        Assert.Equal(xml, invoice.Xml.ToArray());

        var xmp = Metadata(hybrid);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        Assert.Equal("Hours & costs", Property(xmp, dc + "title"));
        Assert.Equal("Muster GmbH", Property(xmp, dc + "creator"));
        Assert.Equal("2026-12-01T09:30:00+01:00", Property(xmp, XNamespace.Get("http://ns.adobe.com/xap/1.0/") + "CreateDate"));
        Assert.Equal("3", Property(xmp, s_pdfaid + "part"));
        Assert.Equal(invoice.FileName, Property(xmp, s_fx + "DocumentFileName"));

        var token = TestContext.Current.CancellationToken;
        using var document = Blattkern.PdfDocument.Open(hybrid, token);
        var source = Assert.Single(document.ListAttachments(token), file => file.DisplayName == "activity.xml");
        Assert.Equal("Data", source.Relationship);
        Assert.Equal(Blattkern.PdfAttachmentSources.EmbeddedFiles | Blattkern.PdfAttachmentSources.CatalogAf, source.Sources);
        Assert.Equal("<activity hours=\"12\"/>"u8.ToArray(), document.ReadAttachment(source.Handle, token).ToArray());
    }

    [Fact]
    public void Profiles_choose_file_name_relationship_and_conformance_level()
    {
        var carrier = CarrierFactory.Simple();
        var simple = TestInvoices.Simple();

        var xrechnung = HybridPdf.Create(carrier, simple with { SpecificationIdentifier = InvoiceProfiles.XRechnung.SpecificationIdentifier }, s_options);
        var minimum = HybridPdf.Create(carrier, simple with { SpecificationIdentifier = InvoiceProfiles.Minimum.SpecificationIdentifier }, s_options);
        var basicWl = HybridPdf.Create(carrier, simple with { SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier }, s_options);
        var extended = HybridPdf.Create(carrier, simple with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier }, s_options);

        AssertAttachment(xrechnung, "xrechnung.xml", AttachmentRelationship.Alternative, "XRECHNUNG", "3.0");
        AssertAttachment(minimum, "factur-x.xml", AttachmentRelationship.Data, "MINIMUM");
        AssertAttachment(basicWl, "factur-x.xml", AttachmentRelationship.Data, "BASIC WL");
        AssertAttachment(extended, "factur-x.xml", AttachmentRelationship.Alternative, "EXTENDED");
    }

    [Fact]
    public void Options_override_profile_file_name_and_relationship()
    {
        var options = s_options with
        {
            Profile = InvoiceProfiles.Basic,
            FileName = "zugferd-invoice.xml",
            Relationship = AttachmentRelationship.Source,
        };

        var invoice = TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown" };
        var hybrid = HybridPdf.Create(CarrierFactory.Simple(), invoice, options);

        AssertAttachment(hybrid, "zugferd-invoice.xml", AttachmentRelationship.Source, "BASIC");
    }

    public static TheoryData<string, string> ContradictingProfiles()
    {
        var data = new TheoryData<string, string>();
        foreach (var declared in InvoiceProfiles.All)
        {
            foreach (var selected in InvoiceProfiles.All.Where(p => p != declared))
            {
                data.Add(declared.Name, selected.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ContradictingProfiles))]
    public void A_profile_that_contradicts_a_known_identifier_is_refused(string declared, string selected)
    {
        var profile = InvoiceProfiles.All.Single(p => p.Name == selected);
        var identifier = InvoiceProfiles.All.Single(p => p.Name == declared).SpecificationIdentifier;
        var xml = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = identifier });
        using var output = new MemoryStream();

        var exception = Assert.Throws<ArgumentException>(() => HybridPdf.Create(
            new MemoryStream(CarrierFactory.Simple()), new MemoryStream(xml), output, s_options with { Profile = profile }));

        Assert.Equal("options", exception.ParamName);
        Assert.Contains($"'{selected}'", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"'{declared}'", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void A_profile_that_matches_the_identifier_can_be_selected_and_adjusted()
    {
        var carrier = CarrierFactory.Simple();
        foreach (var profile in InvoiceProfiles.All)
        {
            foreach (var identifier in profile.AlternativeIdentifiers.Prepend(profile.SpecificationIdentifier))
            {
                var invoice = TestInvoices.Simple() with { SpecificationIdentifier = identifier };
                Assert.Equal(HybridPdf.Create(carrier, invoice, s_options), HybridPdf.Create(carrier, invoice, s_options with { Profile = profile }));
            }
        }

        var adjusted = InvoiceProfiles.XRechnung with { FacturXFileName = "factur-x.xml" };
        var hybrid = HybridPdf.Create(carrier, TestInvoices.Simple() with { SpecificationIdentifier = adjusted.SpecificationIdentifier },
            s_options with { Profile = adjusted });
        AssertAttachment(hybrid, "factur-x.xml", AttachmentRelationship.Alternative, "XRECHNUNG", "3.0");
    }

    [Fact]
    public void An_XRechnung_extension_or_cvd_invoice_needs_a_selected_profile()
    {
        var carrier = CarrierFactory.Simple();
        foreach (var identifier in new[] { XRechnungInvoice.ExtensionSpecificationIdentifier, XRechnungInvoice.CvdSpecificationIdentifier })
        {
            var invoice = TestInvoices.Simple() with { SpecificationIdentifier = identifier };
            Assert.Throws<ArgumentException>(() => HybridPdf.Create(carrier, invoice, s_options));
            AssertAttachment(HybridPdf.Create(carrier, invoice, s_options with { Profile = InvoiceProfiles.XRechnung }),
                "xrechnung.xml", AttachmentRelationship.Alternative, "XRECHNUNG", "3.0");
        }
    }

    [Fact]
    public void Stream_overloads_give_the_same_result()
    {
        var carrier = CarrierFactory.Simple();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        using var output = new MemoryStream();

        HybridPdf.Create(new MemoryStream(carrier), new MemoryStream(xml), output, s_options);

        Assert.Equal(HybridPdf.Create(carrier, xml, s_options), output.ToArray());
        output.Position = 0;
        Assert.Equal(xml, HybridPdf.Extract(output)!.Xml.ToArray());
    }

    [Fact]
    public void Xml_that_is_not_a_cii_invoice_is_rejected()
    {
        var carrier = CarrierFactory.Simple();

        Assert.Throws<ArgumentException>(() => HybridPdf.Create(carrier, "not xml"u8.ToArray(), s_options));
        Assert.Throws<ArgumentException>(() => HybridPdf.Create(carrier, "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>"u8.ToArray(), s_options));
        var unknown = CiiWriter.ToBytes(TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:unknown" });
        Assert.Throws<ArgumentException>(() => HybridPdf.Create(carrier, unknown, s_options));
        Assert.NotEmpty(HybridPdf.Create(carrier, unknown, s_options with { Profile = InvoiceProfiles.En16931 }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Invalid_xml_is_rejected_before_writing_with_or_without_a_profile(bool overrideProfile)
    {
        var options = overrideProfile ? s_options with { Profile = InvoiceProfiles.En16931 } : s_options;
        var carrier = CarrierFactory.Simple();
        var xml = CiiWriter.ToBytes(TestInvoices.Simple());
        foreach (var invalid in new[] { xml[..^5], "<other/>"u8.ToArray() })
        {
            using var output = new MemoryStream();
            Assert.Throws<ArgumentException>(() => HybridPdf.Create(new MemoryStream(carrier), new MemoryStream(invalid), output, options));
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void A_pdf_without_invoice_has_nothing_to_extract()
    {
        Assert.Null(HybridPdf.Extract(CarrierFactory.Simple()));
        Assert.Null(HybridPdf.Extract(CarrierFactory.ExistingAttachment()));
    }

    private static void AssertAttachment(byte[] hybrid, string fileName, AttachmentRelationship relationship, string conformanceLevel, string version = "1.0")
    {
        var extracted = HybridPdf.Extract(hybrid);
        Assert.NotNull(extracted);
        Assert.Equal(fileName, extracted.FileName);
        Assert.Equal(relationship, extracted.Relationship);
        var xmp = Metadata(hybrid);
        Assert.Equal(fileName, Property(xmp, s_fx + "DocumentFileName"));
        Assert.Equal(conformanceLevel, Property(xmp, s_fx + "ConformanceLevel"));
        Assert.Equal(version, Property(xmp, s_fx + "Version"));
    }

    private static XDocument Metadata(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        Assert.True(document.TryGetXmpMetadata(out var metadata));
        return metadata.GetXDocument();
    }

    /// <summary>A simple XMP property, in element or attribute form.</summary>
    private static string? Property(XDocument xmp, XName name) =>
        xmp.Descendants(s_rdf + "Description").Elements(name).Select(x => x.Value)
            .Concat(xmp.Descendants(s_rdf + "Description").Attributes(name).Select(x => x.Value))
            .SingleOrDefault();

    private static XName? Name(XObject node) => node switch
    {
        XElement element => element.Name,
        XAttribute attribute => attribute.Name,
        _ => null,
    };

    private static (string First, string Second)? Identifier(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        var identifier = document.Structure.Trailer.Identifier;
        if (identifier.Count == 0)
        {
            return null;
        }

        Assert.Equal(2, identifier.Count);
        return (Hex(identifier[0]), Hex(identifier[1]));
    }

    private static string Hex(IToken token) => token switch
    {
        HexToken hex => Convert.ToHexString([.. hex.Bytes]),
        StringToken text => Convert.ToHexString(Encoding.Latin1.GetBytes(text.Data)),
        _ => token.ToString() ?? string.Empty,
    };
}
