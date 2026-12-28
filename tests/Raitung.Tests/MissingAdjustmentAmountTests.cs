using Raitung.Calculation;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>An allowance or charge without an amount is refused. It used to become 0.00 in a valid invoice.</summary>
public sealed class MissingAdjustmentAmountTests
{
    private static readonly DocumentAllowanceCharge s_document = new() { Reason = "Discount", VatCategoryCode = "S", VatRate = 19m };
    private static readonly LineAllowanceCharge s_line = new() { Reason = "Discount" };

    public static TheoryData<string, string> Places => new()
    {
        { "Allowances[0].Amount", "BT-92" },
        { "Charges[0].Amount", "BT-99" },
        { "Lines[0].Allowances[0].Amount", "BT-136" },
        { "Lines[0].Charges[0].Amount", "BT-141" },
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void The_calculator_the_trace_the_writer_and_the_preview_name_the_missing_amount(string path, string term)
    {
        var invoice = With(path, s_document, s_line);

        Assert.Contains(term, Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(invoice)).Message, StringComparison.Ordinal);
        Assert.Equal(new InvoiceField(path, term), Assert.Single(InvoiceCalculator.Trace(invoice).MissingInputs));
        Assert.Contains(term, Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(invoice)).Message, StringComparison.Ordinal);
        var finding = Assert.Single(CiiWriter.Preview(invoice).Findings);
        Assert.Equal((ExportEffect.InvalidInput, new InvoiceField(path, term)), (finding.Effect, finding.Field));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void A_percentage_without_a_base_amount_or_the_reverse_gives_no_amount(string path, string term)
    {
        foreach (var (basis, percentage) in new (decimal?, decimal?)[] { (null, 10m), (50m, null) })
        {
            var invoice = With(path, s_document with { BaseAmount = basis, Percentage = percentage },
                s_line with { BaseAmount = basis, Percentage = percentage });
            Assert.Contains(term, Assert.Throws<ArgumentException>(() => InvoiceCalculator.Calculate(invoice)).Message, StringComparison.Ordinal);
            Assert.Equal(path, Assert.Single(InvoiceCalculator.Trace(invoice).MissingInputs).Path);
        }
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void An_explicit_zero_and_a_derived_amount_are_written(string path, string term)
    {
        Assert.NotEmpty(term);
        var zero = InvoiceCalculator.Calculate(With(path, s_document with { Amount = 0m }, s_line with { Amount = 0m }));
        Assert.Equal(0m, Amounts(CiiReader.Read(CiiWriter.ToBytes(zero))).Single());

        var draft = With(path, s_document with { BaseAmount = 50m, Percentage = 10m }, s_line with { BaseAmount = 50m, Percentage = 10m });
        Assert.Contains(CiiWriter.Preview(draft).Findings, f => f.Field.Path == path);
        var trace = InvoiceCalculator.Trace(draft);
        Assert.Equal(5m, Amounts(CiiReader.Read(CiiWriter.ToBytes(trace.Calculated!))).Single());

        // Nothing was stored, so the trace must not claim a stored zero.
        Assert.Null(Assert.Single(trace.Steps, step => step.Field.Path == path).Stored);
    }

    [Fact]
    public void The_totals_checks_report_the_missing_amount_once_and_blame_no_total()
    {
        foreach (var (path, rule, extended) in new[]
        {
            ("Allowances[0].Amount", "BR-CO-11", "BR-FXEXT-CO-11"), ("Charges[0].Amount", "BR-CO-12", "BR-FXEXT-CO-12"),
        })
        {
            var invoice = With(path, s_document, s_line);
            var issue = Assert.Single(TotalsVerifier.Verify(invoice));
            Assert.Equal(rule, issue.RuleId);
            Assert.Contains("has no amount", issue.Message, StringComparison.Ordinal);

            var inclusive = TestInvoices.Adjustments();
            var missing = path.StartsWith("Charges", StringComparison.Ordinal)
                ? inclusive with { Charges = [.. inclusive.Charges.Select(c => c with { Amount = null })] }
                : inclusive with { Allowances = [.. inclusive.Allowances.Select(a => a with { Amount = null })] };
            Assert.Equal(FacturXPricing.VerifyVatInclusive(inclusive).Select(i => i.RuleId).Append(extended).Order(),
                FacturXPricing.VerifyVatInclusive(missing).Select(i => i.RuleId).Order());
        }
    }

    [Fact]
    public void The_public_line_calculation_and_the_allocation_refuse_a_missing_amount()
    {
        var invoice = TestInvoices.Simple();
        Assert.Throws<ArgumentException>(() => InvoiceCalculator.CalculateLineNetAmount(invoice.Lines[0] with { Charges = [s_line] }));
        Assert.Throws<ArgumentException>(() =>
            AdjustmentAllocation.ForCharge(invoice, new() { Reason = "Shipping" }, [new VatAllocationGroup("S", 19m)]));
    }

    [Fact]
    public void A_BASIC_WL_invoice_is_refused_by_the_writer_because_the_calculator_leaves_it_alone()
    {
        var invoice = With("Allowances[0].Amount", s_document, s_line) with
        {
            SpecificationIdentifier = InvoiceProfiles.BasicWl.SpecificationIdentifier,
            Lines = [],
        };
        Assert.Contains("BT-92", Assert.Throws<InvalidOperationException>(() => CiiWriter.ToBytes(InvoiceCalculator.Calculate(invoice))).Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LineSubtypeCodes.Group)]
    [InlineData(LineSubtypeCodes.Information)]
    public void A_percentage_on_a_heading_or_remark_is_filled_in_without_changing_the_totals(string subtype)
    {
        var invoice = TestInvoices.Extended();
        var note = invoice.Lines[0] with { Id = "2", SubtypeCode = subtype, Allowances = [s_line with { BaseAmount = 50m, Percentage = 10m }] };
        var calculated = InvoiceCalculator.Calculate(invoice with { Lines = [invoice.Lines[0], note] });

        Assert.Equal(InvoiceCalculator.Calculate(invoice).Totals, calculated.Totals);
        Assert.Equal(5m, CiiReader.Read(CiiWriter.ToBytes(calculated)).Lines[1].Allowances[0].Amount);
    }

    private static Invoice With(string path, DocumentAllowanceCharge document, LineAllowanceCharge line)
    {
        var invoice = TestInvoices.Simple();
        return path switch
        {
            "Allowances[0].Amount" => invoice with { Allowances = [document] },
            "Charges[0].Amount" => invoice with { Charges = [document] },
            "Lines[0].Allowances[0].Amount" => invoice with { Lines = [invoice.Lines[0] with { Allowances = [line] }] },
            _ => invoice with { Lines = [invoice.Lines[0] with { Charges = [line] }] },
        };
    }

    private static IEnumerable<decimal?> Amounts(Invoice invoice) =>
        invoice.Allowances.Concat(invoice.Charges).Select(item => item.Amount)
            .Concat(invoice.Lines.SelectMany(line => line.Allowances.Concat(line.Charges)).Select(item => item.Amount));
}
