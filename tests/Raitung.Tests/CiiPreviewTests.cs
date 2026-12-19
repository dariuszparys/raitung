using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

public sealed class CiiPreviewTests
{
    [Theory]
    [MemberData(nameof(TestInvoices.GeneratedNames), MemberType = typeof(TestInvoices))]
    public void The_generated_invoices_and_credit_note_have_no_changes(string name)
    {
        var model = TestInvoices.Generated[name]();
        Lossless(model, FacturXRelease.V1092);
        Lossless(model, FacturXRelease.V110);
        Assert.Equal(CiiWriter.Preview(model, FacturXRelease.V1092), CiiWriter.Preview(model));
        Assert.Equal(CiiWriter.ToBytes(model, FacturXRelease.V1092), CiiWriter.ToBytes(model));
    }

    [Fact]
    public void Extensions_and_discount_without_gross_are_reported_before_the_first_exception()
    {
        var original = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        var line = original.Lines[0];
        var sub = new SubInvoiceLine { Id = "a", Item = line.Item, VatCategoryCode = line.VatCategoryCode };
        var extensions = original with
        {
            Lines = [line with { SubLines = [sub, sub with { Id = "b" }] }],
            ThirdPartyPayments = [new ThirdPartyPayment { Amount = 3m }, new ThirdPartyPayment { Amount = 4m }],
        };
        var report = Blocked(extensions);
        for (var i = 0; i < 2; i++)
        {
            Expect(report, ExportEffect.RejectedByWriter, $"Lines[0].SubLines[{i}]", "BG-DEX-01");
            Expect(report, ExportEffect.RejectedByWriter, $"ThirdPartyPayments[{i}]", "BG-DEX-09");
        }

        var discounted = line with { Price = line.Price with { PriceDiscount = 0m } };
        var candidate = original with { Lines = [discounted, discounted with { Id = "2", Price = line.Price with { PriceDiscount = 1m } }] };
        var discounts = Blocked(candidate);
        Expect(discounts, ExportEffect.RejectedByWriter, "Lines[0].Price.PriceDiscount", "BT-147");
        Expect(discounts, ExportEffect.RejectedByWriter, "Lines[1].Price.PriceDiscount", "BT-147");
        Assert.Null(candidate.Lines[1].Price.GrossPrice);
        Assert.Equal(1m, candidate.Lines[1].Price.PriceDiscount);
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Minimum_distinguishes_written_but_unsupported_lines_from_omitted_totals(FacturXRelease release)
    {
        var original = TestInvoices.Full();
        var model = original with { SpecificationIdentifier = InvoiceProfiles.Minimum.SpecificationIdentifier };
        var xml = CiiWriter.ToBytes(model, release);
        var validation = CiiSchemaValidator.Validate(xml, release);
        Assert.False(validation.IsValid);
        var preview = CiiWriter.Preview(model, release);
        Assert.Equal(model.SpecificationIdentifier, preview.SpecificationIdentifier);
        Assert.Equal(release, preview.FacturXRelease);
        Assert.False(preview.HasWriteBlocker);
        var returned = CiiReader.Read(xml);
        for (var i = 0; i < model.Lines.Count; i++)
        {
            Expect(preview, ExportEffect.UnsupportedByProfile, $"Lines[{i}]", "BG-25");
            Assert.Equal(model.Lines[i], returned.Lines[i]);
        }

        Expect(preview, ExportEffect.Omitted, "Totals.LineNetTotal", "BT-106");
        Expect(preview, ExportEffect.Omitted, "Totals.AllowanceTotal", "BT-107");
        Expect(preview, ExportEffect.Omitted, "Totals.ChargeTotal", "BT-108");
        var differences = InvoiceComparer.Compare(model, returned);
        Assert.Equal(3, differences.Count);
        Assert.All(differences, d => Assert.Contains(preview.Findings, f => f.Effect == ExportEffect.Omitted && f.Field == d.Before));
        Assert.Equal(xml, CiiWriter.ToBytes(model, release));
        Assert.Equal(validation, CiiSchemaValidator.Validate(xml, release));
        Assert.Equal(InvoiceProfiles.En16931.SpecificationIdentifier, original.SpecificationIdentifier);
        Lossless(TestInvoices.Minimum(), release);
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void A_schema_restriction_can_leave_the_entire_model_intact(FacturXRelease release)
    {
        var sample = TestInvoices.Simple();
        var basic = sample with { SpecificationIdentifier = InvoiceProfiles.Basic.SpecificationIdentifier };
        var xml = CiiWriter.ToBytes(basic, release);
        Assert.False(CiiSchemaValidator.Validate(xml, release).IsValid);
        Assert.Empty(InvoiceComparer.Compare(basic, CiiReader.Read(xml)));
        var preview = CiiWriter.Preview(basic, release);
        Expect(preview, ExportEffect.UnsupportedByProfile, "Seller.Contact", "BG-6");
        Assert.All(preview.Findings, f => Assert.Equal(ExportEffect.UnsupportedByProfile, f.Effect));
        var permitted = basic with { Seller = basic.Seller with { Contact = null } };
        Lossless(permitted, release);
        var withoutLines = permitted with { SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier };
        Assert.False(CiiSchemaValidator.Validate(CiiWriter.ToBytes(withoutLines, release), release).IsValid);
        Expect(CiiWriter.Preview(withoutLines, release), ExportEffect.UnsupportedByProfile, "Lines[0]", "BG-25");
        Lossless(withoutLines with { Lines = [] }, release);
    }

    [Fact]
    public void Extended_features_use_the_selected_release_and_the_target_profile()
    {
        var variations = TestInvoices.PriceDecrease();
        var older = Blocked(variations);
        Expect(older, ExportEffect.RejectedByWriter, "Lines[0].Price.NetPriceVariations[1].TypeCode", "BT-X-618");
        Expect(older, ExportEffect.UnsupportedByProfile, "Lines[0].Price.GrossPriceVariations[0].TypeCode", "BT-X-617");
        var narrow = variations with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier };
        Expect(Blocked(narrow, FacturXRelease.V110), ExportEffect.RejectedByWriter, "Lines[0].Price.GrossPriceVariations[0].TypeCode", "BT-X-617");
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiWriter.Preview(variations, (FacturXRelease)42));
        Assert.Throws<ArgumentOutOfRangeException>(() => CiiWriter.ToBytes(variations, (FacturXRelease)42));
        foreach (var build in TestInvoices.Pricing.Values)
        {
            Lossless(build(), FacturXRelease.V110);
        }

        Lossless(TestInvoices.BothReleases(), FacturXRelease.V1092);
        Lossless(XRechnungInvoice.Prepare(TestInvoices.Simple()), FacturXRelease.V110);
    }

