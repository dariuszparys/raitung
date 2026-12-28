using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Pdf;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string AllMissing = "Quantity NetPrice NetAmount VatCategoryCode";

    private static string Missing(InvoiceLine line) => string.Join(' ', new[]
    {
        line.Quantity is null ? "Quantity" : null, line.Price.NetPrice is null ? "NetPrice" : null,
        line.NetAmount is null ? "NetAmount" : null, line.VatCategoryCode is null ? "VatCategoryCode" : null,
    }.OfType<string>());

    // Synthetic equivalents of X18_01 (both releases: a settlement without VAT) and X03_01 (1.10: no settlement at all).
    [Theory]
    [InlineData(FacturXRelease.V1092, true)]
    [InlineData(FacturXRelease.V110, true)]
    [InlineData(FacturXRelease.V110, false)]
    public void Group_lines_keep_their_place_and_what_they_leave_out(FacturXRelease release, bool settlement)
    {
        var xml = WithGroups(release, settlement);
        foreach (var bytes in new[] { Bytes(xml), InvoiceReader.Open(HybridPdf.Create(Fixtures.Read("carrier.pdf"), Bytes(xml))).Xml.ToArray() })
        {
            var report = ReadBoth(bytes);
            Assert.Empty(report.Findings);
            var invoice = report.Invoice;
            Assert.Equal(
                [
                    ("G", null, LineSubtypeCodes.Group, AllMissing), ("G.1", "G", LineSubtypeCodes.Group, settlement ? "Quantity NetPrice VatCategoryCode" : AllMissing),
                    ("1", "G.1", LineSubtypeCodes.Detail, ""), ("2", "G.1", LineSubtypeCodes.Detail, ""),
                    ("I", "G", LineSubtypeCodes.Information, AllMissing),
                ],
                invoice.Lines.Select(l => (l.Id, l.ParentLineId, l.SubtypeCode, Missing(l))));

            // The heading lines are no sales. Rebuilding the invoice changes nothing.
            Assert.Equal(TwoLineModel().Totals, invoice.Totals);
            Assert.Equal(invoice, InvoiceCalculator.Calculate(invoice));
            Assert.Equal(invoice.Totals, InvoiceCalculator.Trace(invoice).Calculated?.Totals);
            Assert.Empty(CiiWriter.Preview(invoice, release).Findings);

            var edited = CiiWriter.ToBytes(invoice with { BuyerReference = "Edited" }, release);
            Assert.Equal(XmlCanonical.Lines(Bytes(WithGroups(release, settlement, "Edited"))), XmlCanonical.Lines(edited));
            Assert.Equal(invoice with { BuyerReference = "Edited" }, ReadBoth(edited).Invoice);
            var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
            Assert.True(verdict.IsValid, verdict.ToString());
        }
    }

    [Theory]
    [InlineData("Quantity", "SpecifiedLineTradeDelivery", "BilledQuantity (BT-129) is missing.")]
    [InlineData("NetPrice", "SpecifiedLineTradeAgreement", "NetPriceProductTradePrice (BT-146) is missing.")]
    [InlineData("NetAmount", "SpecifiedTradeSettlementLineMonetarySummation", "LineTotalAmount (BT-131) is missing.")]
    [InlineData("VatCategoryCode", "ApplicableTradeTax", "SpecifiedLineTradeSettlement/ApplicableTradeTax (BG-30) is missing.")]
    public void Each_value_can_be_left_out_on_its_own_but_never_on_a_detail_line(string value, string element, string error)
    {
        var xml = TwoLines();
        Line(xml, 0).Descendants(s_ram + element).Single().Remove();
        var original = Bytes(xml);
        var document = InvoiceReader.Open(original);
        Assert.EndsWith(error, Assert.Throws<InvoiceReadException>(document.ReadInvoice).Message, StringComparison.Ordinal);
        Assert.Equal(original, document.Xml.ToArray());

        Subtype(xml, 0, LineSubtypeCodes.Detail);
        Assert.Throws<InvoiceReadException>(InvoiceReader.Open(Bytes(xml)).ReadInvoice);

        Subtype(xml, 0, LineSubtypeCodes.Group);
        var invoice = ReadBoth(Bytes(xml)).Invoice;
        Assert.Equal(value, Missing(invoice.Lines[0]));
        Assert.Equal(XmlCanonical.Lines(Bytes(xml)), XmlCanonical.Lines(CiiWriter.ToBytes(invoice)));

        Downgraded(xml);
        Assert.Throws<InvoiceReadException>(InvoiceReader.Open(Bytes(xml)).ReadInvoice);
    }

    [Fact]
    public void Partial_group_values_stay_and_a_tax_without_a_category_is_reported()
    {
        var xml = TwoLines();
        Subtype(xml, 0, LineSubtypeCodes.Group);
        Subtype(xml, 1, LineSubtypeCodes.Group);
        foreach (var line in new[] { Line(xml, 0), Line(xml, 1) })
        {
            var net = line.Descendants(s_ram + "NetPriceProductTradePrice").Single();
            net.ReplaceWith(new XElement(s_ram + "GrossPriceProductTradePrice", new XElement(s_ram + "ChargeAmount", "120.00"),
                new XElement(s_ram + "BasisQuantity", new XAttribute("unitCode", "C62"), "2")));
            line.Descendants(s_ram + "BilledQuantity").Single().Attribute("unitCode")!.Remove();
            line.Descendants(s_ram + "ApplicableTradeTax").Single().Element(s_ram + "CategoryCode")!.Remove();
        }

        var bare = Line(xml, 1).Descendants(s_ram + "ApplicableTradeTax").Single();
        bare.Element(s_ram + "RateApplicablePercent")!.Remove();
        bare.Add(new XElement(s_ram + "DueDateTypeCode", "5"));

        var report = ReadBoth(Bytes(xml));
        Assert.Equal([(ImportEffect.Omitted, "Lines[1]", "TypeCode[1]"), (ImportEffect.Omitted, "Lines[1]", "DueDateTypeCode[1]")],
            report.Findings.Select(f => (f.Effect, f.Field!.Path, f.SourcePath.Split('/')[^1])));
        var lines = report.Invoice.Lines;
        Assert.All(lines, l => Assert.Equal("NetPrice VatCategoryCode", Missing(l)));
        Assert.Equal((120m, 2m, "C62", null, 19m), (lines[0].Price.GrossPrice, lines[0].Price.BaseQuantity, lines[0].Price.BaseQuantityUnitCode, lines[0].UnitCode, lines[0].VatRate));
        Assert.Empty(CiiWriter.Preview(report.Invoice).Findings);
        // A missing price is not a price of zero, so there is nothing to check it against.
        Assert.All(lines, l => Assert.DoesNotContain(FacturXPricing.VerifyPrices(l), i => i.RuleId is null));

        var blank = Parse(Bytes(xml));
        Line(blank, 0).Descendants(s_ram + "ApplicableTradeTax").Single().Element(s_ram + "TypeCode")!.AddAfterSelf(new XElement(s_ram + "CategoryCode"));
        Assert.Equal(report.Invoice, ReadBoth(Bytes(blank)).Invoice);

        bare.Remove();
        Assert.Equal(XmlCanonical.Lines(Bytes(xml)), XmlCanonical.Lines(CiiWriter.ToBytes(report.Invoice)));
    }

    [Fact]
    public void A_missing_value_needs_a_heading_and_takes_its_details_along()
    {
        var invoice = ReadBoth(Bytes(WithGroups(FacturXRelease.V110, settlement: true))).Invoice;
        var group = invoice.Lines[0];
        (InvoiceLine Line, string[] Paths)[] cases =
        [
            (group with { UnitCode = "C62" }, ["UnitCode"]),
            (group with { Price = new() { NetPrice = null, BaseQuantity = 1m, NetPriceVat = new() } }, ["Price.NetPriceVat", "Price.BaseQuantity"]),
            (group with { SubtypeCode = null }, ["Quantity", "Price.NetPrice", "NetAmount", "VatCategoryCode"]),
            (group with { SubtypeCode = LineSubtypeCodes.Detail }, ["Quantity", "Price.NetPrice", "NetAmount", "VatCategoryCode"]),
        ];
        foreach (var (line, paths) in cases)
        {
            var changed = invoice with { Lines = [line, .. invoice.Lines.Skip(1)] };
            var preview = CiiWriter.Preview(changed, FacturXRelease.V110);
            Assert.Equal(paths.Select(p => "Lines[0]." + p), preview.Findings.Where(f => f.Effect == ExportEffect.InvalidInput).Select(f => f.Field.Path));
            Assert.Contains(paths[0], Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(changed, FacturXRelease.V110)).Message, StringComparison.Ordinal);
        }

        // A blank category is none.
        var blank = invoice with { Lines = [group with { VatCategoryCode = "" }, .. invoice.Lines.Skip(1)] };
        Assert.Equal(CiiWriter.ToBytes(invoice, FacturXRelease.V110), CiiWriter.ToBytes(blank, FacturXRelease.V110));
        Assert.Empty(InvoiceComparer.Compare(invoice, blank));
        var omitted = Assert.Single(CiiWriter.Preview(blank, FacturXRelease.V110).Findings);
        Assert.Equal((ExportEffect.Omitted, "Lines[0].VatCategoryCode"), (omitted.Effect, omitted.Field.Path));

        // Supplying a value is an addition, not a change from zero.
        var supplied = invoice with { Lines = [group with { Quantity = 0m }, .. invoice.Lines.Skip(1)] };
        var difference = Assert.Single(InvoiceComparer.Compare(invoice, ReadBoth(CiiWriter.ToBytes(supplied, FacturXRelease.V110)).Invoice));
        Assert.Equal((null, new InvoiceField("Lines[0].Quantity", "BT-129")), (difference.Before, difference.After));
    }

    [Fact]
    public void A_line_without_values_is_never_calculated_or_written_to_UBL()
    {
        var invoice = ReadBoth(Bytes(WithGroups(FacturXRelease.V110, settlement: true))).Invoice;
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.CalculateLineNetAmount(invoice.Lines[0]));
        Assert.Throws<ArgumentException>(() => FacturXPricing.CalculateEffectiveNetPrice(invoice.Lines[0] with { Quantity = 1m }));
        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(Bytes(WithGroups(FacturXRelease.V110, settlement: true))).AssessConversion().Status);

        // Turning the heading into a sale needs its values first. Only the net amount is calculated.
        var sale = invoice.Lines[0] with { SubtypeCode = LineSubtypeCodes.Detail };
        var changed = invoice with { Lines = [sale, .. invoice.Lines.Skip(1)] };
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(changed));
        Assert.Equal(["Lines[0].Quantity", "Lines[0].Price.NetPrice", "Lines[0].VatCategoryCode"], InvoiceCalculator.Trace(changed).MissingInputs.Select(f => f.Path));
        var unassigned = sale with { Quantity = 2m, Price = new() { NetPrice = 5m } };
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(invoice with { Lines = [unassigned, .. invoice.Lines.Skip(1)] }));
        sale = sale with { Quantity = 2m, Price = new() { NetPrice = 5m }, VatCategoryCode = "S", VatRate = 19m };
        sale = InvoiceCalculator.Calculate(invoice with { Lines = [sale, .. invoice.Lines.Skip(1)] }).Lines[0];
        Assert.Equal(10m, sale.NetAmount);

        // The checks use what a heading has and say nothing about the rest.
        var heading = invoice.Lines[0] with
        {
            Price = new() { NetPrice = 100m, NetPriceVat = new() { CategoryCode = "S", Rate = 19m, PriceIncludingVat = 119m } },
        };
        Assert.Empty(FacturXPricing.VerifyPrices(heading));
        Assert.Empty(FacturXPricing.VerifyPrices(heading with { VatCategoryCode = "" }));
        Assert.Empty(FacturXPricing.VerifyPrices(heading with { Price = heading.Price with { NetPriceVat = new() { PriceIncludingVat = 119m } } }));
        Assert.NotEmpty(FacturXPricing.VerifyPrices(heading with { Price = heading.Price with { NetPrice = 90m } }));
        InvoiceLine Rated(decimal rate, PriceVat vat) => heading with { VatRate = rate, Price = heading.Price with { NetPriceVat = vat } };
        Assert.Empty(FacturXPricing.VerifyPrices(Rated(19m, new() { PriceIncludingVat = 119m })));
        Assert.Equal("BR-FXEXT-26", Assert.Single(FacturXPricing.VerifyPrices(Rated(19m, new() { PriceIncludingVat = 150m }))).RuleId);
        Assert.Equal("BR-FXEXT-26", Assert.Single(FacturXPricing.VerifyPrices(Rated(7m, new() { CategoryCode = "S", Rate = 19m, PriceIncludingVat = 119m }))).RuleId);
        Assert.NotEmpty(FacturXPricing.VerifyPrices(heading with { Price = heading.Price with { NetPriceVat = new() { CategoryCode = "S", Rate = -5m, PriceIncludingVat = 95m } } }));
        Assert.Empty(FacturXPricing.VerifyPrices(invoice.Lines[0] with { Price = new() { NetPrice = null, EffectiveNetPrice = new() { Amount = 98.40m, BaseQuantity = 2m } } }));

        var plain = TwoLineModel();
        var line = plain.Lines[0];
        (InvoiceLine Line, string Path)[] cases =
        [
            (line with { Quantity = null, UnitCode = null }, "Quantity"),
            (line with { Price = line.Price with { NetPrice = null } }, "Price.NetPrice"),
            (line with { NetAmount = null }, "NetAmount"),
            (line with { VatCategoryCode = null }, "VatCategoryCode"),
            (line with { VatCategoryCode = " " }, "VatCategoryCode"),
        ];
        foreach (var (incomplete, path) in cases)
        {
            var target = plain with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier, Lines = [incomplete, plain.Lines[1]] };
            foreach (var findings in new[] { UblWriter.Preview(target).Findings, CiiWriter.Preview(target).Findings })
            {
                Assert.Contains(findings, f => f.Effect == ExportEffect.InvalidInput && f.Field.Path == "Lines[0]." + path);
            }

            Assert.Contains(path, Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(target)).Message, StringComparison.Ordinal);
            Assert.Contains(path, Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(target)).Message, StringComparison.Ordinal);
        }
    }

    private static XElement Line(XElement xml, int index) => xml.Descendants(s_ram + "IncludedSupplyChainTradeLineItem").ElementAt(index);

    private static void Subtype(XElement xml, int index, string code)
    {
        var document = Line(xml, index).Element(s_ram + "AssociatedDocumentLineDocument")!;
        document.Element(s_ram + "LineStatusReasonCode")?.Remove();
        document.Element(s_ram + "LineID")!.AddAfterSelf(new XElement(s_ram + "LineStatusReasonCode", code));
    }

    private static XElement WithGroups(FacturXRelease release, bool settlement, string? buyerReference = null)
    {
        var model = TwoLineModel();
        var details = model.Lines.Select(l => l with { ParentLineId = "G.1", SubtypeCode = LineSubtypeCodes.Detail }).ToArray();
        var xml = Parse(CiiWriter.ToBytes(model with { Lines = [.. details], BuyerReference = buyerReference ?? model.BuyerReference }, release));
        var amount = details.Sum(l => l.NetAmount)!.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        Line(xml, 0).AddBeforeSelf(Heading("G", null, LineSubtypeCodes.Group, settlement ? [] : null),
            Heading("G.1", "G", LineSubtypeCodes.Group, settlement
                ? [new XElement(s_ram + "SpecifiedTradeSettlementLineMonetarySummation", new XElement(s_ram + "LineTotalAmount", amount))] : null));
        Line(xml, 3).AddAfterSelf(Heading("I", "G", LineSubtypeCodes.Information, release == FacturXRelease.V110 ? null : []));
        if (release == FacturXRelease.V110)
        {
            // An empty settlement carries nothing. The 1.10 writer leaves it out.
            Line(xml, 0).Element(s_ram + "SpecifiedLineTradeSettlement")?.Remove();
        }

        return xml;
    }

    private static XElement Heading(string id, string? parent, string subtype, XElement[]? settlement) => new(s_ram + "IncludedSupplyChainTradeLineItem",
        new XElement(s_ram + "AssociatedDocumentLineDocument", new XElement(s_ram + "LineID", id),
            parent is null ? null : new XElement(s_ram + "ParentLineID", parent), new XElement(s_ram + "LineStatusReasonCode", subtype)),
        new XElement(s_ram + "SpecifiedTradeProduct", new XElement(s_ram + "Name", "Heading " + id)),
        settlement is null ? null : new XElement(s_ram + "SpecifiedLineTradeSettlement", settlement));
}
