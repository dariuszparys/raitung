using System.Text;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Documents.Tests;

public sealed class ConversionTests
{
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;

    [Theory]
    [InlineData(true, "380", InvoiceXmlSyntax.UblInvoice)]
    [InlineData(true, "381", InvoiceXmlSyntax.UblCreditNote)]
    [InlineData(false, "380", InvoiceXmlSyntax.Cii)]
    [InlineData(false, "381", InvoiceXmlSyntax.Cii)]
    public void Clean_conversions_retain_the_original_and_match_direct_calls(bool fromCii, string type, InvoiceXmlSyntax target)
    {
        var invoice = Simple(type);
        var original = fromCii ? CiiWriter.ToBytes(invoice) : UblWriter.ToBytes(invoice);
        byte[] source = [.. Encoding.UTF8.GetPreamble(), .. original, .. "\r\n<!-- original -->"u8];
        var expected = fromCii ? UblWriter.ToBytes(invoice) : CiiWriter.ToBytes(invoice);
        var report = Both(source);

        Assert.Equal(ConversionStatus.NoChangesWithinScope, report.Status);
        Assert.False(report.HasChanges);
        Assert.Null(report.Failure);
        Assert.Equal(target, report.TargetSyntax);
        Assert.Equal(InvoiceReader.Open(original).Syntax, report.Source.Syntax);
        Assert.Equal(invoice.SpecificationIdentifier, report.Source.SpecificationIdentifier);
        Assert.Equal(invoice.SpecificationIdentifier, report.TargetSpecificationIdentifier);
        Assert.Equal(fromCii ? null : FacturXRelease.V1092, report.TargetRelease);
        Assert.Equal(invoice, report.Import!.Invoice);
        Assert.Empty(report.Import.Findings);
        Assert.Equal(fromCii ? UblWriter.Preview(invoice) : CiiWriter.Preview(invoice), report.Export);
        Assert.Empty(report.PrecisionFindings);
        Assert.Empty(report.Differences);
        Assert.Empty(report.Groups);
        Assert.Equal(expected, report.TargetXml.ToArray());
        Assert.Equal(invoice, report.ReadBack);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void A_project_name_changes_on_export_even_when_both_documents_are_valid(string type)
    {
        var model = Simple(type) with { Project = new ProjectReference { Id = "P1", Name = "North" } };
        var xml = CiiWriter.ToBytes(model);
        var report = Both(xml);
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.True(report.HasChanges);
        var group = Assert.Single(report.Groups);
        Assert.Equal(new InvoiceField("Project.Name"), group.Field);
        Assert.Empty(group.Imports);
        Assert.Equal(ExportEffect.Normalized, Assert.Single(group.Predictions).Effect);
        Assert.Equal(InvoiceDifferenceKind.Changed, Assert.Single(group.Observations).Kind);
        Assert.Equal(ProjectReference.DefaultName, report.ReadBack!.Project!.Name);
        Assert.Equal("North", report.Import!.Invoice.Project!.Name);
        Assert.DoesNotContain("North", group.ToString(), StringComparison.Ordinal);
        AssertValid(report);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void The_UBL_date_zone_is_already_missing_before_a_valid_CII_export(string type)
    {
        var source = Parse(UblWriter.ToBytes(Simple(type)));
        source.Element(s_cbc + "IssueDate")!.Value += "+01:00";
        var report = Both(Bytes(source));
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        var group = Assert.Single(report.Groups);
        Assert.Equal(new InvoiceField("IssueDate", "BT-2"), group.Field);
        var finding = Assert.Single(group.Imports);
        Assert.Equal(ImportEffect.Changed, finding.Effect);
        Assert.EndsWith("/IssueDate[1]", finding.SourcePath, StringComparison.Ordinal);
        Assert.Empty(group.Predictions);
        Assert.Empty(group.Observations);
        Assert.Empty(report.Differences);
        AssertValid(report);
    }

    [Fact]
    public void A_hybrid_keeps_both_source_only_delivery_locations_and_the_explicit_profile_change()
    {
        var simple = Simple();
        var model = InvoiceCalculator.Calculate(simple with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Lines = [simple.Lines[0], simple.Lines[0] with { Id = "2" }],
        });
        var root = Parse(CiiWriter.ToBytes(model));
        var index = 0;
        foreach (var delivery in root.Descendants(s_ram + "SpecifiedLineTradeDelivery"))
        {
            delivery.Add(new XElement(s_ram + "ShipToTradeParty", new XElement(s_ram + "ID", ++index)));
        }

        var xml = Bytes(root);
        var pdf = Fixtures.TwoInvoices(Fixtures.Read("ubl/credit-note.xml"), xml);
        var input = pdf.ToArray();
        var document = InvoiceReader.Open(input);
        var destination = InvoiceProfiles.En16931.SpecificationIdentifier;
        var report = document.AssessConversion(destination);
        Assert.Same(document, report.Source);
        Assert.Equal(InvoiceContainer.Pdf, report.Source.Container);
        Assert.Equal("ZUGFeRD-invoice.xml", report.Source.AttachmentName);
        Assert.Equal(xml, report.Source.Xml.ToArray());
        Assert.Equal(pdf, input);
        Assert.Equal(model.SpecificationIdentifier, report.Source.SpecificationIdentifier);
        Assert.Equal(destination, report.TargetSpecificationIdentifier);
        Assert.Equal(destination, report.ReadBack!.SpecificationIdentifier);
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.Equal(3, report.Groups.Count);
        for (var i = 0; i < 2; i++)
        {
            var group = report.Groups[i];
            Assert.Equal(new InvoiceField(FormattableString.Invariant($"Lines[{i}]"), "BG-25"), group.Field);
            var omission = Assert.Single(group.Imports);
            Assert.Equal(ImportEffect.Omitted, omission.Effect);
            Assert.Contains(FormattableString.Invariant($"IncludedSupplyChainTradeLineItem[{i + 1}]"), omission.SourcePath, StringComparison.Ordinal);
        }

        var change = Assert.Single(report.Differences);
        Assert.Equal(new InvoiceField("SpecificationIdentifier", "BT-24"), change.Before);
        Assert.Equal(change, Assert.Single(report.Groups[2].Observations));
        AssertValid(report);
    }

    [Fact]
    public void A_single_relocated_contact_and_account_keep_both_sides_of_each_observation()
    {
        var simple = Simple();
        var payment = simple.PaymentInstructions!;
        var account = payment.CreditTransfers[0];
        var candidate = simple with
        {
            Seller = simple.Seller with { Contact = new Contact { DepartmentName = "Office" } },
            PaymentInstructions = payment with { CreditTransfers = [account with { ProprietaryId = account.Iban, Iban = null }] },
        };
        var xml = Parse(CiiWriter.ToBytes(candidate));
        xml.Descendants(s_ram + "DepartmentName").Single().Value = " Office ";
        xml.Descendants(s_ram + "ProprietaryID").Single().Value = " " + account.Iban + " ";
        var report = Both(Bytes(xml));
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.Equal(2, report.Groups.Count);
        foreach (var group in report.Groups)
        {
            var prediction = Assert.Single(group.Predictions);
            Assert.Equal(ExportEffect.Normalized, prediction.Effect);
            Assert.Equal(group.Field, prediction.Field);
            Assert.Equal(2, group.Observations.Count);
            Assert.Contains(group.Observations, o => o.Kind == InvoiceDifferenceKind.Removed && o.Before == group.Field);
            Assert.Contains(group.Observations, o => o.Kind == InvoiceDifferenceKind.Added && o.After == prediction.TargetField);
        }

        var contact = Assert.Single(report.Groups, g => g.Field?.Path == "Seller.Contact.DepartmentName");
        Assert.Empty(contact.Imports);
        Assert.Equal(" Office ", report.Import!.Invoice.Seller.Contact!.DepartmentName);
        var transfer = Assert.Single(report.Groups, g => g.Field?.Term == "BT-84");
        Assert.Equal(ImportEffect.Changed, Assert.Single(transfer.Imports).Effect);
        Assert.DoesNotContain("Office", report.Groups.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(account.Iban!, report.Groups.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Repeated_line_losses_keep_their_stage_and_index(bool fromCii)
    {
        var simple = Simple();
        var line = simple.Lines[0] with { Price = new PriceDetails { NetPrice = 100m, GrossPrice = 100m, PriceDiscount = 0m } };
        var candidate = simple with { Lines = [line, line with { Id = "2" }] };
        var ubl = Parse(UblWriter.ToBytes(candidate));
        XNamespace cac = UblNamespaces.Cac;
        foreach (var discount in ubl.Descendants(cac + "Price").Elements(cac + "AllowanceCharge").Elements(XName.Get("Amount", UblNamespaces.Cbc)))
        {
            // The zero alone is a placeholder in UBL and no loss. Its currency is.
            discount.SetAttributeValue("currencyID", "USD");
        }

        var report = Both(fromCii ? CiiWriter.ToBytes(candidate) : Bytes(ubl));
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.Equal(2, report.Groups.Count);
        for (var i = 0; i < 2; i++)
        {
            var group = report.Groups[i];
            Assert.Equal(new InvoiceField(FormattableString.Invariant($"Lines[{i}].Price.PriceDiscount"), "BT-147"), group.Field);
            if (fromCii)
            {
                Assert.Empty(group.Imports);
                Assert.Equal(ExportEffect.Omitted, Assert.Single(group.Predictions).Effect);
                Assert.Equal(InvoiceDifferenceKind.Removed, Assert.Single(group.Observations).Kind);
            }
            else
            {
                Assert.Equal(ImportEffect.Changed, Assert.Single(group.Imports).Effect);
                Assert.Empty(group.Predictions);
                Assert.Empty(group.Observations);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ambiguous_lines_remain_unpaired_even_when_both_sides_have_the_same_indexes(bool fromCii)
    {
        var simple = Simple();
        var line = simple.Lines[0];
        var model = InvoiceCalculator.Calculate(simple with { Lines = [line, line] });
        var report = Both(fromCii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
        Assert.Equal(ConversionStatus.Incomplete, report.Status);
        Assert.False(report.HasChanges);
        Assert.Null(report.Failure);
        Assert.Equal(4, report.Groups.Count);
        Assert.Equal(2, report.Groups.Count(g => g.TargetOnly));
        Assert.All(report.Groups, group =>
        {
            var observation = Assert.Single(group.Observations);
            Assert.Equal(InvoiceDifferenceKind.Ambiguous, observation.Kind);
            Assert.Equal(group.TargetOnly, observation.Before is null);
        });
    }

    [Fact]
    public void Unassessed_content_does_not_hide_a_known_import_loss()
    {
        var xml = Parse(UblWriter.ToBytes(Simple()));
        xml.AddFirst(new XElement(XName.Get("Unmapped", "urn:example:custom"), "private"));
        var onlyUnknown = Both(Bytes(xml));
        Assert.Equal(ConversionStatus.Incomplete, onlyUnknown.Status);
        Assert.False(onlyUnknown.HasChanges);
        Assert.Empty(onlyUnknown.Differences);
        xml.Element(s_cbc + "IssueDate")!.Value += "Z";
        var mixed = Both(Bytes(xml));
        Assert.Equal(ConversionStatus.Incomplete, mixed.Status);
        Assert.True(mixed.HasChanges);
        Assert.Equal(2, mixed.Groups.Count);
        Assert.Equal(ImportEffect.UnsupportedExtension, Assert.Single(mixed.Groups[0].Imports).Effect);
        Assert.Equal(ImportEffect.Changed, Assert.Single(mixed.Groups[1].Imports).Effect);
        Assert.Empty(mixed.Differences);
    }

    [Theory]
    [InlineData(true, "380")]
    [InlineData(true, "381")]
    [InlineData(false, "380")]
    [InlineData(false, "381")]
    public void Unchanged_precision_is_a_separate_issue_even_on_invalid_XML(bool fromCii, string type)
    {
        var sample = Simple(type);
        var model = InvoiceCalculator.Calculate(sample with { Totals = sample.Totals with { PrepaidAmount = 10.000m } });
        var report = Both(fromCii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
        Assert.Equal(ConversionStatus.NoChangesWithinScope, report.Status);
        Assert.Empty(report.Groups);
        var precision = Assert.Single(report.PrecisionFindings);
        Assert.Equal(new InvoiceField("Totals.PrepaidAmount", "BT-113"), precision.Field);
        Assert.Equal(3, precision.EmittedDecimalPlaces);
        Assert.Equal(fromCii, precision.RuleIds.Contains("UBL-DT-01"));
        var validator = Validator();
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(report.Source.Xml.ToArray()).Status);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(report.TargetXml.ToArray()).Status);
    }

    [Fact]
    public void A_blocked_writer_retains_the_import_and_predictions_in_both_directions()
    {
        var simple = Simple();
        var sub = new SubInvoiceLine
        {
            Id = "1.1", NetAmount = 1m, Item = simple.Lines[0].Item, VatCategoryCode = "S", VatRate = 19m,
        };
        var extension = XRechnungInvoice.PrepareExtension(simple with { Lines = [simple.Lines[0] with { SubLines = [sub] }] });
        var discount = simple with { Lines = [simple.Lines[0] with { Price = new PriceDetails { NetPrice = 99m, PriceDiscount = 1m } }] };
        foreach (var xml in new[]
        {
            UblWriter.ToBytes(extension), UblWriter.ToBytes(discount), Fixtures.Read("factur-x-1.10/extended-price-variations.xml"),
        })
        {
            var report = Both(xml);
            Assert.Equal(ConversionStatus.Blocked, report.Status);
            Assert.Equal(ConversionFailure.Write, report.Failure);
            Assert.True(report.Export!.HasWriteBlocker);
            Assert.NotNull(report.Import);
            Assert.True(report.TargetXml.IsEmpty);
            Assert.Null(report.ReadBack);
            Assert.Empty(report.Differences);
            Assert.Contains(report.Groups, g => g.Predictions.Any(f => f.Effect == ExportEffect.RejectedByWriter));
        }
    }

    [Fact]
    public void Several_preceding_invoices_block_an_XRechnung_CII_and_survive_in_a_target_with_room_for_them()
    {
        var simple = XRechnungInvoice.Prepare(Simple());
        PrecedingInvoiceReference[] references =
        [
            new() { Number = "RE-1", IssueDate = simple.IssueDate },
            new() { Number = "RE-2", IssueDate = simple.IssueDate },
        ];
        var source = UblWriter.ToBytes(simple with { PrecedingInvoices = [.. references] });

        var blocked = Both(source);
        Assert.Equal(ConversionStatus.Blocked, blocked.Status);
        Assert.Equal(ConversionFailure.Write, blocked.Failure);
        Assert.True(blocked.Export!.HasWriteBlocker);
        Assert.True(blocked.TargetXml.IsEmpty);
        Assert.Equal(references, blocked.Import!.Invoice.PrecedingInvoices);
        var group = Assert.Single(blocked.Groups, g => g.Field?.Term == "BG-3");
        Assert.Equal("PrecedingInvoices[1]", group.Field!.Path);
        Assert.Equal(ExportEffect.RejectedByWriter, Assert.Single(group.Predictions).Effect);

        var target = InvoiceReader.Open(source).AssessConversion(InvoiceProfiles.En16931.SpecificationIdentifier);
        Assert.Null(target.Failure);
        Assert.False(target.Export!.HasWriteBlocker);
        Assert.Equal(references, target.ReadBack!.PrecedingInvoices);
        Assert.True(CiiSchemaValidator.Validate(target.TargetXml.ToArray(), FacturXRelease.V1092).IsValid);

        foreach (var count in new[] { 0, 1 })
        {
            var written = Both(UblWriter.ToBytes(simple with { PrecedingInvoices = [.. references.Take(count)] }));
            Assert.Null(written.Failure);
            Assert.Equal(references.Take(count), written.ReadBack!.PrecedingInvoices);
            Assert.True(CiiSchemaValidator.Validate(written.TargetXml.ToArray(), FacturXRelease.V1092).IsValid);
        }
    }

    [Fact]
    public void A_failed_source_read_blocks_writing_and_keeps_the_original()
    {
        var document = Parse(UblWriter.ToBytes(Simple()));
        document.Element(s_cbc + "ID")!.Remove();
        var xml = Bytes(document);
        var report = Both(xml);
        Assert.Equal(ConversionStatus.Blocked, report.Status);
        Assert.Equal(ConversionFailure.SourceRead, report.Failure);
        Assert.Equal(InvoiceXmlSyntax.Cii, report.TargetSyntax);
        Assert.Null(report.Import);
        Assert.Null(report.Export);
        Assert.True(report.TargetXml.IsEmpty);
        Assert.Throws<InvoiceReadException>(() => report.Source.ReadInvoice());
        Assert.Equal(xml, report.Source.Xml.ToArray());
    }

    [Fact]
    public void A_target_read_failure_keeps_the_written_XML_without_claiming_a_completed_comparison()
    {
        var xml = Parse(CiiWriter.ToBytes(Simple()));
        xml.Element(XName.Get("ExchangedDocument", CiiNamespaces.Rsm))!.Element(s_ram + "ID")!.Value = " ";
        var report = Both(Bytes(xml));
        Assert.Equal(ConversionStatus.Incomplete, report.Status);
        Assert.Equal(ConversionFailure.TargetRead, report.Failure);
        Assert.False(report.Export!.HasWriteBlocker);
        Assert.False(report.TargetXml.IsEmpty);
        Assert.Throws<InvoiceReadException>(() => UblReader.Read(report.TargetXml.ToArray()));
        Assert.Null(report.ReadBack);
        Assert.Empty(report.Differences);
    }

    [Fact]
    public void Cii_honors_the_selected_release_and_keeps_unsupported_fields_visible()
    {
        var original = UblWriter.ToBytes(Simple());
        var document = InvoiceReader.Open(original);
        var minimum = InvoiceProfiles.Minimum.SpecificationIdentifier;
        var report = document.AssessConversion(minimum, FacturXRelease.V110);
        Assert.Equal(ConversionStatus.Incomplete, report.Status);
        Assert.True(report.HasChanges);
        Assert.Equal(FacturXRelease.V110, report.TargetRelease);
        Assert.Equal(FacturXRelease.V110, report.Export!.FacturXRelease);
        Assert.Equal(minimum, report.TargetSpecificationIdentifier);
        Assert.Contains(report.Export.Findings, f => f.Effect == ExportEffect.UnsupportedByProfile && f.Field.Path == "Lines[0]");
        Assert.Contains(report.Differences, d => d.Kind == InvoiceDifferenceKind.Removed && d.Before!.Term == "BT-106");
        Assert.Equal(CiiWriter.ToBytes(document.ReadInvoice() with { SpecificationIdentifier = minimum }, FacturXRelease.V110), report.TargetXml.ToArray());
        Assert.False(CiiSchemaValidator.Validate(report.TargetXml.ToArray(), FacturXRelease.V110).IsValid);
        Assert.Equal(original, document.Xml.ToArray());
        Assert.Equal(ConversionStatus.Incomplete, document.AssessConversion("urn:example:unknown").Status);
        Assert.Throws<ArgumentOutOfRangeException>(() => document.AssessConversion(targetRelease: (FacturXRelease)42));
        Assert.Throws<ArgumentException>(() => document.AssessConversion(" "));
    }

    [Fact]
    public void Ubl_selects_the_writer_binding_including_the_XRechnung_exception_for_code_81()
    {
        var source = InvoiceReader.Open(CiiWriter.ToBytes(Simple("81")));
        var credit = source.AssessConversion();
        Assert.Equal(InvoiceXmlSyntax.UblCreditNote, credit.TargetSyntax);
        var invoice = source.AssessConversion(XRechnungInvoice.ExtensionSpecificationIdentifier);
        Assert.Equal(InvoiceXmlSyntax.UblInvoice, invoice.TargetSyntax);
        Assert.Equal(InvoiceXmlSyntax.UblInvoice, InvoiceReader.Open(invoice.TargetXml.ToArray()).Syntax);
        Assert.Null(invoice.TargetRelease);
        Assert.Contains(invoice.Differences, d => d.Before?.Term == "BT-24");
        Assert.Throws<ArgumentException>(() => source.AssessConversion(targetRelease: FacturXRelease.V110));
        var unknown = source.AssessConversion("urn:example:unknown");
        Assert.Equal(ConversionStatus.Incomplete, unknown.Status);
        Assert.Contains(unknown.Export!.Findings, f => f.Effect == ExportEffect.Unassessed && f.Field.Term == "BT-24");
        var ciiOnly = source.AssessConversion(InvoiceProfiles.Extended.SpecificationIdentifier);
        Assert.Equal(ConversionStatus.Incomplete, ciiOnly.Status);
        Assert.Equal(ExportEffect.UnsupportedByProfile, Assert.Single(ciiOnly.Export!.Findings, f => f.Field.Term == "BT-24").Effect);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_empty_attachment_prediction_explains_its_three_removed_properties(bool fromCii)
    {
        var file = new Attachment { FileName = "detail.txt", MimeCode = "text/plain", Content = "blank"u8.ToArray() };
        var model = Simple() with
        {
            SupportingDocuments =
            [
                new SupportingDocument { Reference = "A", Attachment = file },
                new SupportingDocument { Reference = "B", Attachment = file },
            ],
        };
        var root = Parse(fromCii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
        foreach (var attachment in root.Descendants().Where(e => e.Name.LocalName is "EmbeddedDocumentBinaryObject" or "AttachmentBinaryObject"))
        {
            attachment.Value = "";
        }

        var report = Both(Bytes(root));
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.True(report.HasChanges);
        var groups = report.Groups.Where(g => g.Field?.Term == "BT-125").ToArray();
        Assert.Equal(2, groups.Length);
        for (var i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            var path = FormattableString.Invariant($"SupportingDocuments[{i}].Attachment");
            Assert.Equal(new InvoiceField(path, "BT-125"), group.Field);
            Assert.Equal(ExportEffect.Omitted, Assert.Single(group.Predictions).Effect);
            Assert.Equal([path + ".FileName", path + ".MimeCode", path + ".Content"], group.Observations.Select(d => d.Before!.Path));
            Assert.All(group.Observations, d => Assert.Equal(InvoiceDifferenceKind.Removed, d.Kind));
        }
    }

    [Fact]
    public void Moving_a_party_identifier_groups_its_value_and_both_sides_of_the_scheme_change()
    {
        var simple = Simple();
        var model = simple with { Seller = simple.Seller with { Identifiers = [new Identifier("G", "0088"), new Identifier("L")] } };
        var report = Both(UblWriter.ToBytes(model));
        Assert.Equal(ConversionStatus.ChangesDetected, report.Status);
        Assert.Equal(2, report.Groups.Count);
        Assert.DoesNotContain(report.Groups, g => g.TargetOnly);
        var global = Assert.Single(report.Groups, g => g.Field == new InvoiceField("Seller.Identifiers[0]", "BT-29"));
        Assert.Equal("Seller.Identifiers[1]", Assert.Single(global.Predictions).TargetField!.Path);
        Assert.Equal(3, global.Observations.Count);
        Assert.Contains(global.Observations, d => d.Kind == InvoiceDifferenceKind.Removed && d.Before!.Path == "Seller.Identifiers[0].SchemeId");
        Assert.Contains(global.Observations, d => d.Kind == InvoiceDifferenceKind.Added && d.After!.Path == "Seller.Identifiers[1].SchemeId");
        Assert.Contains(global.Observations, d => d.Kind == InvoiceDifferenceKind.Changed && d.Before!.Path == "Seller.Identifiers[0].Value");
        var local = Assert.Single(report.Groups, g => g.Field == new InvoiceField("Seller.Identifiers[1]", "BT-29"));
        Assert.Equal("Seller.Identifiers[1].Value", Assert.Single(local.Observations).Before!.Path);
    }

    [Fact]
    public void Moving_a_preceding_invoice_keeps_its_number_and_date_under_the_predicted_occurrence()
    {
        var simple = Simple();
        var model = simple with
        {
            PrecedingInvoices =
            [
                new PrecedingInvoiceReference { Number = "A" },
                new PrecedingInvoiceReference { Number = "B", IssueDate = simple.IssueDate },
            ],
        };
        var xml = Parse(UblWriter.ToBytes(model));
        xml.Descendants(XName.Get("InvoiceDocumentReference", UblNamespaces.Cac)).First().RemoveNodes();
        var report = Both(Bytes(xml));
        var group = Assert.Single(report.Groups);
        Assert.Equal(new InvoiceField("PrecedingInvoices[1]", "BG-3"), group.Field);
        Assert.Equal("PrecedingInvoices[0]", Assert.Single(group.Predictions).TargetField!.Path);
        Assert.Equal(4, group.Observations.Count);
        foreach (var term in new[] { "BT-25", "BT-26" })
        {
            Assert.Contains(group.Observations, o => o.Kind == InvoiceDifferenceKind.Removed && o.Before!.Term == term);
            Assert.Contains(group.Observations, o => o.Kind == InvoiceDifferenceKind.Added && o.After!.Term == term);
        }
    }

    private static Invoice Simple(string type = "380") => CiiReader.Read(Fixtures.Read("cii/simple.xml")) with { TypeCode = type };

    private static XElement Parse(byte[] xml) => XElement.Load(new MemoryStream(xml));

    private static byte[] Bytes(XElement root) => Encoding.UTF8.GetBytes(root.ToString());

    private static InvoiceConversionReport Both(byte[] xml)
    {
        var original = xml.ToArray();
        var document = InvoiceReader.Open(xml);
        var result = document.AssessConversion();
        using var stream = new MemoryStream(original);
        var again = InvoiceReader.Open(stream).AssessConversion();
        Assert.Equal(original, xml);
        Assert.Equal(original, result.Source.Xml.ToArray());
        Assert.Equal(original, again.Source.Xml.ToArray());
        Assert.Equal(result.Status, again.Status);
        Assert.Equal(result.Failure, again.Failure);
        Assert.Equal(result.Groups, again.Groups);
        Assert.Equal(result.Differences, again.Differences);
        Assert.Equal(result.Export, again.Export);
        Assert.Equal(result.PrecisionFindings, again.PrecisionFindings);
        Assert.Equal(result.ReadBack, again.ReadBack);
        Assert.Equal(result.TargetXml.ToArray(), again.TargetXml.ToArray());
        Assert.Equal(result.Groups, document.AssessConversion().Groups);
        Assert.Equal(result.Import?.Findings.Count ?? 0, result.Groups.Sum(g => g.Imports.Count));
        Assert.Equal(result.Export?.Findings.Count ?? 0, result.Groups.Sum(g => g.Predictions.Count));
        Assert.Equal(result.Differences.Count, result.Groups.Sum(g => g.Observations.Count));
        return result;
    }

    private static InvoiceValidator Validator()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        return new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen });
    }

    private static void AssertValid(InvoiceConversionReport report)
    {
        var validator = Validator();
        Assert.True(validator.Validate(report.Source.Xml.ToArray()).IsValid);
        Assert.True(validator.Validate(report.TargetXml.ToArray()).IsValid);
    }
}
