using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

public sealed class ExtendedPriceTests
{
    private const FacturXRelease Current = FacturXRelease.V110;
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    public static TheoryData<string> Samples => new(TestInvoices.Pricing.Keys);

    [Theory]
    [MemberData(nameof(Samples))]
    public void The_samples_round_trip_through_the_model_and_stream_in_1_10(string name)
    {
        var invoice = TestInvoices.Pricing[name]();
        var xml = CiiWriter.ToBytes(invoice, Current);
        using var output = new MemoryStream();
        CiiWriter.Write(invoice, output, Current);
        Assert.True(output.CanWrite);
        Assert.Equal(xml, output.ToArray());
        var report = CiiSchemaValidator.Validate(xml, Current);
        Assert.Empty(report.Issues);
        var read = CiiReader.Read(xml);
        Assert.Equal(invoice, read);
        Assert.Equal(xml, CiiWriter.ToBytes(read, Current));

        if (name == "price-both-releases")
        {
            Assert.Equal(xml, CiiWriter.ToBytes(invoice));
            Assert.Equal(xml, CiiWriter.ToBytes(invoice, FacturXRelease.V1092));
            Assert.True(CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).IsValid);
        }
        else
        {
            Assert.False(CiiSchemaValidator.Validate(xml, FacturXRelease.V1092).IsValid);
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(read));
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(read, FacturXRelease.V1092));
        }
    }

    [Fact]
    public void The_applied_price_can_be_anywhere_among_the_variations()
    {
        var invoice = TestInvoices.PriceDecrease();
        var xml = Document(invoice);
        var agreement = xml.Descendants(Ram + "SpecifiedLineTradeAgreement").Single();
        Assert.Equal(["GrossPriceProductTradePrice", "GrossPriceProductTradePrice", "GrossPriceProductTradePrice",
            "NetPriceProductTradePrice", "NetPriceProductTradePrice", "NetPriceProductTradePrice", "EffectiveNetProductTradePrice"],
            agreement.Elements().Select(element => element.Name.LocalName));
        var gross = agreement.Elements(Ram + "GrossPriceProductTradePrice").ToArray();
        var net = agreement.Elements(Ram + "NetPriceProductTradePrice").ToArray();
        Assert.Null(gross[0].Element(Ram + "TypeCode"));
        Assert.Null(net[0].Element(Ram + "TypeCode"));
        Assert.Equal("120.56780", gross[1].Element(Ram + "ChargeAmount")!.Value);
        gross[0].Remove();
        gross[2].AddAfterSelf(gross[0]);
        net[0].Remove();
        net[1].AddAfterSelf(net[0]);
        Assert.True(CiiSchemaValidator.Validate(Bytes(xml), Current).IsValid);
        Assert.Equal(invoice, CiiReader.Read(Bytes(xml)));

        // Tolerant reading also accepts out-of-order children, including a type after the amount.
        foreach (var group in agreement.Elements().ToArray())
        {
            group.ReplaceNodes(group.Elements().Reverse().ToArray());
        }

        xml.Root!.ReplaceNodes(xml.Root.Elements().Reverse().ToArray());
        Assert.Equal(invoice, CiiReader.Read(Bytes(xml)));
    }

    [Fact]
    public void Typed_groups_retain_their_own_adjustments_tax_and_bases_even_for_repeated_types()
    {
        var invoice = TestInvoices.OptionalPrices();
        var price = invoice.Lines[0].Price;
        var gross = price.GrossPriceVariations[0] with
        {
            PriceIncludingVat = 130.90m,
            BaseQuantity = 4m,
            BaseQuantityUnitCode = "HUR",
            Adjustments = TestInvoices.Adjustments().Lines[0].Price.Adjustments,
        };
        var net = price.NetPriceVariations[0] with
        {
            Vat = new PriceVat
            {
                PriceIncludingVat = -0.00500m, TaxAmount = -0.005m, CategoryCode = "E",
                ExemptionReasonCode = "VATEX-EU-79-C", ExemptionReason = "Exempt",
            },
            Amount = 0m,
        };
        price = price with
        {
            GrossPriceVariations = [gross, gross with { Amount = 10m }, price.GrossPriceVariations[0]],
            NetPriceVariations = [net, price.NetPriceVariations[0]],
        };
        var expected = WithPrice(price);
        var xml = CiiWriter.ToBytes(expected, Current);
        Assert.Empty(CiiSchemaValidator.Validate(xml, Current).Issues);
        Assert.Equal(expected, CiiReader.Read(xml));
        Assert.Null(CiiReader.Read(xml).Lines[0].Price.GrossPrice);
        Assert.Contains("115.01234567890123456789012345", Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
    }

    [Fact]
    public void The_writer_and_reader_never_repair_inconsistent_prices_or_calculated_totals()
    {
        var invoice = TestInvoices.Adjustments();
        var line = invoice.Lines[0];
        var price = line.Price with
        {
            GrossPriceIncludingVat = -1.34567890m,
            NetPriceVat = new PriceVat { PriceIncludingVat = 0m },
            EffectiveNetPrice = new EffectiveNetPrice { Amount = 98.123450m },
        };
        var supplied = invoice with
        {
            Lines = [line with { Price = price, AmountIncludingVat = -5.50m, NetAmount = 0m }],
            VatBreakdown = [invoice.VatBreakdown[0] with { TaxableAmountIncludingVat = -0.01m }],
        };
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var bytes = CiiWriter.ToBytes(supplied, Current);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Equal(supplied, CiiReader.Read(bytes));
            Assert.Equal(bytes, CiiWriter.ToBytes(supplied, Current));
            Assert.Contains("-1.34567890", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
            Assert.Contains("98.123450", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Exemption_codes_are_preserved_and_multiple_line_tax_assignments_are_explicitly_unsupported()
    {
        var invoice = TestInvoices.ExemptionGroups();
        const string code = "VATEX-EU-79-C";
        var supplied = invoice with
        {
            Lines = [invoice.Lines[0] with { VatExemptionReasonCode = code }, invoice.Lines[1]],
            Allowances = [invoice.Allowances[0] with { VatExemptionReasonCode = code }],
            Charges = [invoice.Charges[0] with { VatExemptionReasonCode = code }],
        };
        var xml = Document(supplied);
        Assert.Equal(supplied, CiiReader.Read(Bytes(xml)));
        var tax = xml.Descendants(Ram + "ApplicableTradeTax").First();
        tax.AddAfterSelf(new XElement(tax));
        Assert.Empty(CiiSchemaValidator.Validate(Bytes(xml), Current).Issues);
        Reject(xml, "BG-30");
    }

    [Fact]
    public void The_non_VAT_tax_list_is_a_token_at_each_adjustment_level()
    {
        var invoice = TestInvoices.Adjustments();
        var xml = Document(invoice);
        var lists = xml.Descendants(Ram + "ReasonCode").Attributes("listID").ToArray();
        Assert.Equal(3, lists.Length);
        foreach (var list in lists)
        {
            Assert.Equal("5153", list.Value);
            list.Value = " 5153 ";
        }

        Assert.Equal(invoice, CiiReader.Read(Bytes(xml)));
    }

    [Fact]
    public void A_lone_simple_discount_uses_the_established_BT_147_property()
    {
        var price = new PriceDetails { GrossPrice = 120m, PriceDiscount = 20m, NetPrice = 100m };
        var old = CiiWriter.ToBytes(WithPrice(price));
        var simple = price with { PriceDiscount = null, Adjustments = [new PriceAdjustment { IsCharge = false, Amount = 20m }] };
        Assert.Equal(old, CiiWriter.ToBytes(WithPrice(simple), Current));
        Assert.Equal(price, CiiReader.Read(old).Lines[0].Price);
    }

    [Theory]
    [InlineData("ChargeAmount")]
    [InlineData("ActualAmount")]
    [InlineData("CategoryTradeTax")]
    [InlineData("LineTotalAmount")]
    public void Repeated_D16B_fields_keep_their_legacy_mapping_but_are_singular_in_EXTENDED(string field)
    {
        var source = CiiWriter.ToBytes(XRechnungInvoices.Full());
        var d16b = XDocument.Load(new MemoryStream(source));
        Repeat(d16b);
        Assert.Empty(CiiSchemaValidator.Validate(Bytes(d16b)).Issues);
        Assert.Equal(CiiReader.Read(source), CiiReader.Read(Bytes(d16b)));

        var extended = Document(TestInvoices.Adjustments());
        Repeat(extended);
        Reject(extended, field);

        void Repeat(XDocument document)
        {
            var value = document.Descendants(Ram + field).First();
            value.AddAfterSelf(new XElement(value));
        }
    }

    [Fact]
    public void Recalculation_cannot_silently_discard_BT_X_629_on_a_profile_change()
    {
        var source = TestInvoices.Extended();
        var invoice = source with { VatBreakdown = [source.VatBreakdown[0] with { TaxableAmountIncludingVat = 1190m }] };
        var read = CiiReader.Read(CiiWriter.ToBytes(invoice, Current));
        Assert.Equal(invoice, InvoiceCalculator.Calculate(read));
        var narrower = read with { SpecificationIdentifier = InvoiceProfiles.En16931.SpecificationIdentifier };
        Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(narrower));
        var error = Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(narrower));
        Assert.Contains("BT-X-629", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GrossPriceProductTradePrice")]
    [InlineData("NetPriceProductTradePrice")]
    public void Duplicate_applied_groups_excess_groups_and_missing_amounts_cannot_be_read(string group)
    {
        var xml = Document(TestInvoices.PriceDecrease());
        var values = xml.Descendants(Ram + group).ToArray();
        values[2].Remove();
        values[1].Element(Ram + "TypeCode")!.Remove();
        Reject(xml, "applied");
        values[1].Remove();
        values[0].Element(Ram + "ChargeAmount")!.Remove();
        Reject(xml, "ChargeAmount");
        xml = Document(TestInvoices.PriceDecrease());
        var last = xml.Descendants(Ram + group).Last();
        last.AddAfterSelf(new XElement(last));
        Reject(xml, "three");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_type_is_never_an_applied_price(string text)
    {
        var xml = Document(TestInvoices.Extended());
        var net = xml.Descendants(Ram + "NetPriceProductTradePrice").Single();
        net.AddFirst(new XElement(Ram + "TypeCode", text));
        Reject(xml, "TypeCode");
        net.Element(Ram + "TypeCode")!.Value = PriceTypeCodes.OldPrice;
        Reject(xml, "BT-146");
    }

    [Fact]
    public void Ambiguous_bases_and_unsupported_children_are_explicit_read_failures()
    {
        var xml = Document(TestInvoices.Adjustments());
        var gross = xml.Descendants(Ram + "GrossPriceProductTradePrice").Single();
        var net = xml.Descendants(Ram + "NetPriceProductTradePrice").Single();
        var effective = xml.Descendants(Ram + "EffectiveNetProductTradePrice").Single();
        var basis = gross.Element(Ram + "BasisQuantity")!;
        basis.Value = "3";
        Reject(xml, "BT-149");
        basis.Value = "2";
        basis.Attribute("unitCode")!.Value = "DAY";
        Reject(xml, "BT-150");
        basis.Attribute("unitCode")!.Value = "HUR";
        foreach (var child in new[] { new XElement(Ram + "TypeCode", "AAL"), new XElement(Ram + "IncludedTradeTax"), new XElement(Ram + "AppliedTradeAllowanceCharge") })
        {
            effective.Add(child);
            Reject(xml, "price", StringComparison.OrdinalIgnoreCase);
            child.Remove();
        }

        net.Add(new XElement(Ram + "AppliedTradeAllowanceCharge"));
        Reject(xml, "BT-147");
        net.Element(Ram + "AppliedTradeAllowanceCharge")!.Remove();
        effective.AddAfterSelf(new XElement(effective));
        Reject(xml, "more than once");
    }

    [Theory]
    [InlineData("0.00000000000000000000000000001")]
    [InlineData("1.12345678901234567890123456789")]
    [InlineData("-79228162514264337593543950335.1")]
    public void A_nonrepresentable_decimal_is_rejected_instead_of_silently_rounded(string number)
    {
        var xml = Document(TestInvoices.Extended());
        var amount = xml.Descendants(Ram + "ChargeAmount").Single();
        amount.Value = number;
        Reject(xml, "decimal");
        amount.Value = "1.1234567890123456789012345678000";
        Assert.Equal(1.1234567890123456789012345678m, CiiReader.Read(Bytes(xml)).Lines[0].Price.NetPrice);
    }

    [Fact]
    public void Unsupported_combinations_fail_before_writing()
    {
        var price = TestInvoices.PriceDecrease().Lines[0].Price;
        var gross = price.GrossPriceVariations[0];
        var net = price.NetPriceVariations[0];
        Reject(price with { GrossPriceVariations = [gross, gross, gross] }, "BT-X-617");
        Reject(price with { NetPriceVariations = [net, net, net] }, "BT-X-618");
        Reject(price with { GrossPriceVariations = [gross with { TypeCode = "XYZ" }] }, "BT-X-617");
        Reject(price with { NetPriceVariations = [net with { TypeCode = " " }] }, "BT-X-618");
        Reject(price with { GrossPrice = null, GrossPriceIncludingVat = 1m }, "BT-X-621");
        Reject(price with { BaseQuantity = null }, "BT-149");
        Reject(price with { EffectiveNetPrice = new EffectiveNetPrice { Amount = 1m, BaseQuantityUnitCode = "HUR" } }, "BT-X-624");
        var adjusted = TestInvoices.Adjustments().Lines[0].Price;
        Reject(adjusted with { PriceDiscount = 1m }, "BT-147");
        Reject(adjusted with { GrossPrice = null, GrossPriceIncludingVat = null }, "BT-X-302");
        var charge = adjusted.Adjustments[^1];
        Reject(adjusted with { Adjustments = [charge with { ReasonCode = "PC" }] }, "BT-X-616");
        Reject(adjusted with { Adjustments = [charge with { IsCharge = false }] }, "BT-X-616");
    }

    [Fact]
    public void Optional_price_tax_and_each_new_term_are_guarded_on_their_own()
    {
        var invoice = TestInvoices.Extended();
        var line = invoice.Lines[0];
        var price = line.Price;
        var adjusted = TestInvoices.Adjustments();
        var oldVat = TestInvoices.BothReleases().Lines[0].Price.NetPriceVat!;
        foreach (var vat in new[] { oldVat with { Rate = null }, oldVat with { CategoryCode = null }, oldVat with { TaxAmount = null }, oldVat with { PriceIncludingVat = 119m } })
        {
            AssertDownlevel(WithPrice(price with { NetPriceVat = vat }));
        }

        AssertDownlevel(WithPrice(price with { GrossPrice = 100m, GrossPriceIncludingVat = 119m }));
        AssertDownlevel(WithPrice(price with { GrossPrice = 100m, Adjustments = adjusted.Lines[0].Price.Adjustments }));
        AssertDownlevel(WithPrice(price with { EffectiveNetPrice = new EffectiveNetPrice { Amount = 100m } }));
        AssertDownlevel(invoice with { Lines = [line with { Allowances = adjusted.Lines[0].Allowances }] });
        AssertDownlevel(invoice with { Lines = [line with { Charges = adjusted.Lines[0].Charges }] });
        AssertDownlevel(invoice with { Allowances = adjusted.Allowances });
        AssertDownlevel(invoice with { Charges = adjusted.Charges });
        AssertDownlevel(invoice with { VatBreakdown = adjusted.VatBreakdown });
        AssertDownlevel(invoice with { LogisticsServiceCharges = adjusted.LogisticsServiceCharges });

        static void AssertDownlevel(Invoice supplied)
        {
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(supplied));
            foreach (var profile in InvoiceProfiles.All.Where(profile => profile != InvoiceProfiles.Extended))
            {
                Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(supplied with { SpecificationIdentifier = profile.SpecificationIdentifier }, Current));
            }
        }
    }

    private static Invoice WithPrice(PriceDetails price)
    {
        var invoice = TestInvoices.Extended();
        return invoice with { Lines = [invoice.Lines[0] with { Price = price }] };
    }

    private static XDocument Document(Invoice invoice) => XDocument.Parse(Encoding.UTF8.GetString(CiiWriter.ToBytes(invoice, Current)));

    private static byte[] Bytes(XDocument document) => Encoding.UTF8.GetBytes(document.ToString());

    private static void Reject(XDocument xml, string term, StringComparison comparison = StringComparison.Ordinal)
    {
        var error = Assert.Throws<InvoiceReadException>(() => CiiReader.Read(Bytes(xml)));
        Assert.Contains(term, error.Message, comparison);
        Assert.True(Assert.Single(error.Issues).LineNumber > 0);
    }

    private static void Reject(PriceDetails price, string term)
    {
        using var stream = new MemoryStream();
        stream.Write("before"u8);
        var error = Assert.Throws<InvalidOperationException>(() => CiiWriter.Write(WithPrice(price), stream, Current));
        Assert.Contains(term, error.Message, StringComparison.Ordinal);
        Assert.Equal("before"u8.ToArray(), stream.ToArray());
        Assert.Equal(6, stream.Position);
        Assert.True(stream.CanWrite);
    }
}
