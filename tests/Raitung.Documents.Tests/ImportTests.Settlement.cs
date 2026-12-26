using System.Xml.Linq;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string SettlementPath = "/CrossIndustryInvoice[1]/SupplyChainTradeTransaction[1]/ApplicableHeaderTradeSettlement[1]";

    [Theory]
    [InlineData(FacturXRelease.V1092)]
    [InlineData(FacturXRelease.V110)]
    public void Extended_advance_payments_survive_an_unrelated_edit(FacturXRelease release)
    {
        var invoice = WithAdvances();
        var bytes = CiiWriter.ToBytes(invoice, release);
        Assert.Empty(CiiWriter.Preview(invoice, release).Findings);
        var report = ReadBoth(bytes);
        Assert.Empty(report.Findings);
        Assert.Empty(InvoiceComparer.Compare(invoice, report.Invoice));
        Assert.Equal(invoice.AdvancePayments, report.Invoice.AdvancePayments);

        var xml = Parse(bytes);
        xml.Descendants(s_ram + "BuyerReference").Single().Value = "Edited";
        var edited = CiiWriter.ToBytes(report.Invoice with { BuyerReference = "Edited" }, release);
        Assert.Equal(Raitung.Tests.XmlCanonical.Lines(Bytes(xml)), Raitung.Tests.XmlCanonical.Lines(edited));

        var calculated = InvoiceCalculator.Calculate(report.Invoice).Totals;
        Assert.Equal((300m, invoice.Totals.AmountDue), (calculated.PrepaidAmount, calculated.AmountDue));

        var verdict = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = release }).Validate(edited);
        Assert.True(verdict.IsValid, verdict.ToString());
    }

    [Fact]
    public void An_advance_payment_blocks_a_target_that_has_no_place_for_it()
    {
        var invoice = WithAdvances();
        InvoiceField[] fields = [new("AdvancePayments[0]", "BG-X-45"), new("AdvancePayments[1]", "BG-X-45"), new("AdvancePayments[2]", "BG-X-45")];
        foreach (var profile in new[] { InvoiceProfiles.En16931, InvoiceProfiles.XRechnung })
        {
            var other = invoice with { SpecificationIdentifier = profile.SpecificationIdentifier };
            Assert.Equal(fields, CiiWriter.Preview(other).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field));
            Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(other));
            Assert.Equal(fields, UblWriter.Preview(other).Findings.Where(f => f.Effect == ExportEffect.RejectedByWriter).Select(f => f.Field));
            Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(other));
        }

        Assert.Equal(ConversionStatus.Blocked, InvoiceReader.Open(CiiWriter.ToBytes(invoice)).AssessConversion().Status);

        // D16B lets an XRechnung carry the group, but the model keeps it in EXTENDED only.
        var xml = Parse(CiiWriter.ToBytes(invoice));
        xml.Descendants(s_ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(s_ram + "ID")!.Value = InvoiceProfiles.XRechnung.SpecificationIdentifier;
        var report = ReadBoth(Bytes(xml));
        Assert.Empty(report.Invoice.AdvancePayments);
        Assert.Equal(Enumerable.Range(1, 3).Select(i => FormattableString.Invariant($"{SettlementPath}/SpecifiedAdvancePayment[{i}]")),
            report.Findings.Where(f => f.Effect == ImportEffect.Omitted).Select(f => f.SourcePath));
    }

    [Fact]
    public void Unsupported_parts_of_an_advance_payment_are_reported_and_never_stop_the_read()
    {
        var xml = Parse(CiiWriter.ToBytes(WithAdvances()));
        var advances = xml.Descendants(s_ram + "SpecifiedAdvancePayment").ToList();
        var date = advances[0].Element(s_ram + "FormattedReceivedDateTime")!.Elements().Single();
        date.SetAttributeValue("format", "205");
        date.Value = "202403011200+01:00";
        advances[0].Element(s_ram + "IncludedTradeTax")!.Element(s_ram + "TypeCode")!.AddAfterSelf(new XElement(s_ram + "BasisAmount", "100.00"));
        advances[1].Element(s_ram + "IncludedTradeTax")!.Element(s_ram + "CalculatedAmount")!.Value = "many";
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(
        [
            (SettlementPath + "/SpecifiedAdvancePayment[1]/FormattedReceivedDateTime[1]/DateTimeString[1]", new InvoiceField("AdvancePayments[0].ReceivedDate", "BT-X-292")),
            (SettlementPath + "/SpecifiedAdvancePayment[1]/IncludedTradeTax[1]/BasisAmount[1]", new InvoiceField("AdvancePayments[0].Taxes[0]", "BG-X-46")),
            (SettlementPath + "/SpecifiedAdvancePayment[2]/IncludedTradeTax[1]/CalculatedAmount[1]", new InvoiceField("AdvancePayments[1].Taxes[0].TaxAmount", "BT-X-293")),
        ], report.Findings.Select(f => (f.SourcePath, f.Field!)));
        Assert.All(report.Findings, f => Assert.Equal(ImportEffect.Omitted, f.Effect));

        // A payment without an amount does not hide the findings of the others.
        advances[0].Element(s_ram + "PaidAmount")!.Remove();
        var incomplete = ReadBoth(Bytes(xml));
        Assert.Equal(["ADV-2", null], incomplete.Invoice.AdvancePayments.Select(a => a.Invoice?.Number));
        Assert.Equal([new("AdvancePayments", "BG-X-45"), new InvoiceField("AdvancePayments[0].Taxes[0].TaxAmount", "BT-X-293")], incomplete.Findings.Select(f => f.Field!));

        // The strict reader refuses an element inside a text value. Older versions skipped the whole group.
        advances[1].Element(s_ram + "InvoiceSpecifiedReferencedDocument")!.Element(s_ram + "IssuerAssignedID")!.Add(new XElement(s_ram + "Name", "nested"));
        advances[2].Element(s_ram + "PaidAmount")!.Add(new XElement(s_ram + "Name", "nested"));
        var nested = ReadBoth(Bytes(xml));
        Assert.Null(Assert.Single(nested.Invoice.AdvancePayments).Invoice!.Number);
        Assert.Contains(nested.Findings, f => f.Field == new InvoiceField("AdvancePayments[0].Invoice.Number", "BT-X-558"));
    }

    [Fact]
    public void The_preview_names_empty_parts_of_an_advance_payment()
    {
        var invoice = WithAdvances() with
        {
            AdvancePayments = [new() { Amount = 1m, Taxes = [new() { TypeCode = null }, new() { TaxAmount = 0m, CategoryCode = "S", ExemptionReason = " " }], Invoice = new() { Number = "" } }],
        };
        var findings = CiiWriter.Preview(invoice).Findings;
        Assert.All(findings, f => Assert.Equal(ExportEffect.Omitted, f.Effect));
        Assert.Equal(["BG-X-46", "BT-X-295", "BT-X-558"], findings.Select(f => f.Field.Term));
        var read = CiiReader.Read(CiiWriter.ToBytes(invoice)).AdvancePayments[0];
        Assert.Single(read.Taxes);
        Assert.Null(read.Invoice);

        invoice = invoice with { AdvancePayments = [new() { Amount = 1m, Invoice = new() }, new() { Amount = 2m, Taxes = [new() { TypeCode = null }, new() { CategoryCode = "S " }], Invoice = new() { Number = " ADV-1" } }] };
        Assert.Equal(
        [
            (ExportEffect.Omitted, "AdvancePayments[0].Invoice", null),
            (ExportEffect.Omitted, "AdvancePayments[1].Taxes[0]", null),
            (ExportEffect.Normalized, "AdvancePayments[1].Taxes[1].CategoryCode", "AdvancePayments[1].Taxes[0].CategoryCode"),
            (ExportEffect.Normalized, "AdvancePayments[1].Invoice.Number", "AdvancePayments[1].Invoice.Number"),
        ], CiiWriter.Preview(invoice).Findings.Select(f => (f.Effect, f.Field.Path, f.TargetField?.Path)));
    }

    [Fact]
    public void A_comparison_names_the_changed_part_of_an_advance_payment()
    {
        var before = WithAdvances();
        var first = before.AdvancePayments[0];
        var after = before with
        {
            AdvancePayments = [first with { Taxes = [first.Taxes[0] with { TaxAmount = 1m }, first.Taxes[1]], Invoice = null }, .. before.AdvancePayments.Skip(1)],
        };
        Assert.Equal(["BT-X-293", "BT-X-558", "BT-X-559", "BT-X-560"], InvoiceComparer.Compare(before, after).Select(d => d.Before!.Term));
    }

    private static Invoice WithAdvances()
    {
        var invoice = Raitung.Tests.XRechnungInvoices.Simple();
        return InvoiceCalculator.Calculate(invoice with
        {
            SpecificationIdentifier = InvoiceProfiles.Extended.SpecificationIdentifier,
            Totals = invoice.Totals with { PrepaidAmount = 300m },
            AdvancePayments =
            [
                new()
                {
                    Amount = 200m, ReceivedDate = new(2024, 3, 1),
                    Taxes =
                    [
                        new() { TaxAmount = 15.97m, CategoryCode = "S", Rate = 19m },
                        new() { TaxAmount = 0m, CategoryCode = "E", Rate = 0m, ExemptionReason = "Exempt part", ExemptionReasonCode = "VATEX-EU-132" },
                    ],
                    Invoice = new() { Number = "ADV-1", TypeCode = "386", IssueDate = new(2024, 2, 20) },
                },
                new() { Amount = 100m, Taxes = [new() { TaxAmount = 15.97m, CategoryCode = "S", Rate = 19m }], Invoice = new() { Number = "ADV-2" } },
                new() { Amount = 0m, ReceivedDate = new(2024, 3, 2), Taxes = [new() { TaxAmount = 0m, CategoryCode = "S" }] },
            ],
        });
    }
}
