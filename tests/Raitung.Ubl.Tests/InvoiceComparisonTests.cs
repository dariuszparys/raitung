using Raitung.Cii;
using Raitung.Tests;

namespace Raitung.Ubl.Tests;

public sealed class InvoiceComparisonTests
{
    [Theory]
    [InlineData("simple")]
    [InlineData("multi-rate")]
    [InlineData("credit-note")]
    [InlineData("xrechnung-full")]
    public void Equivalent_inputs_have_no_differences(string name)
    {
        var invoice = UblSamples.All[name]();
        Assert.Empty(InvoiceComparer.Compare(CiiReader.Read(CiiWriter.ToBytes(invoice)), UblReader.Read(UblWriter.ToBytes(invoice))));
    }

    [Fact]
    public void Correction_identifies_the_account_and_stored_amount_without_disclosing_values()
    {
        var original = CiiReader.Read(CiiWriter.ToBytes(TestInvoices.Simple()));
        var corrected = UblReader.Read(UblWriter.ToBytes(original with
        {
            Totals = original.Totals with { AmountDue = 1200m },
            PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [new() { Iban = "DE00111111111111111111" }] },
        }));

        var changes = InvoiceComparer.Compare(original, corrected);
        Assert.Equal(InvoiceComparer.Compare(original, corrected), changes);
        Assert.Collection(changes,
            d => Changed(d, "BT-84", "PaymentInstructions.CreditTransfers[0].Iban"),
            d => Changed(d, "BT-115", "Totals.AmountDue"));
        Assert.DoesNotContain("DE00", changes.ToString(), StringComparison.Ordinal);
        Assert.Equal(1190m, original.Totals.AmountDue);
    }

    [Fact]
    public void Reordering_preserves_both_line_references_and_does_not_recalculate()
    {
        var invoice = TestInvoices.MultiRate();
        var first = invoice.Lines[0];
        var reversed = invoice with
        {
            Lines = invoice.Lines.Reverse().ToValueList(),
            VatBreakdown = invoice.VatBreakdown.Reverse().ToValueList(),
        };
        Assert.Empty(InvoiceComparer.Compare(invoice, reversed));

        var changed = first with { Quantity = 4m, Price = first.Price with { NetPrice = 21m } };
        var differences = InvoiceComparer.Compare(invoice, reversed with { Lines = [.. reversed.Lines.Take(3), changed] });
        Assert.Collection(differences,
            d => Changed(d, "BT-129", "Lines[0].Quantity", "Lines[3].Quantity"),
            d => Changed(d, "BT-146", "Lines[0].Price.NetPrice", "Lines[3].Price.NetPrice"));
    }

    [Fact]
    public void Party_fields_and_new_and_removed_lines_have_one_sided_references()
    {
        var invoice = TestInvoices.Simple();
        var after = invoice with
        {
            Seller = invoice.Seller with { VatIdentifier = null },
            Buyer = invoice.Buyer with { Identifiers = [new("example", "0088")] },
            Lines = [invoice.Lines[0] with { Id = "2" }],
        };
        var changes = InvoiceComparer.Compare(invoice, after);
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Removed && d.Before == new InvoiceField("Seller.VatIdentifier", "BT-31") && d.After is null);
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Added && d.After == new InvoiceField("Buyer.Identifiers[0].Value", "BT-46") && d.Before is null);
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Added && d.After?.Path == "Lines[0].Id");
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Removed && d.Before?.Path == "Lines[0].Id");
        Assert.DoesNotContain(changes, d => d.Kind == InvoiceDifferenceKind.Changed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    public void Missing_or_duplicate_keys_do_not_pair_by_position_or_content(string id)
    {
        var invoice = TestInvoices.Simple();
        var line = invoice.Lines[0] with { Id = id };
        var items = id == "1" ? new[] { line, line with { Quantity = 3m } } : [line];
        var before = invoice with { Lines = [.. items] };
        var after = invoice with { Lines = [line with { Quantity = 2m }] };
        var changes = InvoiceComparer.Compare(before, after);
        Assert.Equal(items.Length + 1, changes.Count);
        Assert.All(changes, d =>
        {
            Assert.Equal(InvoiceDifferenceKind.Ambiguous, d.Kind);
            Assert.True((d.Before is null) != (d.After is null));
            Assert.Equal("BG-25", (d.Before ?? d.After)!.Term);
        });
        Assert.Equal(new InvoiceField("Lines[0]", "BG-25"), changes[0].Before);
        Assert.Equal(new InvoiceField("Lines[0]", "BG-25"), changes[^1].After);
    }

    [Fact]
    public void Vat_splits_use_exemption_keys_and_unresolved_collisions_are_explicit()
    {
        var invoice = TestInvoices.ExemptionGroups();
        var a = invoice.VatBreakdown[0];
        var b = invoice.VatBreakdown[1];
        var after = invoice with { VatBreakdown = [b, a with { TaxableAmount = 20m }] };
        Changed(Assert.Single(InvoiceComparer.Compare(invoice, after)), "BT-116", "VatBreakdown[0].TaxableAmount", "VatBreakdown[1].TaxableAmount");

        var duplicates = invoice with { VatBreakdown = [a, a, b] };
        var unresolved = InvoiceComparer.Compare(duplicates, after);
        Assert.Equal(3, unresolved.Count);
        Assert.All(unresolved, d => Assert.Equal(InvoiceDifferenceKind.Ambiguous, d.Kind));
    }

    [Fact]
    public void Repeated_accounts_match_by_identifier_and_sub_lines_within_their_parent()
    {
        var invoice = TestInvoices.Simple();
        var a = new CreditTransfer { ProprietaryId = "A" };
        var b = new CreditTransfer { ProprietaryId = "B" };
        var sub = new SubInvoiceLine { Id = "1", Item = new() { Name = "Item" }, NetAmount = 0m, VatCategoryCode = "S" };
        var first = invoice.Lines[0] with { SubLines = [sub] };
        var second = first with { Id = "2" };
        var before = invoice with { Lines = [first, second], PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [a, b] } };
        var after = before with
        {
            Lines = [second with { SubLines = [sub with { NetAmount = 1m }] }, first],
            PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [b, a] },
        };
        Changed(Assert.Single(InvoiceComparer.Compare(before, after)), "BT-131", "Lines[1].SubLines[0].NetAmount", "Lines[0].SubLines[0].NetAmount");
    }

    [Fact]
    public void Numeric_scale_is_irrelevant_but_zero_and_absence_differ()
    {
        var invoice = TestInvoices.Simple();
        var a = invoice with { Totals = invoice.Totals with { PrepaidAmount = 0.000m } };
        Assert.Empty(InvoiceComparer.Compare(a, invoice with { Totals = a.Totals with { PrepaidAmount = 0m } }));
        Assert.Equal(InvoiceDifferenceKind.Removed, Assert.Single(InvoiceComparer.Compare(a, invoice)).Kind);
    }

    [Fact]
    public void Changing_a_discount_into_a_charge_preserves_both_terms()
    {
        var invoice = TestInvoices.Simple();
        var line = invoice.Lines[0];
        Invoice WithAdjustment(bool charge) => invoice with
        {
            Lines = [line with { Price = line.Price with { Adjustments = [new() { IsCharge = charge, Amount = 2m }] } }],
        };
        var changes = InvoiceComparer.Compare(WithAdjustment(false), WithAdjustment(true));
        const string Path = "Lines[0].Price.Adjustments[0].Amount";
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Removed && d.Before == new InvoiceField(Path, "BT-147"));
        Assert.Contains(changes, d => d.Kind == InvoiceDifferenceKind.Added && d.After == new InvoiceField(Path, "BT-X-302"));
    }

    [Fact]
    public void Attachments_compare_bytes_and_do_not_copy_content_into_the_report()
    {
        var invoice = TestInvoices.Simple();
        Invoice WithFile(byte last) => invoice with
        {
            SupportingDocuments = [new() { Attachment = new() { Content = new byte[] { 1, last }, FileName = "a.bin", MimeCode = "application/octet-stream" } }],
        };
        Assert.Empty(InvoiceComparer.Compare(WithFile(2), WithFile(2)));
        Changed(Assert.Single(InvoiceComparer.Compare(WithFile(2), WithFile(3))), "BT-125", "SupportingDocuments[0].Attachment.Content");
    }

    [Fact]
    public void Multiple_candidates_for_a_dual_identifier_account_are_not_paired()
    {
        var invoice = TestInvoices.Simple();
        var a = new CreditTransfer { Iban = "A" };
        var b = new CreditTransfer { ProprietaryId = "B" };
        var before = invoice with { PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [a with { ProprietaryId = "B" }] } };
        var after = invoice with { PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [a, b] } };
        var changes = InvoiceComparer.Compare(before, after);
        Assert.Equal(3, changes.Count);
        Assert.All(changes, d => Assert.Equal(InvoiceDifferenceKind.Ambiguous, d.Kind));
    }

    [Fact]
    public void Excessive_line_nesting_is_refused_before_stack_exhaustion()
    {
        var invoice = TestInvoices.Simple();
        var sub = new SubInvoiceLine { Id = "1", Item = new() { Name = "Item" }, VatCategoryCode = "S" };
        for (var i = 0; i < 300; i++)
        {
            sub = sub with { SubLines = [sub] };
        }

        var nested = invoice with { Lines = [invoice.Lines[0] with { SubLines = [sub] }] };
        Assert.Throws<InvalidOperationException>(() => InvoiceComparer.Compare(invoice, nested));
    }

    private static void Changed(InvoiceDifference difference, string term, string before, string? after = null)
    {
        Assert.Equal(InvoiceDifferenceKind.Changed, difference.Kind);
        Assert.Equal(new InvoiceField(before, term), difference.Before);
        Assert.Equal(new InvoiceField(after ?? before, term), difference.After);
    }
}
