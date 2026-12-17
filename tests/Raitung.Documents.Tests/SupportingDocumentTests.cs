using System.Text;
using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Ubl;

namespace Raitung.Documents.Tests;

public sealed class SupportingDocumentTests
{
    private const string Location = "https://files.example/delivery?a=b&c=d#page=2";
    private static readonly Attachment Delivery = new()
    {
        FileName = "../delivery.pdf",
        MimeCode = "application/pdf",
        Content = new byte[] { 0, 1, 2, 255, 254 },
    };

    [Theory]
    [InlineData("cii/simple.xml")]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Metadata_and_each_selected_attachment_match_the_model_in_document_order(string file)
    {
        var xml = WithDocuments(file);
        var expected = file.StartsWith("cii", StringComparison.Ordinal) ? CiiReader.Read(xml) : UblReader.Read(xml);
        Assert.Equal(4, expected.SupportingDocuments.Count);
        using var stream = new ShortReadStream(xml);
        var document = InvoiceReader.Open(stream);
        var items = document.SupportingDocuments;
        Assert.Same(items, document.SupportingDocuments);
        Assert.Equal(expected.SupportingDocuments.Count, items.Count);

        for (var i = 0; i < items.Count; i++)
        {
            var model = expected.SupportingDocuments[i];
            var item = items[i];
            Assert.Equal(model.Reference, item.Reference);
            Assert.Equal(model.Description, item.Description);
            Assert.Equal(model.ExternalLocation, item.ExternalLocation);
            Assert.Equal(model.Attachment is not null, item.HasAttachment);
            Assert.Equal(model.Attachment?.FileName, item.FileName);
            Assert.Equal(model.Attachment?.MimeCode, item.MimeCode);
            Assert.Equal(model.Attachment, item.ReadAttachment());
        }

        Assert.Null(items[0].ReadAttachment());
        Assert.Equal(Location, items[1].ExternalLocation);
        Assert.Null(items[1].ReadAttachment());
        Assert.Equal(items[2].FileName, items[3].FileName);
        Assert.NotEqual(items[2].ReadAttachment(), items[3].ReadAttachment());
        Assert.Equal(Delivery, items[2].ReadAttachment());
        Assert.Equal(expected, document.ReadInvoice());
        Assert.Equal(xml, document.Xml.ToArray());
    }

    [Theory]
    [InlineData("cii/simple.xml")]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Missing_BT_1_leaves_the_selected_XML_and_its_files_available(string file)
    {
        var root = XElement.Parse(Encoding.UTF8.GetString(WithDocuments(file)));
        var number = file.StartsWith("cii", StringComparison.Ordinal)
            ? root.Element(XName.Get("ExchangedDocument", CiiNamespaces.Rsm))!.Element(XName.Get("ID", CiiNamespaces.Ram))
            : root.Element(XName.Get("ID", UblNamespaces.Cbc));
        number!.Remove();
        var xml = Encoding.UTF8.GetBytes(root.ToString());
        var pdf = Fixtures.TwoInvoices(Fixtures.Read("cii/simple.xml"), xml);

        foreach (var input in new[] { xml, pdf })
        {
            var options = new InvoiceReaderOptions { MaximumInputBytes = input.Length, MaximumXmlBytes = xml.Length };
            var document = InvoiceReader.Open(input, options);
            Assert.Throws<InvoiceReadException>(document.ReadInvoice);
            Assert.Equal(4, document.SupportingDocuments.Count);
            var item = document.SupportingDocuments[2];
            Assert.Equal("Delivery", item.Reference);
            Assert.Equal(Location, item.ExternalLocation);
            Assert.Equal("../delivery.pdf", item.FileName);
            Assert.Equal(Delivery, item.ReadAttachment(Delivery.Content.Length));
            Assert.Equal(xml, document.Xml.ToArray());
            Assert.Equal(InvoiceDocumentError.LimitExceeded, Assert.Throws<InvoiceDocumentException>(
                () => InvoiceReader.Open(input, options with { MaximumXmlBytes = xml.Length - 1 })).Error);
        }
    }

    [Fact]
    public void Only_the_selected_invoice_supplies_BG_24_and_a_supporting_filename_cannot_compete()
    {
        var first = WithDocuments("cii/simple.xml");
        var selected = Ubl(Reference("note", "AQID", "factur-x.xml"));
        var document = InvoiceReader.Open(Fixtures.TwoInvoices(first, selected));
        Assert.Equal("ZUGFeRD-invoice.xml", document.AttachmentName);
        var item = Assert.Single(document.SupportingDocuments);
        Assert.Equal("factur-x.xml", item.FileName);
        Assert.Equal(new byte[] { 1, 2, 3 }, item.ReadAttachment()!.Content.ToArray());
        Assert.Empty(InvoiceReader.Open(Fixtures.TwoInvoices(first, Fixtures.Read("cii/simple.xml"))).SupportingDocuments);
    }

