using System.Buffers.Binary;
using System.Globalization;
using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Validation;
using UglyToad.PdfPig;

namespace Raitung.Pdf.Rendering.Tests;

public sealed class InvoicePdfRendererTests
{
    [Theory]
    [InlineData(InvoicePdfLanguage.German, 1)]
    [InlineData(InvoicePdfLanguage.German, 2)]
    [InlineData(InvoicePdfLanguage.English, 1)]
    [InlineData(InvoicePdfLanguage.English, 4)]
    public void Hybrid_contains_the_exact_CII_and_its_visible_fields_and_metadata(InvoicePdfLanguage language, int pages)
    {
        var invoice = (language, pages) switch
        {
            (InvoicePdfLanguage.German, 1) => RendererFixtures.GermanInvoice(),
            (InvoicePdfLanguage.German, _) => RendererFixtures.LongGermanInvoice(),
            (InvoicePdfLanguage.English, 1) => RendererFixtures.ShortEnglishCreditNote(),
            _ => RendererFixtures.EnglishCreditNote(),
        };
        var carrier = InvoicePdfRenderer.RenderCarrier(invoice, language);
        Assert.Empty(HybridPdf.Check(carrier));

        var hybrid = InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions { Language = language });
        Assert.True(hybrid.AsSpan().StartsWith(carrier));
        var embedded = HybridPdf.Extract(hybrid);
        Assert.NotNull(embedded);
        Assert.Equal("factur-x.xml", embedded.FileName);
        Assert.True(embedded.IsAssociatedFile);
        Assert.Equal(AttachmentRelationship.Alternative, embedded.Relationship);
        Assert.Equal(CiiWriter.ToBytes(invoice), embedded.Xml.ToArray());

