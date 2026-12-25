using System.Text;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_cac = UblNamespaces.Cac;
    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;

    [Fact]
    public void Two_missing_delivery_locations_are_visible_even_when_both_documents_validate()
    {
        var simple = CiiReader.Read(Fixtures.Read("cii/simple.xml"));
        var model = InvoiceCalculator.Calculate(simple with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Lines = [simple.Lines[0], simple.Lines[0] with { Id = "2" }],
        });
        var xml = Parse(CiiWriter.ToBytes(model));
        var index = 0;
        foreach (var delivery in xml.Descendants(s_ram + "SpecifiedLineTradeDelivery"))
        {
            delivery.Add(new XElement(s_ram + "ShipToTradeParty", new XElement(s_ram + "ID", ++index)));
        }

        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.True(report.IsComplete);
        Assert.Equal(model, report.Invoice);
        Assert.Equal(2, report.Findings.Count);
        for (var i = 0; i < 2; i++)
        {
            var finding = report.Findings[i];
            Assert.Equal(ImportEffect.Omitted, finding.Effect);
            Assert.Equal(new InvoiceField($"Lines[{i}]", "BG-25"), finding.Field);
            Assert.Contains($"/IncludedSupplyChainTradeLineItem[{i + 1}]/SpecifiedLineTradeDelivery[1]/ShipToTradeParty[1]", finding.SourcePath, StringComparison.Ordinal);
            Assert.True(finding.LineNumber > 0 && finding.LinePosition > 0);
        }

        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
            Assert.Equal(ValidationStatus.Valid, validator.Validate(bytes).Status);
            Assert.Equal(ValidationStatus.Valid, validator.Validate(CiiWriter.ToBytes(report.Invoice, release)).Status);
        }
    }

    [Fact]
    public void Extended_contact_and_order_terms_show_the_discarded_occurrences()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value =
            InvoiceProfiles.Extended.SpecificationIdentifier;
        var contact = xml.Descendants(s_ram + "DefinedTradeContact").Single();
        contact.AddAfterSelf(new XElement(contact.Name, new XElement(s_ram + "PersonName", "Second")));
        xml.Descendants(s_ram + "SpecifiedLineTradeAgreement").Single().AddFirst(
            new XElement(s_ram + "BuyerOrderReferencedDocument", new XElement(s_ram + "IssuerAssignedID", "hidden"), new XElement(s_ram + "LineID", "42")));
        xml.Descendants(s_ram + "BilledQuantity").Single().AddAfterSelf(new XElement(s_ram + "PackageQuantity", "3"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Second", report.Invoice.Seller.Contact!.Name);
        Assert.Equal("42", report.Invoice.Lines[0].PurchaseOrderLineReference);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Path == "Seller.Contact" && f.SourcePath.EndsWith("DefinedTradeContact[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.SourcePath.EndsWith("IssuerAssignedID[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.SourcePath.EndsWith("PackageQuantity[1]", StringComparison.Ordinal));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Ubl_dates_repeated_notes_extensions_and_unassessed_attributes_are_distinct(string file)
    {
        var xml = Parse(Fixtures.Read(file));
        var line = xml.Descendants().First(e => e.Name == s_cac + "InvoiceLine" || e.Name == s_cac + "CreditNoteLine");
        line.AddFirst(new XElement(s_cbc + "Note", "First"), new XElement(s_cbc + "Note", "Other"));
        xml.Element(s_cbc + "IssueDate")!.Value += "+02:00";
        xml.Element(s_cbc + "ID")!.SetAttributeValue("custom", "unmapped");
        XNamespace ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
        xml.AddFirst(new XElement(ext + "UBLExtensions", new XElement(ext + "UBLExtension", "payload")));

        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal("First", report.Invoice.Lines[0].Note);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Changed && f.Field == new InvoiceField("IssueDate", "BT-2"));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field == new InvoiceField("Lines[0].Note", "BT-127") && f.SourcePath.EndsWith("/Note[2]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.UnsupportedExtension && f.SourcePath.EndsWith("/UBLExtensions[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Unassessed && f.SourcePath.EndsWith("/@custom", StringComparison.Ordinal));
        Assert.DoesNotContain("payload", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Repeated_ubl_elements_advance_the_reader_and_keep_the_first_value()
    {
        var xml = Parse(Fixtures.Read("ubl/credit-note.xml"));
        var terms = xml.Element(s_cac + "PaymentTerms")!;
        var first = terms.Element(s_cbc + "Note")!.Value;
        terms.Add(new XElement(s_cbc + "Note", "Later"));
        var party = xml.Descendants(s_cac + "Party").First();
        party.Add(new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "First")),
            new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "Later")));
        var bytes = Bytes(xml);
        var direct = UblReader.Read(bytes);
        Assert.Equal(first, direct.PaymentTerms);
        Assert.Equal("First", direct.Seller.TradingName);
        var report = ReadBoth(bytes);
        Assert.Equal(direct, report.Invoice);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Term == "BT-20");
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Collapsed && f.Field?.Term == "BT-28");
    }

    [Theory]
    [InlineData("cii/simple.xml")]
    [InlineData("ubl/simple.xml")]
    [InlineData("ubl/credit-note.xml")]
    public void Prefixes_comments_and_spacing_between_elements_are_irrelevant(string file)
    {
        var xml = Parse(Fixtures.Read(file));
        var ns = file.StartsWith("cii", StringComparison.Ordinal) ? s_ram : s_cbc;
        xml.Attributes().Single(a => a.IsNamespaceDeclaration && a.Value == ns.NamespaceName).Remove();
        xml.SetAttributeValue(XNamespace.Xmlns + "other", ns.NamespaceName);
        xml.AddFirst(new XComment("ignored"));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Reader_failure_keeps_the_same_diagnostic_and_original_bytes()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.Element(s_cbc + "ID")!.Remove();
        var bytes = Bytes(xml);
        var document = InvoiceReader.Open(bytes);
        var expected = Assert.Throws<InvoiceReadException>(() => document.ReadInvoice());
        var actual = Assert.Throws<InvoiceReadException>(() => document.ReadWithReport());
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(bytes, document.Xml.ToArray());
    }

    [Theory]
    [InlineData("cii/simple.xml", "ChargeAmount")]
    [InlineData("ubl/simple.xml", "PriceAmount")]
    [InlineData("ubl/credit-note.xml", "PriceAmount")]
    public void A_price_beyond_model_precision_is_refused_and_the_original_stays_available(string file, string element)
    {
        var xml = Parse(Fixtures.Read(file));
        var price = xml.Descendants().First(e => e.Name.LocalName == element);
        price.Value = "100.000000000000000000000000000001";
        var bytes = Bytes(xml);
        var document = InvoiceReader.Open(bytes);

        var direct = Assert.Throws<InvoiceReadException>(() => document.ReadInvoice());
        Assert.Contains(price.Value, direct.Message, StringComparison.Ordinal);
        Assert.Equal(direct.Issues, Assert.Throws<InvoiceReadException>(() => document.ReadWithReport()).Issues);
        Assert.Equal(LinePricingKind.InsufficientEvidence, document.CheckLinePricing()[0].Kind);
        var conversion = document.AssessConversion();
        Assert.Equal(ConversionStatus.Blocked, conversion.Status);
        Assert.Equal(ConversionFailure.SourceRead, conversion.Failure);
        Assert.True(conversion.TargetXml.IsEmpty);
        Assert.Equal(bytes, document.Xml.ToArray());
        Assert.Equal(bytes, conversion.Source.Xml.ToArray());

        price.Value = "100.000000000000000000000000000000";
        var readable = ReadBoth(Bytes(xml));
        Assert.Equal(100m, readable.Invoice.Lines[0].Price.NetPrice);
        Assert.DoesNotContain(readable.Findings, f => f.Field?.Term == "BT-146");
    }

    [Fact]
    public void A_covered_zero_discount_and_an_unknown_section_do_not_cancel_each_other()
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var line = model.Lines[0];
        var xml = Parse(UblWriter.ToBytes(model with
        {
            Lines = [line with { Price = line.Price with { GrossPrice = 100m, PriceDiscount = 0m } }],
        }));
        xml.Add(new XElement(s_cac + "DeliveryTerms", new XElement(s_cbc + "ID", "test")));
        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Omitted && f.Field == new InvoiceField("Lines[0].Price.PriceDiscount", "BT-147"));
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Unassessed && f.SourcePath.EndsWith("/DeliveryTerms[1]", StringComparison.Ordinal));
    }

    [Fact]
    public void Price_variations_are_not_mistaken_for_discarded_applied_prices()
    {
        var report = ReadBoth(Fixtures.Read("factur-x-1.10/extended-price-variations.xml"));
        Assert.NotEmpty(report.Invoice.Lines[0].Price.NetPriceVariations);
        Assert.False(report.IsComplete);
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Unassessed, f.Effect));
    }

    [Fact]
    public void Excessive_findings_leave_an_explicit_unassessed_remainder()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.Add(Enumerable.Range(0, 4100).Select(_ => new XElement(s_cbc + "Unknown", "test")));
        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal(4097, report.Findings.Count);
        Assert.Equal("/", report.Findings[^1].SourcePath);
    }

    [Fact]
    public void The_first_populated_occurrence_wins_across_ubl_wrappers()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        var party = xml.Descendants(s_cac + "Party").First();
        party.Add(new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", " ")),
            new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "Present")));
        xml.Element(s_cac + "Delivery")!.AddBeforeSelf(new XElement(s_cac + "Delivery", new XElement(s_cbc + "Instructions", "Other")));
        xml.Descendants(s_cac + "TaxCategory").Single().Add(
            new XElement(s_cbc + "TaxExemptionReason", "Retained"), new XElement(s_cbc + "TaxExemptionReason", "Lost"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Present", report.Invoice.Seller.TradingName);
        Assert.NotNull(report.Invoice.Delivery!.ActualDeliveryDate);
        Assert.Equal("Retained", report.Invoice.VatBreakdown[0].ExemptionReason);
        Assert.False(report.IsComplete);
        Assert.Equal(2, report.Findings.Count);
        Assert.Equal(ImportEffect.Unassessed, report.Findings[0].Effect);
        Assert.EndsWith("Delivery[1]/Instructions[1]", report.Findings[0].SourcePath, StringComparison.Ordinal);
        Assert.Equal(ImportEffect.Collapsed, report.Findings[1].Effect);
        Assert.EndsWith("TaxExemptionReason[2]", report.Findings[1].SourcePath, StringComparison.Ordinal);
        Assert.Equal("BT-120", report.Findings[1].Field?.Term);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Equivalent_boolean_spellings_on_price_discounts_are_lossless(bool cii)
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var line = model.Lines[0];
        model = model with { Lines = [line with { Price = line.Price with { GrossPrice = 101m, PriceDiscount = 1m } }] };
        var xml = Parse(cii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
        var indicator = xml.Descendants(cii ? XName.Get("Indicator", CiiNamespaces.Udt) : s_cbc + "ChargeIndicator").Single();
        indicator.Value = "0";
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(1m, report.Invoice.Lines[0].Price.PriceDiscount);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Cii_keeps_the_last_payment_description_of_the_first_method()
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        var method = xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").Single();
        method.Element(s_ram + "TypeCode")!.AddAfterSelf(
            new XElement(s_ram + "Information", "First"), new XElement(s_ram + "Information", "Second"));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("Second", report.Invoice.PaymentInstructions!.TypeText);
        var discarded = Assert.Single(report.Findings);
        Assert.Equal(ImportEffect.Collapsed, discarded.Effect);
        Assert.Equal("BT-82", discarded.Field?.Term);
        Assert.EndsWith("Information[1]", discarded.SourcePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cii_reports_a_dropped_mandate_reference(bool secondTerm)
    {
        var xml = XRechnungWithDocuments();
        var mandate = xml.Descendants(s_ram + "DirectDebitMandateID").Single();
        var second = new XElement(mandate.Name, "MANDATE-2");
        if (secondTerm)
        {
            mandate.Parent!.AddAfterSelf(new XElement(mandate.Parent.Name, second));
        }
        else
        {
            mandate.AddAfterSelf(second);
        }

        var bytes = Bytes(xml);
        Assert.True(CiiSchemaValidator.Validate(bytes).IsValid);
        var report = ReadBoth(bytes);
        Assert.Equal("MANDATE-2", report.Invoice.PaymentInstructions!.DirectDebit!.MandateReference);
        var discarded = Assert.Single(report.Findings, f => f.SourcePath.Contains("DirectDebitMandateID", StringComparison.Ordinal));
        Assert.Equal(ImportEffect.Collapsed, discarded.Effect);
        Assert.Equal(new InvoiceField("PaymentInstructions.DirectDebit.MandateReference", "BT-89"), discarded.Field);
        Assert.EndsWith("SpecifiedTradePaymentTerms[1]/DirectDebitMandateID[1]", discarded.SourcePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Cii_checks_a_single_mandate_reference()
    {
        var xml = XRechnungWithDocuments();
        Assert.DoesNotContain(ReadBoth(Bytes(xml)).Findings, f => f.SourcePath.Contains("DirectDebitMandateID", StringComparison.Ordinal));

        xml.Descendants(s_ram + "DirectDebitMandateID").Single().Value = " MANDATE-2026-1 ";
        var trimmed = Assert.Single(ReadBoth(Bytes(xml)).Findings, f => f.SourcePath.Contains("DirectDebitMandateID", StringComparison.Ordinal));
        Assert.Equal(ImportEffect.Changed, trimmed.Effect);
        Assert.Equal("BT-89", trimmed.Field?.Term);
    }

    [Fact]
    public void Cii_reports_a_dropped_document_description()
    {
        // The fixture has a supporting document, a tender (50) and an invoiced object (130), in this order.
        var xml = XRechnungWithDocuments();
        var documents = xml.Descendants(s_ram + "ApplicableHeaderTradeAgreement").Single().Elements(s_ram + "AdditionalReferencedDocument").ToArray();
        var added = new XElement(documents[0]);
        added.Element(s_ram + "IssuerAssignedID")!.Value = "TIMESHEET-12";
        documents[^1].AddAfterSelf(added);
        var before = ReadBoth(Bytes(xml)).Findings;
        Assert.DoesNotContain(before, f => f.SourcePath.Contains("AdditionalReferencedDocument", StringComparison.Ordinal));

        added.Element(s_ram + "Name")!.AddAfterSelf(new XElement(s_ram + "Name", "Second"), new XElement(s_ram + "Name", "Third"));
        documents[1].Element(s_ram + "TypeCode")!.AddAfterSelf(new XElement(s_ram + "Name", "Tender"), new XElement(s_ram + "Name", "Tender"));
        var bytes = Bytes(xml);
        Assert.True(CiiSchemaValidator.Validate(bytes).IsValid);

        var report = ReadBoth(bytes);
        Assert.Equal(["Timesheet November", "Third"], report.Invoice.SupportingDocuments.Select(d => d.Description));
        var discarded = report.Findings.Where(f => f.Field?.Term == "BT-123").ToArray();
        Assert.Equal(["AdditionalReferencedDocument[4]/Name[1]", "AdditionalReferencedDocument[4]/Name[2]"],
            discarded.Select(f => f.SourcePath[f.SourcePath.IndexOf("AdditionalReferencedDocument", StringComparison.Ordinal)..]));
        Assert.All(discarded, f =>
        {
            Assert.Equal(ImportEffect.Collapsed, f.Effect);
            Assert.Equal(new InvoiceField("SupportingDocuments[1].Description", "BT-123"), f.Field);
        });

        // The tender has no property for its names. Everything reported without the repetition is still reported.
        var names = report.Findings.Where(f => f.Field?.Term == "BT-17").ToArray();
        Assert.Equal([ImportEffect.Omitted, ImportEffect.Omitted], names.Select(f => f.Effect));
        Assert.All(names, f => Assert.Contains("AdditionalReferencedDocument[2]/Name[", f.SourcePath, StringComparison.Ordinal));
        static IEnumerable<(ImportEffect, string, InvoiceField?)> Places(IEnumerable<ImportFinding> findings) => findings.Select(f => (f.Effect, f.SourcePath, f.Field));
        Assert.Equal(Places(before), Places(report.Findings.Except(discarded).Except(names)));
        Assert.False(report.IsComplete);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Extended_net_deadline_is_kept_and_the_discount_term_is_reported_in_either_order(int discountPosition)
    {
        var net = PaymentTerm("Net 30", "20270102");
        var discount = PaymentTerm("2% discount within 10 days", "20261213", new XElement(s_ram + "ApplicableTradePaymentDiscountTerms",
            new XElement(s_ram + "BasisAmount", "1190.00"), new XElement(s_ram + "CalculationPercent", "2.00"),
            new XElement(s_ram + "ActualDiscountAmount", "23.80")));
        var bytes = ExtendedWith(discountPosition == 1 ? [discount, net] : [net, discount]);

        var report = ReadBoth(bytes);
        Assert.Equal(new DateOnly(2027, 1, 2), report.Invoice.PaymentDueDate);
        Assert.Equal("Net 30", report.Invoice.PaymentTerms);
        Assert.Equal(
            [
                (ImportEffect.Collapsed, "BT-20", $"SpecifiedTradePaymentTerms[{discountPosition}]/Description[1]"),
                (ImportEffect.Collapsed, "BT-9", $"SpecifiedTradePaymentTerms[{discountPosition}]/DueDateDateTime[1]/DateTimeString[1]"),
                (ImportEffect.Omitted, "BT-20", $"SpecifiedTradePaymentTerms[{discountPosition}]/ApplicableTradePaymentDiscountTerms[1]"),
            ],
            PaymentTermFindings(report));
        AssertValid(bytes);
        Assert.Equal(CiiWriter.ToBytes(ReadBoth(ExtendedWith(net)).Invoice), CiiWriter.ToBytes(report.Invoice));
    }

    [Fact]
    public void Competing_extended_deadlines_are_reported_as_omitted()
    {
        // The wording of the FeRD foreign currency example: no structured discount tells the two dates apart.
        var bytes = ExtendedWith(PaymentTerm("Zahlbar ohne Abschlag bis", "20270102"), PaymentTerm("Zahlbar mit 2% Skonto bis", "20261213"));

        var report = ReadBoth(bytes);
        Assert.Null(report.Invoice.PaymentDueDate);
        Assert.Null(report.Invoice.PaymentTerms);
        Assert.Equal(
            [
                (ImportEffect.Omitted, "BT-20", "SpecifiedTradePaymentTerms[1]/Description[1]"),
                (ImportEffect.Omitted, "BT-9", "SpecifiedTradePaymentTerms[1]/DueDateDateTime[1]/DateTimeString[1]"),
                (ImportEffect.Omitted, "BT-20", "SpecifiedTradePaymentTerms[2]/Description[1]"),
                (ImportEffect.Omitted, "BT-9", "SpecifiedTradePaymentTerms[2]/DueDateDateTime[1]/DateTimeString[1]"),
            ],
            PaymentTermFindings(report));
        AssertValid(bytes);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Repeated_ubl_payment_fields_identify_the_discarded_occurrence(string type)
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var xml = Parse(UblWriter.ToBytes(model with { TypeCode = type }));
        var method = xml.Element(s_cac + "PaymentMeans")!;
        var code = method.Element(s_cbc + "PaymentMeansCode")!;
        code.SetAttributeValue("name", "Later");
        code.AddBeforeSelf(new XElement(code.Name, new XAttribute("name", "Earlier"), "30"));
        var date = xml.Element(s_cbc + "DueDate") ?? method.Element(s_cbc + "PaymentDueDate")!;
        date.AddBeforeSelf(new XElement(date.Name, "2026-12-01"));
        var report = ReadBoth(Bytes(xml));

        Assert.Equal(model.PaymentDueDate, report.Invoice.PaymentDueDate);
        Assert.Equal(model.PaymentInstructions!.TypeCode, report.Invoice.PaymentInstructions!.TypeCode);
        Assert.Equal("Later", report.Invoice.PaymentInstructions.TypeText);
        Assert.True(report.IsComplete);
        Assert.Equal(3, report.Findings.Count);
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Collapsed, f.Effect));
        Assert.Contains(report.Findings, f => f.Field?.Term == "BT-9" && f.SourcePath.EndsWith($"/{date.Name.LocalName}[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Field?.Term == "BT-81" && f.SourcePath.EndsWith("/PaymentMeansCode[1]", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Field?.Term == "BT-82" && f.SourcePath.EndsWith("/PaymentMeansCode[1]/@name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Ubl_payment_code_and_name_can_come_from_different_methods(string type)
    {
        var model = UblReader.Read(Fixtures.Read("ubl/simple.xml"));
        var payment = model.PaymentInstructions!;
        var transfer = payment.CreditTransfers[0];
        var xml = Parse(UblWriter.ToBytes(model with
        {
            TypeCode = type,
            PaymentInstructions = payment with { CreditTransfers = [transfer, transfer, transfer] },
        }));
        var codes = xml.Descendants(s_cbc + "PaymentMeansCode").ToArray();
        codes[1].SetAttributeValue("name", "First name");
        var control = ReadBoth(Bytes(xml));
        Assert.Equal("First name", control.Invoice.PaymentInstructions!.TypeText);
        Assert.Equal(2, control.Findings.Count);
        Assert.All(control.Findings, f => Assert.Equal("BT-81", f.Field?.Term));

        codes[2].SetAttributeValue("name", "Later name");
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(control.Invoice, report.Invoice);
        var discarded = Assert.Single(report.Findings, f => f.Field?.Term == "BT-82");
        Assert.Equal(ImportEffect.Collapsed, discarded.Effect);
        Assert.EndsWith("/PaymentMeans[3]/PaymentMeansCode[1]/@name", discarded.SourcePath, StringComparison.Ordinal);

        var conversion = InvoiceReader.Open(Bytes(xml)).AssessConversion();
        var group = Assert.Single(conversion.Groups, g => g.Field?.Term == "BT-82");
        Assert.Equal(discarded, Assert.Single(group.Imports));
    }

    [Fact]
    public void Repeated_ubl_periods_and_classifications_retain_the_correct_source_locations()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        var line = xml.Element(s_cac + "InvoiceLine")!;
        var first = new XElement(s_cac + "InvoicePeriod", new XElement(s_cbc + "StartDate", "2026-03-01"));
        var last = new XElement(s_cac + "InvoicePeriod", new XElement(s_cbc + "StartDate", "2026-04-01"));
        xml.Add(first, last);
        line.Add(first, last);
        line.Add(new XElement(s_cac + "OrderLineReference", new XElement(s_cbc + "LineID", "A")),
            new XElement(s_cac + "OrderLineReference", new XElement(s_cbc + "LineID", "B")));
        var tax = line.Descendants(s_cac + "ClassifiedTaxCategory").Single();
        tax.AddAfterSelf(new XElement(tax.Name, new XElement(s_cbc + "ID", "Z"), new XElement(s_cbc + "Percent", 0)));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(5, report.Findings.Count);
        Assert.All(report.Findings, f =>
        {
            Assert.Equal(ImportEffect.Collapsed, f.Effect);
            Assert.Contains("[2]", f.SourcePath, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Subject_and_text_can_share_a_ubl_note_without_a_loss()
    {
        var xml = Parse(Fixtures.Read("ubl/credit-note.xml"));
        xml.Add(new XElement(s_cbc + "Note", "#AAI#Text"), new XElement(s_cbc + "Note", "Second"));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal("AAI", report.Invoice.Notes[0].SubjectCode);
        Assert.Equal("Text", report.Invoice.Notes[0].Text);
        Assert.Equal("Second", report.Invoice.Notes[1].Text);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void A_document_beyond_the_inspection_limits_still_returns_the_original_read()
    {
        var xml = Parse(Fixtures.Read("ubl/simple.xml"));
        xml.Add(new XElement(s_cbc + new string('A', 257)));
        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal(ImportEffect.Unassessed, Assert.Single(report.Findings).Effect);
        Assert.Equal("/", report.Findings[0].SourcePath);
    }

    private static XElement PaymentTerm(string description, string dueDate, XElement? discount = null) => new(
        s_ram + "SpecifiedTradePaymentTerms",
        new XElement(s_ram + "Description", description),
        new XElement(s_ram + "DueDateDateTime",
            new XElement((XNamespace)CiiNamespaces.Udt + "DateTimeString", new XAttribute("format", "102"), dueDate)),
        discount);

    // D16B, the schema of XRechnung, lets elements repeat that the semantic model allows only once.
    private static XElement XRechnungWithDocuments()
    {
        var xml = Parse(Fixtures.Read("cii/full.xml"));
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value =
            InvoiceProfiles.XRechnung.SpecificationIdentifier;
        return xml;
    }

    private static byte[] ExtendedWith(params XElement[] terms)
    {
        var xml = Parse(Fixtures.Read("cii/simple.xml"));
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value =
            InvoiceProfiles.Extended.SpecificationIdentifier;
        xml.Descendants(s_ram + "SpecifiedTradePaymentTerms").Single().ReplaceWith(terms.Select(t => new XElement(t)));
        return Bytes(xml);
    }

    private static IEnumerable<(ImportEffect Effect, string? Term, string Path)> PaymentTermFindings(InvoiceImportReport report) =>
        report.Findings.Select(f => (f.Effect, f.Field?.Term, f.SourcePath[f.SourcePath.IndexOf("SpecifiedTradePaymentTerms", StringComparison.Ordinal)..]));

    private static void AssertValid(byte[] bytes)
    {
        foreach (var release in new[] { FacturXRelease.V1092, FacturXRelease.V110 })
        {
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
            Assert.Equal(ValidationStatus.Valid, validator.Validate(bytes).Status);
        }
    }

    private static XElement Parse(byte[] bytes) => XElement.Load(new MemoryStream(bytes));

    private static byte[] Bytes(XElement xml) => Encoding.UTF8.GetBytes(xml.ToString());

    private static InvoiceImportReport ReadBoth(byte[] bytes)
    {
        var original = bytes.ToArray();
        using var stream = new ShortReadStream(bytes);
        var document = InvoiceReader.Open(stream);
        var a = document.ReadWithReport();
        var b = InvoiceReader.Open(bytes).ReadWithReport();
        Assert.Equal(document.ReadInvoice(), a.Invoice);
        Assert.Equal(b.Invoice, a.Invoice);
        Assert.Equal(b.Findings, a.Findings);
        Assert.Equal(original, bytes);
        Assert.Equal(original, document.Xml.ToArray());
        Assert.Equal(bytes.Length, stream.BytesRead);
        Assert.True(stream.CanRead);
        return a;
    }
}
