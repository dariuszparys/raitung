using Raitung;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Ubl;
using Raitung.Validation;
using static ReaderCases;

internal static class CheckoutCases
{
    internal static void Verify(string root, InvoiceValidator validator)
    {
        var simple = CiiReader.Read(File.ReadAllBytes(Path.Combine(root, "tests/oracle/corpora/cii-generated/simple.xml")));
        var notebook = new VatInclusiveLine
        {
            Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
            PriceIncludingVat = 9.99m, VatCategoryCode = "S", VatRate = 19m,
        };
        var priced = notebook.Calculate();
        var invoice = InvoiceCalculator.Calculate(simple with { Lines = [priced.Line] });
        var rounded = InvoiceCalculator.Calculate(invoice with { Totals = invoice.Totals with { RoundingAmount = 0.01m } });
        var invalid = rounded with { Seller = rounded.Seller with { VatIdentifier = "123456789" } };
        foreach (bool ubl in new[] { false, true })
        {
            VerifyPayment(invoice, ubl, true, ReconciliationOutcome.QuoteRounding, 0.01m);
            VerifyPayment(rounded, ubl, true, ReconciliationOutcome.Match, 0m);
            VerifyPayment(invalid, ubl, false, ReconciliationOutcome.Match, 0m);
        }

        var book = notebook with { Id = "2", Item = new Item { Name = "Book" }, PriceIncludingVat = 10.70m, VatRate = 7m };
        var basket = simple with { Lines = [priced.Line, book.Calculate().Line] };
        ValueList<VatAllocationGroup> groups = [new("S", 19m), new("S", 7m)];
        var discount = AdjustmentAllocation.ForAllowance(basket, new() { Amount = 1.01m, ReasonCode = "95" }, groups);
        var shipping = AdjustmentAllocation.ForCharge(discount.Invoice, new() { Amount = 0.01m, ReasonCode = "FC" }, groups);
        var mixed = InvoiceCalculator.Calculate(shipping.Invoice);
        var comparison = InvoiceCalculator.Trace(mixed, [discount, shipping]).Reconcile(19.56m);
        Check(comparison.Outcome == ReconciliationOutcome.Match && comparison.Payable.ExpectedMinusCalculated == 0m
            && comparison.Trace.Allocations.Count == 2 && comparison.Trace.Supplied.Totals.VatTotal == 2.17m,
            "Mixed basket payment");

        void VerifyPayment(Invoice model, bool ubl, bool valid, ReconciliationOutcome outcome, decimal difference)
        {
            var bytes = ubl ? UblWriter.ToBytes(model) : CiiWriter.ToBytes(model);
            var report = validator.Validate(bytes);
            Check(report.IsValid == valid && (valid || report.Errors.Any(f => f.RuleId == "BR-CO-09")), "Checkout validation");
            var read = ubl ? UblReader.Read(bytes) : CiiReader.Read(bytes);
            var comparison = InvoiceCalculator.Trace(read).Reconcile(9.99m, priced);
            Check(comparison.Outcome == outcome && comparison.QuotedAmount == 9.99m
                && comparison.Gross.Stored == 9.98m && comparison.Gross.Calculated == 9.98m
                && comparison.Payable.ExpectedMinusStored == difference && comparison.Payable.StoredMinusCalculated == 0m
                && comparison.Trace.Supplied.Totals.RoundingAmount == model.Totals.RoundingAmount, "Checkout reconciliation");
        }
    }
}