    [Fact]
    public void Reordered_identifiers_and_a_simple_applied_discount_return_in_another_slot()
    {
        var sample = TestInvoices.Extended();
        var line = sample.Lines[0];
        var model = sample with
        {
            Seller = sample.Seller with { Identifiers = [new Identifier("G", "0088"), new Identifier("Local")] },
            Lines = [line with { Price = line.Price with { GrossPrice = 105m, Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 5m }] } }],
        };
        var xml = CiiWriter.ToBytes(model);
        Assert.True(CiiSchemaValidator.Validate(xml).IsValid);
        var result = CiiReader.Read(xml);
        var preview = CiiWriter.Preview(model);
        Assert.All(preview.Findings, f => Assert.Equal(ExportEffect.Normalized, f.Effect));
        Expect(preview, ExportEffect.Normalized, "Seller.Identifiers[0]", "BT-29", "Seller.Identifiers[1]");
        Expect(preview, ExportEffect.Normalized, "Seller.Identifiers[1]", "BT-29", "Seller.Identifiers[0]");
        Expect(preview, ExportEffect.Normalized, "Lines[0].Price.Adjustments[0].Amount", "BT-147", "Lines[0].Price.PriceDiscount");
        Assert.Equal(model.Seller.Identifiers[0], result.Seller.Identifiers[1]);
        Assert.Equal(5m, result.Lines[0].Price.PriceDiscount);
        Assert.Contains(InvoiceComparer.Compare(model, result), d => d.After?.Path == "Lines[0].Price.PriceDiscount");
        Assert.Equal(preview, CiiWriter.Preview(model));
    }

    [Fact]
    public void Orphan_values_are_omitted_and_inconsistent_input_can_stop_the_writer()
    {
        var sample = TestInvoices.Simple();
        var model = sample with
        {
            VatBreakdown = [], VatPointDate = sample.IssueDate, VatPointDateCode = "5",
            PaymentInstructions = new PaymentInstructions { TypeText = "No code" },
        };
        var preview = CiiWriter.Preview(model);
        var differences = InvoiceComparer.Compare(model, CiiReader.Read(CiiWriter.ToBytes(model)));
        Assert.Equal(3, differences.Count);
        Assert.All(differences, d => Assert.Contains(preview.Findings, f => f.Field == d.Before && f.Effect == ExportEffect.Omitted));
        var broken = sample with
        {
            PaymentInstructions = TestInvoices.SepaTransfer with { TypeCode = null },
            Totals = sample.Totals with { LineNetTotal = null, VatTotalInAccountingCurrency = 2m },
            Charges = [new DocumentAllowanceCharge { Amount = 3m, VatRate = 19m }],
        };
        var report = Blocked(broken);
        Expect(report, ExportEffect.InvalidInput, "PaymentInstructions.TypeCode", "BT-81");
        Expect(report, ExportEffect.InvalidInput, "Totals.LineNetTotal", "BT-106");
        Expect(report, ExportEffect.InvalidInput, "VatAccountingCurrencyCode", "BT-6");
        Expect(report, ExportEffect.InvalidInput, "Charges[0].VatCategoryCode", "BT-102");
    }

    [Fact]
    public void Unknown_identifiers_do_not_claim_profile_coverage()
    {
        var model = TestInvoices.Simple() with { SpecificationIdentifier = "urn:example:custom" };
        var preview = CiiWriter.Preview(model);
        Expect(preview, ExportEffect.Unassessed, "SpecificationIdentifier", "BT-24");
        Assert.False(preview.HasWriteBlocker);
        Assert.Empty(InvoiceComparer.Compare(model, CiiReader.Read(CiiWriter.ToBytes(model))));
    }

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void XRechnung_D16B_only_carries_one_preceding_invoice_in_its_schema(FacturXRelease release)
    {
        var sample = TestInvoices.CreditNote();
        var original = sample with
        {
            PrecedingInvoices = [sample.PrecedingInvoices[0], new PrecedingInvoiceReference { Number = "B" }, new PrecedingInvoiceReference { Number = "C" }],
        };
        Lossless(original, release);
        var target = XRechnungInvoice.Prepare(original);
        var xml = CiiWriter.ToBytes(target, release);
        var preview = CiiWriter.Preview(target, release);
        Assert.False(preview.HasWriteBlocker);
        Assert.Equal(2, preview.Findings.Count);
        Expect(preview, ExportEffect.UnsupportedByProfile, "PrecedingInvoices[1]", "BG-3");
        Expect(preview, ExportEffect.UnsupportedByProfile, "PrecedingInvoices[2]", "BG-3");
        Assert.False(CiiSchemaValidator.Validate(xml, release).IsValid);
        Assert.Empty(InvoiceComparer.Compare(target, CiiReader.Read(xml)));
        Lossless(XRechnungInvoice.Prepare(sample), release);
    }

    [Fact]
    public void The_writer_omits_blank_delivery_identifiers_and_skips_empty_references_before_counting()
    {
        var model = XRechnungInvoice.Prepare(TestInvoices.Simple()) with
        {
            Delivery = new Delivery { LocationIdentifier = new Identifier(" ") },
            PrecedingInvoices = [new PrecedingInvoiceReference(), new PrecedingInvoiceReference { Number = "A" }],
        };
        var xml = CiiWriter.ToBytes(model);
        Assert.True(CiiSchemaValidator.Validate(xml).IsValid);
        var report = CiiWriter.Preview(model);
        Expect(report, ExportEffect.Omitted, "Delivery.LocationIdentifier", "BT-71");
        Assert.DoesNotContain(report.Findings, f => f.Effect == ExportEffect.UnsupportedByProfile);
        var result = CiiReader.Read(xml);
        Assert.Null(result.Delivery?.LocationIdentifier);
        Assert.Equal("A", Assert.Single(result.PrecedingInvoices).Number);
    }

    [Fact]
    public void Code_list_validation_remains_independent_of_the_preview()
    {
        var sample = TestInvoices.Simple();
        var model = sample with { Lines = [sample.Lines[0] with { UnitCode = "HOUR" }] };
        var xml = CiiWriter.ToBytes(model, FacturXRelease.V110);
        var validation = CiiSchemaValidator.Validate(xml, FacturXRelease.V110);
        Assert.False(validation.IsValid);
        Assert.True(CiiSchemaValidator.Validate(CiiWriter.ToBytes(model)).IsValid);
        Assert.Empty(CiiWriter.Preview(model, FacturXRelease.V110).Findings);
        Assert.Empty(InvoiceComparer.Compare(model, CiiReader.Read(xml)));
        Assert.Equal(validation, CiiSchemaValidator.Validate(xml, FacturXRelease.V110));
    }

    [Fact]
    public void Malformed_extended_price_details_and_charges_retain_their_occurrences()
    {
        var sample = TestInvoices.Adjustments();
        var line = sample.Lines[0];
        var price = line.Price;
        var variation = new NetPriceVariation { TypeCode = PriceTypeCodes.OldPrice, Amount = 50m };
        var model = sample with
        {
            Lines = [line with
            {
                Price = price with
                {
                    PriceDiscount = 4m,
                    NetPriceVariations = [variation, variation with { TypeCode = "unknown" }, variation with { BaseQuantityUnitCode = "HUR" }],
                },
                Charges = [line.Charges[0] with { ReasonCode = "AA" }],
            }],
            LogisticsServiceCharges = [sample.LogisticsServiceCharges[0] with { Taxes = [] }],
        };
        var findings = Blocked(model, FacturXRelease.V110);
        Expect(findings, ExportEffect.InvalidInput, "Lines[0].Price.PriceDiscount", "BT-147");
        Expect(findings, ExportEffect.InvalidInput, "Lines[0].Price.NetPriceVariations[1].TypeCode", "BT-X-618");
        Expect(findings, ExportEffect.InvalidInput, "Lines[0].Price.NetPriceVariations[2].TypeCode", "BT-X-618");
        Expect(findings, ExportEffect.InvalidInput, "Lines[0].Price.NetPriceVariations[2].BaseQuantityUnitCode", "BT-150");
        Expect(findings, ExportEffect.InvalidInput, "Lines[0].Charges[0].NonVatTaxCode", "BT-193");
        Expect(findings, ExportEffect.InvalidInput, "LogisticsServiceCharges[0].Taxes", "BT-X-273-00");
        Assert.All(findings.Findings, f => Assert.Equal(ExportEffect.InvalidInput, f.Effect));
    }

    private static void Lossless(Invoice model, FacturXRelease release)
    {
        var xml = CiiWriter.ToBytes(model, release);
        Assert.True(CiiSchemaValidator.Validate(xml, release).IsValid);
        Assert.Empty(CiiWriter.Preview(model, release).Findings);
        Assert.Empty(InvoiceComparer.Compare(model, CiiReader.Read(xml)));
        Assert.Equal(xml, CiiWriter.ToBytes(model, release));
    }

    private static InvoiceExportReport Blocked(Invoice model, FacturXRelease release = FacturXRelease.V1092)
    {
        var before = Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(model, release));
        var preview = CiiWriter.Preview(model, release);
        Assert.True(preview.HasWriteBlocker);
        using var output = new MemoryStream();
        var after = Assert.Throws<InvalidOperationException>(() => CiiWriter.Write(model, output, release));
        Assert.Equal(before.Message, after.Message);
        Assert.Equal(0, output.Length);
        return preview;
    }

    private static void Expect(InvoiceExportReport report, ExportEffect effect, string path, string? term, string? target = null) =>
        Assert.Contains(report.Findings, f => f.Effect == effect && f.Field == new InvoiceField(path, term)
            && f.TargetField == (target is null ? null : new InvoiceField(target, term)));
}