        var validation = new InvoiceValidator().ValidatePdf(hybrid);
        Assert.True(validation.IsValid, string.Join("\n", validation.Findings.Select(f => f.Message)));
        Assert.Same(ValidationScenarios.FacturXEn16931, validation.Scenario);
        var consistency = HybridPdf.CheckConsistency(hybrid);
        Assert.Equal(PdfConsistencyStatus.Consistent, consistency.Status);
        // The short credit note has no due date or IBAN. Its amount due equals the gross total, checked once as BT-112.
        string[] terms = language == InvoicePdfLanguage.English && pages == 1
            ? ["BT-1", "BT-2", "BT-31", "BT-109", "BT-110", "BT-112"]
            : ["BT-1", "BT-2", "BT-9", "BT-31", "BT-84", "BT-109", "BT-110", "BT-112", "BT-115"];
        Assert.Equal(terms, consistency.Checks.Select(check => check.Term));
        Assert.All(consistency.Checks, check => Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome));

        using var pdf = PdfDocument.Open(hybrid);
        Assert.Equal(pages, pdf.NumberOfPages);
        Assert.True(pdf.TryGetXmpMetadata(out var metadata));
        var xmp = metadata.GetXDocument();
        XNamespace fx = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
        Assert.Equal("EN 16931", Assert.Single(xmp.Descendants(fx + "ConformanceLevel")).Value);
        Assert.Equal(embedded.FileName, Assert.Single(xmp.Descendants(fx + "DocumentFileName")).Value);
        XNamespace pdfAid = "http://www.aiim.org/pdfa/ns/id/";
        Assert.Equal("3", Assert.Single(xmp.Descendants(pdfAid + "part")).Value);
        Assert.Equal("B", Assert.Single(xmp.Descendants(pdfAid + "conformance")).Value);
    }

    [Fact]
    public void Default_is_German_with_midnight_UTC_and_an_explicit_timestamp_is_honoured()
    {
        var invoice = RendererFixtures.GermanInvoice();
        var midnight = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        var defaults = InvoicePdfRenderer.Render(invoice);
        Assert.Equal(defaults, InvoicePdfRenderer.Render(invoice, new InvoicePdfRenderOptions
        {
            Language = InvoicePdfLanguage.German, Timestamp = midnight,
        }));
        Assert.Equal(midnight, MetadataDate(defaults));

        var timestamp = midnight.AddHours(15);
        var options = new InvoicePdfRenderOptions { Timestamp = timestamp };
        var custom = InvoicePdfRenderer.Render(invoice, options);
        Assert.Equal(custom, InvoicePdfRenderer.Render(invoice, options));
        Assert.Equal(timestamp, MetadataDate(custom));
        Assert.False(defaults.AsSpan().SequenceEqual(custom));
    }

    [Fact]
    public void Unsupported_profiles_document_types_and_missing_financial_fields_name_the_source()
    {
        var invoice = RendererFixtures.GermanInvoice();
        const string profile = "  urn:example:custom  ";
        AssertError(invoice with { SpecificationIdentifier = profile }, "SpecificationIdentifier", profile);
        AssertError(invoice with { TypeCode = "384" }, "TypeCode", "384");
        AssertError(invoice with { ThirdPartyPayments = [new ThirdPartyPayment { Amount = 2m }] }, "ThirdPartyPayments");
        AssertError(invoice with { Invoicee = new ExtendedParty { Name = "Other" } }, "Invoicee");
        AssertError(invoice with { Payer = new ExtendedParty { Name = "Other" } }, "Payer");
        AssertError(invoice with { CurrencyExchange = new CurrencyExchange { SourceCurrencyCode = "EUR", TargetCurrencyCode = "USD", Rate = 1.1m } }, "CurrencyExchange");
        AssertError(invoice with { Quotation = new QuotationReference { Id = "Other" } }, "Quotation");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Quotation = new LineQuotationReference { Id = "Other" } }] }, "Lines[0].Quotation");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Quantity = null }] }, "Lines[0].Quantity");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { NetAmount = null }] }, "Lines[0].NetAmount");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { VatCategoryCode = null }] }, "Lines[0].VatCategoryCode");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Price = new PriceDetails { NetPrice = null } }] }, "Lines[0].Price.NetPrice");
        var item = invoice.Lines[0].Item;
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Item = item with { Instances = [new ItemInstance { SerialNumber = "1" }] } }] }, "Lines[0].Item.Instances");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Item = item with { Components = [new ItemComponent { Name = "Other" }] } }] }, "Lines[0].Item.Components");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Item = item with { Properties = [new("Colour", "Blue") { TypeCode = "AAA" }] } }] }, "Lines[0].Item.Properties[0].TypeCode");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { Item = item with { Properties = [new("Weight", "2 kg") { Measure = 2m }] } }] }, "Lines[0].Item.Properties[0].Measure");
        AssertError(invoice with { InvoiceIssuerReference = "Other" }, "InvoiceIssuerReference");
        AssertError(invoice with { Payee = new Payee { Name = "Other", Details = new PayeeDetails { RoleCode = "PE" } } }, "Payee.Details");
        AssertError(invoice with { Delivery = new Delivery { Name = "Other", Details = new DeliveryPartyDetails { RoleCode = "ST" } } }, "Delivery.Details");
        AssertError(invoice with { AdvancePayments = [new AdvancePayment { Amount = 2m }] }, "AdvancePayments");
        AssertError(invoice with { Lines = [invoice.Lines[0] with { UnitCode = null }] }, "Lines[0].UnitCode");
    }

    [Fact]
    public void Unsupported_characters_identify_the_specific_field_and_code_point()
    {
        var invoice = RendererFixtures.GermanInvoice();
        var line = invoice.Lines[0];
        AssertError(invoice with { Lines = [line with { Item = line.Item with { Description = "Returned 📦 carton" } }] },
            "Lines[0].Item.Description", "1F4E6");
        AssertError(invoice with { Lines = [line with { Item = line.Item with { Name = "Widget \uD800" } }] },
            "Lines[0].Item.Name", "D800");
    }

    [Fact]
    public void Missing_glyph_in_the_registered_font_identifies_the_invoice_field_and_scalar()
    {
        using var resource = typeof(InvoicePdfRenderer).Assembly.GetManifestResourceStream("Raitung.Pdf.Rendering/Lato-Regular.ttf");
        Assert.NotNull(resource);
        var font = new byte[resource.Length];
        resource.ReadExactly(font);
        // The pinned Lato Unicode cmap has one entry for the euro sign. Replacing it by glyph zero in this
        // private copy exercises MissingGlyph separately from characters outside the writer's repertoire.
        const int euroGlyphOffset = 17214;
        Assert.Equal(360, BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(euroGlyphOffset)));
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(euroGlyphOffset), 0);
        var invoice = RendererFixtures.GermanInvoice() with { PaymentTerms = "Gutschrift in €." };
        var display = InvoiceDisplayMapper.Map(invoice);
        var exception = Assert.Throws<InvoicePdfRenderException>(() => InvoiceLayout.Render(display, InvoicePdfLanguage.German, font));
        Assert.Contains("U+20AC", exception.Message, StringComparison.Ordinal);
        Assert.Contains("PaymentTerms", exception.Message, StringComparison.Ordinal);
        Assert.Equal(Blattkern.PdfTextError.MissingGlyph, Assert.IsType<Blattkern.PdfTextException>(exception.InnerException).Reason);
    }

    [Fact]
    public void Null_invoice_and_unknown_language_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => InvoicePdfRenderer.Render(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoicePdfRenderer.Render(RendererFixtures.GermanInvoice(),
            new InvoicePdfRenderOptions { Language = (InvoicePdfLanguage)(-1) }));
    }

    [Fact]
    public void Text_beyond_the_document_capacity_identifies_the_item_before_returning_a_PDF()
    {
        var source = RendererFixtures.GermanInvoice();
        var line = source.Lines[0];
        var invoice = source with { Lines = [line with { Item = line.Item with { Description = new string('A', 250_001) } }] };
        AssertError(invoice, "Lines[0].Item.Description");
    }

    [Fact]
    public void Empty_description_lines_count_towards_page_capacity_and_identify_their_field()
    {
        var source = RendererFixtures.GermanInvoice();
        var line = source.Lines[0];
        var description = "Start" + new string('\n', 20_000) + "End";
        var invoice = source with { Lines = [line with { Item = line.Item with { Description = description } }] };
        AssertError(invoice, "Lines[0].Item.Description", "256");
    }

    private static void AssertError(Invoice invoice, params string[] expected)
    {
        var exception = Assert.Throws<InvoicePdfRenderException>(() => InvoicePdfRenderer.Render(invoice));
        Assert.All(expected, part => Assert.Contains(part, exception.Message, StringComparison.Ordinal));
    }

    private static DateTimeOffset MetadataDate(byte[] hybrid)
    {
        using var pdf = PdfDocument.Open(hybrid);
        Assert.True(pdf.TryGetXmpMetadata(out var metadata));
        XNamespace xmp = "http://ns.adobe.com/xap/1.0/";
        var date = Assert.Single(metadata.GetXDocument().Descendants(xmp + "MetadataDate")).Value;
        return DateTimeOffset.Parse(date, CultureInfo.InvariantCulture);
    }
}
