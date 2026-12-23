using System.Xml.Linq;
using Raitung.Cii;
using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>BT-9 and BT-20 from CII documents with several payment terms, such as a net deadline and a Skonto offer.</summary>
public sealed class CiiPaymentTermsTests
{
    private const string Net = "20270102";
    private const string Early = "20261213";
    private static readonly XNamespace s_ram = CiiNamespaces.Ram;
    private static readonly XNamespace s_udt = CiiNamespaces.Udt;
    private static readonly DateOnly s_net = new(2027, 1, 2);

    [Theory]
    [InlineData("2% discount within 10 days")]
    [InlineData("Net 10")]
    [InlineData(null)]
    public void A_discount_deadline_is_never_the_net_due_date_in_either_order(string? discountText) =>
        ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net), Term(discountText, Early, Discount()));

    [Fact]
    public void Several_discounts_leave_the_ordinary_deadline_in_every_order() =>
        ReadsInAnyOrder(s_net, "Net 30", Term("3%", "20261208", Discount()), Term("Net 30", Net), Term("2%", Early, Discount()));

    [Fact]
    public void A_late_payment_penalty_does_not_turn_a_deadline_into_a_discount() =>
        ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net, new XElement(s_ram + "ApplicableTradePaymentPenaltyTerms",
            new XElement(s_ram + "CalculationPercent", "5.00"))), Term("2%", Early, Discount()));

    [Fact]
    public void A_net_term_without_a_date_does_not_borrow_the_discount_deadline() =>
        ReadsInAnyOrder(null, "Net 30", Term("Net 30", null), Term("2%", Early, Discount()));

    [Fact]
    public void A_net_term_without_a_description_does_not_borrow_the_discount_text() =>
        ReadsInAnyOrder(s_net, null, Term(null, Net), Term("2%", Early, Discount()));

    [Fact]
    public void The_only_ordinary_date_keeps_its_own_description() =>
        ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net), Term("Quote the invoice number", null));

    [Fact]
    public void Discounts_alone_give_no_net_due_date()
    {
        ReadsInAnyOrder(null, "2%", Term("2%", Early, Discount()));
        ReadsInAnyOrder(null, null, Term("3%", "20261208", Discount()), Term("2%", Early, Discount()));
    }

    [Fact]
    public void Competing_ordinary_deadlines_give_no_net_due_date() =>
        ReadsInAnyOrder(null, null, Term("Zahlbar ohne Abschlag bis", Net), Term("Zahlbar mit 2% Skonto bis", Early));

    [Fact]
    public void Terms_that_agree_on_the_deadline_keep_it()
    {
        ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net), Term("Net 30", Net));
        ReadsInAnyOrder(s_net, null, Term("Net 30", Net), Term("30 days", Net));
    }

    [Fact]
    public void Installments_give_no_deadline_for_the_whole_balance()
    {
        ReadsInAnyOrder(null, null, Term("First", Early, Partial("500.00")), Term("Second", Net, Partial("690.00")));
        ReadsInAnyOrder(null, null, Term("Deposit", Early, Partial("500.00")), Term("Remainder", Net));
        ReadsInAnyOrder(null, "Deposit", Term("Deposit", Early, Partial("500.00")));
        ReadsInAnyOrder(null, "Deposit", Term("Deposit", Early, Partial("unknown")));
    }

    [Fact]
    public void A_partial_amount_that_covers_the_balance_is_not_an_installment() =>
        ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net, Partial("1190.0")), Term("2%", Early, Discount()));

    [Fact]
    public void A_mandate_on_another_term_is_kept()
    {
        var mandate = new XElement(s_ram + "SpecifiedTradePaymentTerms", new XElement(s_ram + "DirectDebitMandateID", "M-1"));
        foreach (var read in ReadsInAnyOrder(s_net, "Net 30", Term("Net 30", Net), mandate))
        {
            Assert.Equal("M-1", read.PaymentInstructions!.DirectDebit!.MandateReference);
        }
    }

    [Fact]
    public void A_single_term_outside_EXTENDED_reads_as_before()
    {
        // Discount groups are not part of these profiles. Their only term is BT-9 and BT-20 by definition.
        var read = Read(InvoiceProfiles.XRechnung, Term("2%", Early, Discount()));
        Assert.Equal(new DateOnly(2026, 12, 13), read.PaymentDueDate);
        Assert.Equal("2%", read.PaymentTerms);
    }

    [Fact]
    public void Repeated_terms_outside_EXTENDED_follow_the_same_selection()
    {
        XElement[] terms = [Term("Net 30", Net), Term("2%", Early, Discount())];
        Assert.Equal(s_net, Read(InvoiceProfiles.XRechnung, terms).PaymentDueDate);
        Assert.Equal(s_net, Read(InvoiceProfiles.XRechnung, [.. terms.Reverse()]).PaymentDueDate);
    }

    private static List<Invoice> ReadsInAnyOrder(DateOnly? dueDate, string? description, params XElement[] terms)
    {
        var reads = new List<Invoice>();
        for (var rotation = 0; rotation < terms.Length; rotation++)
        {
            XElement[] rotated = [.. terms.Skip(rotation), .. terms.Take(rotation)];
            reads.Add(Read(InvoiceProfiles.Extended, rotated));
            reads.Add(Read(InvoiceProfiles.Extended, [.. rotated.Reverse()]));
        }

        Assert.All(reads, read =>
        {
            Assert.Equal(dueDate, read.PaymentDueDate);
            Assert.Equal(description, read.PaymentTerms);
        });
        return reads;
    }

    private static Invoice Read(InvoiceProfile profile, params XElement[] terms)
    {
        var document = XDocument.Load(new MemoryStream(CiiWriter.ToBytes(
            TestInvoices.Simple() with { SpecificationIdentifier = profile.SpecificationIdentifier })));
        document.Descendants(s_ram + "SpecifiedTradePaymentTerms").Single().ReplaceWith(terms.Select(t => new XElement(t)));
        using var output = new MemoryStream();
        document.Save(output);
        var read = CiiReader.Read(output.ToArray());
        output.Position = 0;
        Assert.Equal(read, CiiReader.Read(output));
        return read;
    }

    private static XElement Term(string? description, string? dueDate, XElement? detail = null) => new(
        s_ram + "SpecifiedTradePaymentTerms",
        description is null ? null : new XElement(s_ram + "Description", description),
        dueDate is null ? null : new XElement(s_ram + "DueDateDateTime",
            new XElement(s_udt + "DateTimeString", new XAttribute("format", "102"), dueDate)),
        detail);

    private static XElement Discount() => new(
        s_ram + "ApplicableTradePaymentDiscountTerms",
        new XElement(s_ram + "BasisAmount", "1190.00"),
        new XElement(s_ram + "CalculationPercent", "2.00"),
        new XElement(s_ram + "ActualDiscountAmount", "23.80"));

    private static XElement Partial(string amount) => new(s_ram + "PartialPaymentAmount", amount);
}