    [Theory]
    [InlineData("!bad")]
    [InlineData("Zg=")]
    [InlineData("Zg===")]
    [InlineData("Zg==<!--split-->AA==")]
    [InlineData("AA==<child/>")]
    public void A_damaged_file_does_not_hide_metadata_or_another_file_with_the_same_name(string invalid)
    {
        var xml = Ubl(Reference("bad", invalid) + Reference("good", "Z<!--split--><![CDATA[ g ]]>&#61; ="));
        var items = InvoiceReader.Open(xml).SupportingDocuments;
        Assert.Equal(2, items.Count);
        Assert.Equal("bad", items[0].Reference);
        Assert.Equal("good", items[1].Reference);
        Assert.Equal(items[0].FileName, items[1].FileName);
        Assert.Equal(InvoiceDocumentError.MalformedAttachment,
            Assert.Throws<InvoiceDocumentException>(() => items[0].ReadAttachment()).Error);
        Assert.Equal("f"u8.ToArray(), items[1].ReadAttachment()!.Content.ToArray());
    }

    [Theory]
    [InlineData(4095, "&#x1F4C1;")]
    [InlineData(4095, "<!--split-->&#x1F4C1;")]
    [InlineData(4092, "Zg==AA==")]
    public void Invalid_text_at_a_decode_boundary_is_an_attachment_error(int prefix, string suffix)
    {
        var item = Assert.Single(InvoiceReader.Open(Ubl(Reference("file", new string('A', prefix) + suffix))).SupportingDocuments);
        Assert.Equal(InvoiceDocumentError.MalformedAttachment,
            Assert.Throws<InvoiceDocumentException>(() => item.ReadAttachment()).Error);
    }

    [Fact]
    public void A_missing_attachment_an_empty_file_and_missing_attributes_are_distinct()
    {
        var items = InvoiceReader.Open(Ubl("""
            <a:AdditionalDocumentReference><a:Attachment/></a:AdditionalDocumentReference>
            <a:AdditionalDocumentReference><a:Attachment>
              <b:EmbeddedDocumentBinaryObject filename="empty" mimeCode=" text/plain "/>
            </a:Attachment></a:AdditionalDocumentReference>
            <a:AdditionalDocumentReference><a:Attachment>
              <b:EmbeddedDocumentBinaryObject filename="bad">YQ==</b:EmbeddedDocumentBinaryObject>
            </a:Attachment></a:AdditionalDocumentReference>
            <a:AdditionalDocumentReference><a:Attachment>
              <b:EmbeddedDocumentBinaryObject mimeCode="text/plain">YQ==</b:EmbeddedDocumentBinaryObject>
            </a:Attachment></a:AdditionalDocumentReference>
            """)).SupportingDocuments;
        Assert.Equal(4, items.Count);
        Assert.False(items[0].HasAttachment);
        Assert.Null(items[0].ReadAttachment());
        Assert.True(items[1].HasAttachment);
        Assert.Equal("text/plain", items[1].MimeCode);
        Assert.True(items[1].ReadAttachment()!.Content.IsEmpty);
        Assert.Null(items[2].MimeCode);
        Assert.Null(items[3].FileName);
        foreach (var item in items.Skip(2))
        {
            Assert.True(item.HasAttachment);
            Assert.Equal(InvoiceDocumentError.MalformedAttachment,
                Assert.Throws<InvoiceDocumentException>(() => item.ReadAttachment()).Error);
        }
    }

