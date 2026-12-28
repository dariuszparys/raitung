using System.Xml.Linq;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    // Path of the second child of the first group, whose ID is the same as that of its sibling.
    private const string LeafSource = "/Invoice[1]/InvoiceLine[1]/SubInvoiceLine[1]/SubInvoiceLine[2]";
    private const string LeafPath = "Lines[0].SubLines[0].SubLines[1]";

    [Fact]
    public void Sub_lines_with_matching_currencies_and_vat_are_lossless()
    {
        var report = ReadBoth(Bytes(SubLineInvoice()));
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
        var groups = report.Invoice.Lines[0].SubLines;
        Assert.Equal(["1.1", "1.2"], groups.Select(l => l.Id));
        Assert.Equal(["same", "same"], groups[0].SubLines.Select(l => l.Id));
        Assert.Null(groups[0].Price);
        Assert.Null(groups[0].Quantity);
    }

    [Theory]
    [InlineData("LineExtensionAmount", "NetAmountCurrencyCode", "BT-131", "USD")]
    [InlineData("PriceAmount", "PriceCurrencyCode", "BG-29", "USD")]
    [InlineData("TaxScheme", "TaxSchemeId", "BG-30", "GST")]
    public void A_qualifier_of_one_nested_sub_line_survives_an_edit(string element, string property, string term, string value)
    {
        var xml = SubLineInvoice();
        var control = ReadBoth(Bytes(xml)).Invoice;
        var target = Leaf(xml).Descendants().First(e => e.Name.LocalName == element);
        if (element == "TaxScheme")
        {
            target.Element(s_cbc + "ID")!.Value = value;
        }
        else
        {
            target.SetAttributeValue("currencyID", value);
        }

        var bytes = Bytes(xml);
        var report = ReadBoth(bytes);
        Assert.True(report.IsComplete);
        Assert.Empty(report.Findings);
        var field = new InvoiceField(LeafPath + "." + property, term);
        Assert.Equal(new InvoiceDifference(InvoiceDifferenceKind.Added, null, field),
            Assert.Single(InvoiceComparer.Compare(Unique(control), Unique(report.Invoice))));

        xml.SetElementValue(s_cbc + "BuyerReference", "changed");
        Assert.Equal(XmlCanonical.Lines(Bytes(xml)), XmlCanonical.Lines(UblWriter.ToBytes(report.Invoice with { BuyerReference = "changed" })));

        // CII has no sub-lines, so the target limit is known before writing.
        var conversion = InvoiceReader.Open(bytes).AssessConversion();
        Assert.Equal(ConversionFailure.Write, conversion.Failure);
        Assert.False(conversion.HasChanges);
        Assert.Contains(conversion.Export!.Findings, f => f is { Effect: ExportEffect.RejectedByWriter, Field.Path: "Lines[0].SubLines[0]" });

        // The two leaves have the same ID, which the comparison can't match.
        static Invoice Unique(Invoice invoice)
        {
            var line = invoice.Lines[0];
            var group = line.SubLines[0];
            return invoice with
            {
                Lines = [line with { SubLines = [group with { SubLines = [group.SubLines[0] with { Id = "first" }, group.SubLines[1]] }, line.SubLines[1]] }],
            };
        }
    }

    [Fact]
    public void Price_amounts_in_different_currencies_stay_reported()
    {
        var xml = SubLineInvoice();
        var price = Leaf(xml).Element(s_cac + "Price")!;
        price.Element(s_cbc + "PriceAmount")!.SetAttributeValue("currencyID", "USD");
        price.Add(new XElement(s_cac + "AllowanceCharge",
            new XElement(s_cbc + "ChargeIndicator", "false"),
            new XElement(s_cbc + "Amount", new XAttribute("currencyID", "USD"), "1.00"),
            new XElement(s_cbc + "BaseAmount", new XAttribute("currencyID", "CHF"), "2.00")));

        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.Lines[0].SubLines[0].SubLines[1].PriceCurrencyCode);
        Assert.Equal(["BT-146", "BT-147", "BT-148"], report.Findings.Select(f => f.Field?.Term));
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Changed, f.Effect));
    }

    [Fact]
    public void Only_the_scheme_of_the_category_that_supplies_the_code_is_kept()
    {
        var xml = SubLineInvoice();
        var category = Leaf(xml).Element(s_cac + "Item")!.Element(s_cac + "ClassifiedTaxCategory")!;
        var second = new XElement(category);
        second.Element(s_cac + "TaxScheme")!.Element(s_cbc + "ID")!.Value = "GST";
        category.AddAfterSelf(second);

        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.Lines[0].SubLines[0].SubLines[1].TaxSchemeId);
        Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Changed
            && f.SourcePath == LeafSource + "/Item[1]/ClassifiedTaxCategory[2]/TaxScheme[1]/ID[1]");
    }

    [Theory]
    [InlineData("false", "Allowances", "BT-136")]
    [InlineData("true", "Charges", "BT-141")]
    public void A_currency_changed_on_a_sub_line_allowance_or_charge_is_found_at_that_occurrence(string changed, string property, string term)
    {
        var xml = SubLineInvoice();
        var leaf = Leaf(xml);
        foreach (var indicator in new[] { "false", "true" })
        {
            leaf.Element(s_cac + "Item")!.AddBeforeSelf(new XElement(s_cac + "AllowanceCharge",
                new XElement(s_cbc + "ChargeIndicator", indicator),
                new XElement(s_cbc + "AllowanceChargeReason", "Test"),
                new XElement(s_cbc + "Amount", new XAttribute("currencyID", indicator == changed ? "USD" : "EUR"), "5.00")));
        }

        var report = ReadBoth(Bytes(xml));
        Assert.Equal(5m, Assert.Single(report.Invoice.Lines[0].SubLines[0].SubLines[1].Allowances).Amount);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(ImportEffect.Changed, finding.Effect);
        Assert.Equal(new InvoiceField($"{LeafPath}.{property}[0].Amount", term), finding.Field);
    }

    [Fact]
    public void Unknown_content_in_a_sub_line_stays_visible_beside_a_changed_currency()
    {
        var xml = SubLineInvoice();
        var leaf = Leaf(xml);
        leaf.Element(s_cbc + "LineExtensionAmount")!.SetAttributeValue("currencyID", "USD ");
        leaf.Element(s_cac + "Item")!.AddBeforeSelf(new XElement(s_cac + "Delivery", new XElement(s_cbc + "ID", "hidden")));

        var report = ReadBoth(Bytes(xml));
        Assert.False(report.IsComplete);
        Assert.Equal(
            [(ImportEffect.Changed, LeafSource + "/LineExtensionAmount[1]/@currencyID"), (ImportEffect.Unassessed, LeafSource + "/Delivery[1]")],
            report.Findings.Select(f => (f.Effect, f.SourcePath)));
        Assert.Equal(LeafPath, report.Findings[1].Field?.Path);
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_price_field_belongs_to_the_price_of_that_sub_line()
    {
        var xml = SubLineInvoice();
        Leaf(xml).Element(s_cac + "Price")!.Add(new XElement(s_cbc + "PriceType", "hidden"));
        var finding = Assert.Single(ReadBoth(Bytes(xml)).Findings);
        Assert.Equal(ImportEffect.Unassessed, finding.Effect);
        Assert.Equal(new InvoiceField(LeafPath + ".Price", "BG-29"), finding.Field);
    }

    [Theory]
    [InlineData(2000, 0)]
    [InlineData(1, 20_000)]
    public void Large_deeply_nested_sub_lines_stay_unassessed_instead_of_exhausting_memory(int siblings, int classifications)
    {
        var xml = SubLineInvoice();
        var leaf = new XElement(Leaf(xml));
        var line = xml.Element(s_cac + "InvoiceLine")!;
        var group = Nest(line.Element(s_cac + "SubInvoiceLine")!, leaf);
        var changed = new XElement(leaf);
        changed.Element(s_cbc + "LineExtensionAmount")!.SetAttributeValue("currencyID", "USD ");
        line.Add(changed);
        var second = new XElement(line);
        second.Elements(s_cac + "SubInvoiceLine").SkipLast(1).Remove();
        line.AddAfterSelf(second);
        changed.Remove();

        leaf.Element(s_cac + "Item")!.Element(s_cac + "ClassifiedTaxCategory")!.AddBeforeSelf(Enumerable.Repeat(
            new XElement(s_cac + "CommodityClassification",
                new XElement(s_cbc + "ItemClassificationCode", new XAttribute("listID", "STI"), "1")), classifications));
        group.Add(Enumerable.Repeat(leaf, siblings));
        var document = InvoiceReader.Open(Bytes(xml));
        var before = GC.GetAllocatedBytesForCurrentThread();
        document.ReadInvoice();
        var read = GC.GetAllocatedBytesForCurrentThread();
        var report = document.ReadWithReport();
        var inspection = GC.GetAllocatedBytesForCurrentThread() - read - (read - before);

        Assert.False(report.IsComplete);
        Assert.Equal(siblings + 1, report.Findings.Count);
        Assert.All(report.Findings.SkipLast(1), f => Assert.Equal(ImportEffect.Unassessed, f.Effect));

        // The skipped group does not use up the limit for the next line.
        Assert.Equal((ImportEffect.Changed, "Lines[1].SubLines[0].NetAmount"), (report.Findings[^1].Effect, report.Findings[^1].Field?.Path));
        Assert.InRange(inspection, 0, 250_000_000);
    }

    [Fact]
    public void Findings_in_a_deeply_nested_sub_line_are_grouped_without_exhausting_memory()
    {
        var xml = SubLineInvoice();
        var leaf = new XElement(Leaf(xml));
        var group = Nest(xml.Element(s_cac + "InvoiceLine")!.Element(s_cac + "SubInvoiceLine")!, leaf);
        group.Add(Enumerable.Repeat(new XElement(s_cac + "Delivery"), 3000));
        var document = InvoiceReader.Open(Bytes(xml));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var conversion = document.AssessConversion();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(3000, conversion.Import!.Findings.Count);
        var blocked = Assert.Single(conversion.Groups, g => g.Field == new InvoiceField("Lines[0].SubLines[0]", "BG-DEX-01"));
        Assert.Single(blocked.Predictions);
        Assert.InRange(allocated, 0, 400_000_000);
    }

    [Fact]
    public void Sub_lines_outside_the_extension_stay_unassessed()
    {
        var xml = SubLineInvoice();
        xml.Element(s_cbc + "CustomizationID")!.Value = InvoiceProfiles.XRechnung.SpecificationIdentifier;
        var report = ReadBoth(Bytes(xml));
        Assert.Empty(report.Invoice.Lines[0].SubLines);
        Assert.Equal(
            [(ImportEffect.Unassessed, "/Invoice[1]/InvoiceLine[1]/SubInvoiceLine[1]"), (ImportEffect.Unassessed, "/Invoice[1]/InvoiceLine[1]/SubInvoiceLine[2]")],
            report.Findings.Select(f => (f.Effect, f.SourcePath)));
    }

    [Fact]
    public void Official_sub_lines_are_checked_without_a_finding()
    {
        var directory = TestInputs.CorpusDirectory("ubl-xr-testsuite");
        Assert.SkipWhen(directory is null, "Run just fetch-test-inputs to get the XRechnung test suite.");
        foreach (var file in new[] { "04.01a-INVOICE_ubl.xml", "04.02a-INVOICE_ubl.xml", "04.03a-INVOICE_ubl.xml", "04.04a-INVOICE_ubl.xml" })
        {
            var report = ReadBoth(File.ReadAllBytes(Path.Combine(directory!, file)));
            Assert.DoesNotContain(report.Findings, f => f.SourcePath.Contains("SubInvoiceLine", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("EUR", "EUR", "VAT")]
    [InlineData("USD", "EUR", "VAT")]
    [InlineData("EUR", "USD", "VAT")]
    [InlineData("EUR", "EUR", "GST")]
    public void The_xrechnung_rules_accept_a_sub_line_qualifier_before_and_after_a_rewrite(string netCurrency, string priceCurrency, string scheme)
    {
        Assert.SkipWhen(TestInputs.Cen is null, "Run just fetch-test-inputs for the CEN rules.");
        var xml = SubLineInvoice();
        var leaf = Leaf(xml);
        leaf.Element(s_cbc + "LineExtensionAmount")!.SetAttributeValue("currencyID", netCurrency);
        leaf.Descendants(s_cbc + "PriceAmount").Single().SetAttributeValue("currencyID", priceCurrency);
        leaf.Descendants(s_cac + "TaxScheme").Single().Element(s_cbc + "ID")!.Value = scheme;
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
        foreach (var bytes in new[] { Bytes(xml), UblWriter.ToBytes(UblReader.Read(Bytes(xml))) })
        {
            var verdict = validator.Validate(bytes);
            Assert.Equal(ValidationScenarios.XRechnungExtensionUblInvoice, verdict.Scenario);
            Assert.True(verdict.IsValid, verdict.ToString());
        }
    }

    private static XElement Nest(XElement group, XElement leaf)
    {
        for (var depth = 0; depth < 200; depth++)
        {
            var child = new XElement(leaf);
            group.Add(child);
            group = child;
        }

        return group;
    }

    private static XElement Leaf(XElement xml) =>
        xml.Element(s_cac + "InvoiceLine")!.Element(s_cac + "SubInvoiceLine")!.Elements(s_cac + "SubInvoiceLine").Last();

    // One line with two groups. The first group has no quantity or price and holds two priced lines with the same ID.
    private static XElement SubLineInvoice()
    {
        var model = XRechnungInvoices.Simple();
        var line = model.Lines[0];
        var half = line.NetAmount!.Value / 2;
        SubInvoiceLine Sub(string id, decimal amount, ValueList<SubInvoiceLine> children) => new()
        {
            Id = id,
            NetAmount = amount,
            VatCategoryCode = line.VatCategoryCode,
            VatRate = line.VatRate,
            Item = line.Item,
            Quantity = children.Count == 0 ? 1m : null,
            UnitCode = children.Count == 0 ? line.UnitCode : null,
            Price = children.Count == 0 ? new PriceDetails { NetPrice = amount } : null,
            SubLines = children,
        };
        return Parse(UblWriter.ToBytes(model with
        {
            SpecificationIdentifier = XRechnungInvoice.ExtensionSpecificationIdentifier,
            Lines = [line with { SubLines = [Sub("1.1", half, [Sub("same", half / 2, []), Sub("same", half / 2, [])]), Sub("1.2", half, [])] }],
        }));
    }
}
