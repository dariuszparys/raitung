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

public sealed class LinePricingTests
{
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_cbc = UblNamespaces.Cbc;

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void The_original_gross_basis_survives_as_evidence_even_when_the_reader_cannot_represent_it(FacturXRelease release)
    {
        foreach (var extended in new[] { false, true })
        {
            var invoice = Example();
            if (extended)
            {
                invoice = invoice with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
            }

            var source = Parse(CiiWriter.ToBytes(invoice, release));
            source.Descendants(s_ram + "BasisQuantity").First().Value = "2";
            var bytes = Bytes(source);
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release });
            Assert.True(validator.Validate(bytes).IsValid);
            var document = InvoiceReader.Open(bytes);

            var finding = Assert.Single(document.CheckLinePricing());

            Assert.Equal(LinePricingKind.ConflictingBasis, finding.Kind);
            Assert.Equal(new InvoiceField("Lines[0].Price.BaseQuantity", "BT-149"), finding.Field);
            Assert.True(finding.LineNumber > 0 && finding.LinePosition > 0);
            Assert.Equal(bytes, document.Xml.ToArray());
            if (extended)
            {
                Assert.Throws<InvoiceReadException>(() => document.ReadInvoice());
            }
            else
            {
                var report = document.ReadWithReport();
                Assert.Contains(report.Findings, f => f.Effect == ImportEffect.Changed && f.Field?.Term == "BT-149");
                Assert.Equal(1m, report.Invoice.Lines[0].Price.BaseQuantity);
                Assert.Empty(FacturXPricing.VerifyPrices(report.Invoice.Lines[0]));
                Assert.Empty(InvoiceReader.Open(CiiWriter.ToBytes(report.Invoice, release)).CheckLinePricing());
            }
        }
    }

    [Fact]
    public void A_gross_only_basis_would_be_copied_to_the_applied_net_price()
    {
        var source = Parse(CiiWriter.ToBytes(Example()));
        source.Descendants(s_ram + "BasisQuantity").Last().Remove();
        var document = InvoiceReader.Open(Bytes(source));

        Assert.Equal(LinePricingKind.OneSidedBasis, Assert.Single(document.CheckLinePricing()).Kind);
        Assert.Empty(InvoiceReader.Open(CiiWriter.ToBytes(document.ReadInvoice())).CheckLinePricing());
    }

    [Fact]
    public void A_one_sided_basis_does_not_hide_an_independent_amount_discrepancy()
    {
        foreach (var grossOnly in new[] { false, true })
        {
            var source = Parse(CiiWriter.ToBytes(Example()));
            var bases = source.Descendants(s_ram + "BasisQuantity").ToArray();
            bases[grossOnly ? 1 : 0].Remove();
            bases[grossOnly ? 0 : 1].Value = "2";
            var findings = InvoiceReader.Open(Bytes(source)).CheckLinePricing();

            Assert.Equal([LinePricingKind.OneSidedBasis, LinePricingKind.InconsistentLineAmount], findings.Select(f => f.Kind));
            Assert.Equal(99m, findings[1].CalculatedAmount);
            Assert.Equal(198m, findings[1].StoredAmount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Offsetting_quantity_changes_are_located_on_each_original_line(bool ubl)
    {
        var invoice = Example();
        var line = invoice.Lines[0];
        var pair = InvoiceCalculator.Calculate(invoice with { Lines = [line, line with { Id = "2" }] });
        var source = Parse(ubl ? UblWriter.ToBytes(pair) : CiiWriter.ToBytes(pair));
        var quantities = source.Descendants(ubl ? s_cbc + "InvoicedQuantity" : s_ram + "BilledQuantity").ToArray();
        quantities[0].Value = "21";
        quantities[1].Value = "19";
        var document = InvoiceReader.Open(Bytes(source));
        var read = document.ReadInvoice();

        var findings = document.CheckLinePricing();

        Assert.Equal(read.Totals, InvoiceCalculator.Calculate(read).Totals);
        Assert.Equal([0, 1], findings.Select(f => f.LineIndex));
        Assert.Equal([207.90m, 188.10m], findings.Select(f => f.CalculatedAmount));
        Assert.All(findings, finding =>
        {
            Assert.Equal(LinePricingKind.InconsistentLineAmount, finding.Kind);
            Assert.Equal(198m, finding.StoredAmount);
            Assert.Equal("BT-131", finding.Field.Term);
            Assert.DoesNotContain("198", finding.ToString(), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Zero_wrong_units_and_unreliable_inputs_have_distinct_results(bool ubl)
    {
        var source = Parse(ubl ? UblWriter.ToBytes(Example()) : CiiWriter.ToBytes(Example()));
        var basis = source.Descendants(ubl ? s_cbc + "BaseQuantity" : s_ram + "BasisQuantity").Last();
        basis.Value = "0";
        Check(LinePricingKind.NonPositiveBasis);
        basis.Value = "1";
        basis.SetAttributeValue("unitCode", "KGM");
        Check(LinePricingKind.IncompatibleUnit);
        basis.SetAttributeValue("unitCode", "H87");
        basis.Value = "1.00000000000000000000000000001";
        Check(LinePricingKind.InsufficientEvidence);
        basis.Value = "1";
        basis.AddAfterSelf(new XElement(basis));
        Check(LinePricingKind.InsufficientEvidence);

        void Check(LinePricingKind kind)
        {
            var finding = Assert.Single(InvoiceReader.Open(Bytes(source)).CheckLinePricing());
            Assert.Equal(kind, finding.Kind);
            Assert.Null(finding.CalculatedAmount);
            Assert.NotEmpty(finding.Reason);
        }
    }

    [Fact]
    public void Fractional_bases_round_the_price_product_before_the_stated_line_adjustments()
    {
        var invoice = Example();
        var line = invoice.Lines[0] with
        {
            Quantity = 1.5m,
            Price = new PriceDetails { NetPrice = 1.005m, BaseQuantity = 0.5m, BaseQuantityUnitCode = "H87" },
            Allowances = [new LineAllowanceCharge { Amount = 0.30m, ReasonCode = "95" }],
            Charges = [new LineAllowanceCharge { Amount = 0.10m, ReasonCode = "PC" }],
        };
        var calculated = InvoiceCalculator.Calculate(invoice with { Lines = [line] });

        Assert.Equal(2.82m, calculated.Lines[0].NetAmount);
        Assert.Empty(InvoiceReader.Open(CiiWriter.ToBytes(calculated)).CheckLinePricing());
        Assert.Empty(InvoiceReader.Open(UblWriter.ToBytes(calculated)).CheckLinePricing());
        Assert.Empty(InvoiceReader.Open(Fixtures.Read("ubl/credit-note.xml")).CheckLinePricing());
    }

    [Fact]
    public void An_XRechnung_basis_conflict_is_found_before_a_rewrite_can_hide_BR_TMP_3()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = XRechnungInvoice.Prepare(Example() with { BuyerReference = LeitwegId.Create("04011000", "12345") });
        var source = Parse(CiiWriter.ToBytes(invoice));
        source.Descendants(s_ram + "BasisQuantity").First().Value = "2";
        var document = InvoiceReader.Open(Bytes(source));
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

        Assert.Equal(LinePricingKind.ConflictingBasis, Assert.Single(document.CheckLinePricing()).Kind);
        Assert.Contains(validator.Validate(document.Xml.ToArray()).Errors, issue => issue.RuleId == "BR-TMP-3");
        Assert.True(validator.Validate(CiiWriter.ToBytes(document.ReadInvoice())).IsValid);
    }

    [Fact]
    public void Applied_prices_ignore_historical_variations_and_non_detail_lines()
    {
        var invoice = Example() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
        var line = invoice.Lines[0];
        var price = line.Price with
        {
            NetPriceVariations = [new NetPriceVariation { Amount = 42m, TypeCode = PriceTypeCodes.OldPrice }],
        };
        var group = line with { Id = "2", SubtypeCode = LineSubtypeCodes.Group, NetAmount = 999m };
        var stored = invoice with { Lines = [line with { Price = price }, group] };
        var source = Parse(CiiWriter.ToBytes(stored, FacturXRelease.V110));
        var variation = source.Descendants(s_ram + "NetPriceProductTradePrice").First(e => e.Element(s_ram + "TypeCode") is not null);
        variation.Remove();
        source.Descendants(s_ram + "NetPriceProductTradePrice").First().AddBeforeSelf(variation);

        Assert.Empty(InvoiceReader.Open(Bytes(source)).CheckLinePricing());
    }

    [Fact]
    public void A_missing_basis_unit_or_a_lost_UBL_price_digit_cannot_establish_a_line_error()
    {
        var source = Parse(CiiWriter.ToBytes(Example()));
        source.Descendants(s_ram + "BasisQuantity").First().Attribute("unitCode")!.Remove();
        var unknown = Assert.Single(InvoiceReader.Open(Bytes(source)).CheckLinePricing());

        Assert.Equal(LinePricingKind.InsufficientEvidence, unknown.Kind);
        Assert.Contains("unit", unknown.Reason, StringComparison.Ordinal);

        source = Parse(UblWriter.ToBytes(Example()));
        source.Descendants(s_cbc + "PriceAmount").Single().Value = "9.90000000000000000000000000001";
        Assert.Equal(LinePricingKind.InsufficientEvidence, Assert.Single(InvoiceReader.Open(Bytes(source)).CheckLinePricing()).Kind);
    }

    [Fact]
    public void A_line_with_a_possible_inclusive_calculation_does_not_get_a_guessed_net_correction()
    {
        var invoice = Example() with { SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier };
        var line = invoice.Lines[0];
        var stored = invoice with
        {
            Lines =
            [
                line with
                {
                    Price = line.Price with { NetPriceVat = new PriceVat { PriceIncludingVat = 11.78m } },
                    AmountIncludingVat = 235.60m, NetAmount = 197.98m,
                },
            ],
        };

        var finding = Assert.Single(InvoiceReader.Open(CiiWriter.ToBytes(stored, FacturXRelease.V110)).CheckLinePricing());
        Assert.Equal(LinePricingKind.InsufficientEvidence, finding.Kind);
        Assert.Null(finding.CalculatedAmount);
        Assert.Contains("VAT-inclusive", finding.Reason, StringComparison.Ordinal);
    }

    private static Invoice Example()
    {
        var source = CiiReader.Read(Fixtures.Read("cii/simple.xml"));
        var line = source.Lines[0] with
        {
            Quantity = 20m, UnitCode = "H87",
            Price = new PriceDetails
            {
                NetPrice = 9.90m, GrossPrice = 9.90m, PriceDiscount = 0m, BaseQuantity = 1m, BaseQuantityUnitCode = "H87",
            },
        };
        return InvoiceCalculator.Calculate(source with { Lines = [line] });
    }

    private static XElement Parse(byte[] xml) => XElement.Parse(Encoding.UTF8.GetString(xml));

    private static byte[] Bytes(XElement xml) => Encoding.UTF8.GetBytes(xml.ToString());
}