    [Fact]
    public void Foreign_namespaces_nested_references_and_other_document_types_do_not_count()
    {
        var xml = Ubl($"""
            <AdditionalDocumentReference xmlns="urn:other"/>
            <a:InvoiceLine>{Reference("nested", "AA==")}</a:InvoiceLine>
            <a:AdditionalDocumentReference><b:DocumentTypeCode>50</b:DocumentTypeCode></a:AdditionalDocumentReference>
            <a:AdditionalDocumentReference><b:DocumentTypeCode>130</b:DocumentTypeCode></a:AdditionalDocumentReference>
            <a:AdditionalDocumentReference>
              <b:ID>  ref  </b:ID>
              <b:DocumentDescription> first </b:DocumentDescription><b:DocumentDescription>second</b:DocumentDescription>
              <b:EmbeddedDocumentBinaryObject filename="wrong" mimeCode="text/plain">AA==</b:EmbeddedDocumentBinaryObject>
              <a:Attachment><b:URI>wrong</b:URI><a:EmbeddedDocumentBinaryObject/></a:Attachment>
            </a:AdditionalDocumentReference>
            """);
        var item = Assert.Single(InvoiceReader.Open(xml).SupportingDocuments);
        Assert.Equal("ref", item.Reference);
        Assert.Equal(" first ", item.Description);
        Assert.Null(item.ExternalLocation);
        Assert.False(item.HasAttachment);

        var cii = Encoding.UTF8.GetBytes($"""
            <r:CrossIndustryInvoice xmlns:r="{CiiNamespaces.Rsm}" xmlns:a="{CiiNamespaces.Ram}">
              <r:SupplyChainTradeTransaction>
                <a:IncludedSupplyChainTradeLineItem><a:AdditionalReferencedDocument/></a:IncludedSupplyChainTradeLineItem>
                <a:ApplicableHeaderTradeAgreement>
                  <r:AdditionalReferencedDocument/>
                  <a:AdditionalReferencedDocument><a:IssuerAssignedID> ok </a:IssuerAssignedID></a:AdditionalReferencedDocument>
                </a:ApplicableHeaderTradeAgreement>
              </r:SupplyChainTradeTransaction>
            </r:CrossIndustryInvoice>
            """);
        Assert.Equal("ok", Assert.Single(InvoiceReader.Open(cii).SupportingDocuments).Reference);
    }

    [Fact]
    public void Split_descriptions_and_references_preserve_the_model_readers_text_rules()
    {
        var segments = string.Concat(Enumerable.Repeat("<![CDATA[x]]>", 8192));
        var xml = Ubl($"""
            <a:AdditionalDocumentReference>
              <b:ID> X<!-- comment --><![CDATA[-2]]> </b:ID>
              <b:DocumentDescription>   </b:DocumentDescription>
              <b:DocumentDescription>{segments}</b:DocumentDescription>
              <a:Attachment><a:ExternalReference><b:URI>  </b:URI></a:ExternalReference></a:Attachment>
            </a:AdditionalDocumentReference>
            """);
        var item = Assert.Single(InvoiceReader.Open(xml).SupportingDocuments);
        Assert.Equal("X-2", item.Reference);
        Assert.Equal(new string('x', 8192), item.Description);
        Assert.Null(item.ExternalLocation);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3071)]
    [InlineData(3072)]
    [InlineData(3073)]
    [InlineData(16385)]
    public void Limits_count_decoded_bytes_across_chunks(int size)
    {
        var bytes = Enumerable.Repeat((byte)252, size).ToArray();
        var encoded = Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks);
        var item = Assert.Single(InvoiceReader.Open(Ubl(Reference("file", encoded))).SupportingDocuments);
        Assert.Throws<ArgumentOutOfRangeException>("maximumBytes", () => item.ReadAttachment(0));
        Assert.Equal(InvoiceDocumentError.LimitExceeded,
            Assert.Throws<InvoiceDocumentException>(() => item.ReadAttachment(size - 1)).Error);
        Assert.Equal(bytes, item.ReadAttachment(size)!.Content.ToArray());
    }

    private static byte[] WithDocuments(string file)
    {
        var cii = file.StartsWith("cii", StringComparison.Ordinal);
        var input = Fixtures.Read(file);
        var invoice = (cii ? CiiReader.Read(input) : UblReader.Read(input)) with
        {
            InvoicedObjectIdentifier = new Identifier("Meter"),
            TenderOrLotReference = "Tender",
            Project = new ProjectReference { Id = "Project" },
            SupportingDocuments =
            [
                new() { Reference = "Reference only" },
                new() { Reference = "External", ExternalLocation = Location },
                new() { Reference = "Delivery", Description = " Delivery note ", ExternalLocation = Location, Attachment = Delivery },
                new() { Reference = "Other", Attachment = Delivery with { Content = "Other"u8.ToArray() } },
            ],
        };
        return cii ? CiiWriter.ToBytes(invoice) : UblWriter.ToBytes(invoice);
    }

    private static byte[] Ubl(string body) => Encoding.UTF8.GetBytes($"""
        <Invoice xmlns="{UblNamespaces.Invoice}" xmlns:a="{UblNamespaces.Cac}" xmlns:b="{UblNamespaces.Cbc}">
          {body}
        </Invoice>
        """);

    private static string Reference(string id, string content, string name = "same.txt") => $"""
        <a:AdditionalDocumentReference><b:ID>{id}</b:ID><a:Attachment>
          <b:EmbeddedDocumentBinaryObject filename="{name}" mimeCode="text/plain">{content}</b:EmbeddedDocumentBinaryObject>
        </a:Attachment></a:AdditionalDocumentReference>
        """;
}
