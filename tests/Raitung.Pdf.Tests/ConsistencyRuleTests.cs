using Raitung.Cii;
using Raitung.Pdf.Internal;
using Raitung.Tests;

namespace Raitung.Pdf.Tests;

/// <summary>
/// The comparison and the status rule of the consistency check on constructed page text, without PDFs: the order of
/// the reasons, the rule for image-only pages, the invoice's own values, the fields listed and their values.
/// </summary>
public sealed class ConsistencyRuleTests
{
    private const string Iban = "DE02120300000000202051";
    private const string OtherIban = "DE89370400440532013000";

    /// <summary>The values of <see cref="TestInvoices.Simple"/> as the German style prints them, on one page.</summary>
    private static readonly string[] s_simple =
    [
        "Rechnungsnummer: RE-2026-0001",
        "Rechnungsdatum: 03.12.2026",
        "Fällig am: 02.01.2027",
        "USt-IdNr.: DE123456789",
        "Nettobetrag: 1.000,00 €",
        "Umsatzsteuer: 190,00 €",
        "Gesamtbetrag: 1.190,00 €",
        "IBAN: DE02 1203 0000 0000 2020 51",
    ];

    [Fact]
    public void Pdf_without_invoice_is_not_checkable_and_its_text_is_not_read()
    {
        var report = ConsistencyCheck.Run(null, () => throw new InvalidOperationException("The text must not be read."));

        Assert.Equal(PdfConsistencyNotCheckableReason.NoInvoice, report.NotCheckableReason);
        Assert.Equal(["The PDF has no invoice attachment."], report.Notices);
    }

    [Fact]
    public void Unreadable_invoice_comes_before_the_text_reasons()
    {
        var embedded = new EmbeddedInvoice { FileName = "factur-x.xml", Xml = "<rsm:CrossIndustryDocument xmlns:rsm=\"urn:ferd:CrossIndustryDocument:invoice:1p0\"/>"u8.ToArray() };

        var report = ConsistencyCheck.Run(embedded, () => throw new InvalidOperationException("The text must not be read."));

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.InvoiceNotReadable, report.NotCheckableReason);
        Assert.Empty(report.Checks);
        Assert.StartsWith("The attachment factur-x.xml cannot be read as a CII invoice: ", Assert.Single(report.Notices), StringComparison.Ordinal);
    }

    [Fact]
    public void Readable_invoice_is_compared_with_the_text()
    {
        var invoice = TestInvoices.Simple();
        var embedded = new EmbeddedInvoice { FileName = "factur-x.xml", Xml = CiiWriter.ToBytes(invoice) };

        var report = ConsistencyCheck.Run(embedded, () => Text(s_simple));

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.All(report.Checks, check => Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome));
    }

    [Fact]
    public void Unreadable_page_is_not_checkable()
    {
        var text = new DocumentText(
            [Page(1, s_simple), new PageText(2, [], 0, 0, 0, IsReadable: false), new PageText(3, [], 0, 0, 0, IsReadable: false)],
            TextReadability.PageNotReadable);

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.PageNotReadable, "Pages 2 and 3 could not be read.");
    }

    [Fact]
    public void Too_little_text_is_not_checkable()
    {
        var text = new DocumentText([new PageText(1, ["RE-2026-0001"], 12, 0, 0, IsReadable: true)], TextReadability.NoText);

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        AssertNotCheckable(report, PdfConsistencyNotCheckableReason.NoText, "The PDF shows 12 visible letters; at least 20 are needed for a comparison.");
    }

    [Fact]
    public void Unreliable_text_is_not_checkable()
    {
        var text = new DocumentText([new PageText(1, ["\u0002\u0003"], 100, 11, 0, IsReadable: true)], TextReadability.UnreliableText);

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        AssertNotCheckable(
            report,
            PdfConsistencyNotCheckableReason.UnreliableText,
            "11 of the 100 visible letters cannot be trusted, more than 10 %; the fonts may have no Unicode mapping.");
    }

    [Fact]
    public void Missing_warning_value_with_an_image_only_page_is_not_checkable_and_keeps_its_checks()
    {
        var text = WithPages(Without(s_simple, "Gesamtbetrag"), ImageOnly(2), ImageOnly(3));

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, report.NotCheckableReason);
        Assert.Equal(["BT-112"], report.Findings.Select(x => x.Term));
        Assert.Equal(["The BT-112 value of the invoice XML was not found, and pages 2 and 3 show images and no text, where it may stand."], report.Notices);
    }

    [Fact]
    public void Several_missing_warning_values_are_named_in_the_notice()
    {
        var text = WithPages(Without(s_simple, "Gesamtbetrag", "Rechnungsnummer"), ImageOnly(2));

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, report.NotCheckableReason);
        Assert.Equal(["The BT-1 and BT-112 values of the invoice XML were not found, and page 2 shows images and no text, where they may stand."], report.Notices);
    }

    [Fact]
    public void Mismatch_with_an_image_only_page_is_not_checkable()
    {
        var lines = Without(s_simple, "IBAN").Append("IBAN: DE89 3704 0044 0532 0130 00").ToArray();

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), WithPages(lines, ImageOnly(2)));

        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(PdfConsistencyNotCheckableReason.NoText, report.NotCheckableReason);
        Assert.Equal(PdfConsistencyOutcome.Mismatch, Term(report, "BT-84").Outcome);
    }

    [Fact]
    public void Missing_information_value_with_an_image_only_page_is_consistent_with_a_notice()
    {
        var report = ConsistencyCheck.Check(TestInvoices.Simple(), WithPages(Without(s_simple, "Fällig"), ImageOnly(2)));

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(["BT-9"], report.Findings.Select(x => x.Term));
        Assert.Equal(["Page 2 shows images and no text; it was not compared."], report.Notices);
    }

    [Fact]
    public void Several_image_only_pages_are_named_in_one_notice()
    {
        var report = ConsistencyCheck.Check(TestInvoices.Simple(), WithPages(s_simple, ImageOnly(2), ImageOnly(3)));

        Assert.Equal(PdfConsistencyStatus.Consistent, report.Status);
        Assert.Equal(["Pages 2 and 3 show images and no text; they were not compared."], report.Notices);
    }

    [Fact]
    public void Page_without_letters_and_without_images_does_not_count_as_image_only()
    {
        var blank = new PageText(2, [], 0, 0, 0, IsReadable: true);
        var text = new DocumentText([Page(1, Without(s_simple, "Gesamtbetrag")), blank], TextReadability.Readable);

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        Assert.Equal(PdfConsistencyStatus.Inconsistent, report.Status);
        Assert.Null(report.NotCheckableReason);
        Assert.Equal(["BT-112"], report.Findings.Select(x => x.Term));
        Assert.Empty(report.Notices);
    }

    [Fact]
    public void Missing_information_value_alone_is_consistent()
    {
        var report = ConsistencyCheck.Check(TestInvoices.Simple(), Text(Without(s_simple, "Rechnungsdatum", "Nettobetrag")));

        Assert.True(report.IsConsistent);
        Assert.Equal(["BT-2", "BT-109"], report.Findings.Select(x => x.Term));
        Assert.All(report.Findings, x => Assert.Equal(IssueSeverity.Information, x.Severity));
    }

    [Fact]
    public void Checks_follow_the_report_order_and_carry_the_values_of_the_model()
    {
        var invoice = TestInvoices.Full();

        var checks = ConsistencyCheck.Compare(invoice, Text([]));

        Assert.Equal(["BT-1", "BT-2", "BT-9", "BT-31", "BT-48", "BT-84", "BT-109", "BT-110", "BT-112", "BT-115"], checks.Select(x => x.Term));
        Assert.Equal(
            ["RE-2026-0042", "2026-12-03", "2027-01-02", "DE123456789", "DE987654321", Iban, "1160.00", "186.90", "1346.90", "1247.00"],
            checks.Select(x => x.XmlValue));
        Assert.Equal(
            [
                "Invoice number", "Invoice issue date", "Payment due date", "Seller VAT identifier", "Buyer VAT identifier",
                "Payment account identifier", "Invoice total amount without VAT", "Invoice total VAT amount",
                "Invoice total amount with VAT", "Amount due for payment",
            ],
            checks.Select(x => x.Name));
        Assert.Equal(
            ["BT-1", "BT-31", "BT-84", "BT-112"],
            checks.Where(x => x.Severity == IssueSeverity.Warning).Select(x => x.Term));
    }

    [Fact]
    public void Amount_keeps_the_scale_of_the_model()
    {
        var checks = ConsistencyCheck.Compare(TestInvoices.Minimum(), Text([]));

        Assert.Equal(["MIN-1", "2026-12-01", "DE123456789", "100", "19", "119"], checks.Select(x => x.XmlValue));
    }

    [Fact]
    public void Amount_due_equal_to_the_gross_total_is_skipped()
    {
        var invoice = TestInvoices.Minimum() with { Totals = TestInvoices.Minimum().Totals with { AmountDue = 119.00m } };

        Assert.DoesNotContain(ConsistencyCheck.Compare(invoice, Text([])), x => x.Term == "BT-115");
    }

    [Fact]
    public void Missing_amount_due_is_information()
    {
        var invoice = TestInvoices.Simple() with { Totals = TestInvoices.Simple().Totals with { AmountDue = 1090.00m } };

        var report = ConsistencyCheck.Check(invoice, Text(s_simple));

        Assert.True(report.IsConsistent);
        var finding = Assert.Single(report.Findings);
        Assert.Equal("BT-115", finding.Term);
        Assert.Equal(IssueSeverity.Information, finding.Severity);
        Assert.Equal("BT-115: the PDF does not show the amount due for payment 1090.00 of the invoice XML.", finding.Message);
    }

    [Fact]
    public void Empty_values_are_not_listed()
    {
        var invoice = TestInvoices.Simple() with
        {
            Seller = TestInvoices.Simple().Seller with { VatIdentifier = " " },
            Buyer = TestInvoices.Simple().Buyer with { VatIdentifier = string.Empty },
            PaymentInstructions = TestInvoices.Simple().PaymentInstructions! with { CreditTransfers = [new CreditTransfer { Iban = "" }] },
        };

        var terms = ConsistencyCheck.Compare(invoice, Text([])).Select(x => x.Term);

        Assert.Equal(["BT-1", "BT-2", "BT-9", "BT-109", "BT-110", "BT-112"], terms);
    }

    [Fact]
    public void Found_value_reports_the_first_page()
    {
        var text = Text(["Seite eins"], s_simple, s_simple);

        var report = ConsistencyCheck.Check(TestInvoices.Simple(), text);

        Assert.All(report.Checks, check => Assert.Equal(2, check.Page));
        Assert.All(report.Checks, check => Assert.Null(check.Id));
        Assert.All(report.Checks, check => Assert.Null(check.Message));
        Assert.All(report.Checks, check => Assert.Null(check.PdfValue));
    }

    [Fact]
    public void Invoice_number_is_found_on_the_first_page_with_adjacent_wrapped_fragments()
    {
        var invoice = TestInvoices.Simple() with { Number = "ORDER–Q7-4815" };
        var text = Text(["See next page"], ["Document: order-", "q 7-", "4815 (original)"], ["ORDER-Q7-4815"]);

        var check = Term(ConsistencyCheck.Check(invoice, text), "BT-1");

        Assert.Equal(PdfConsistencyOutcome.Found, check.Outcome);
        Assert.Equal(2, check.Page);
    }

    [Fact]
    public void Invoice_number_fragments_cannot_skip_intervening_text_or_cross_a_page_break()
    {
        var invoice = TestInvoices.Simple() with { Number = "ORDER-Q7-4815" };
        var separated = Text(["ORDER-", "Customer reference", "Q7-", "4815"]);
        var acrossPages = Text(["ORDER-", "Q7-"], ["4815"]);
        foreach (var text in new[] { separated, acrossPages })
        {
            var check = Term(ConsistencyCheck.Check(invoice, text), "BT-1");
            Assert.Equal(PdfConsistencyOutcome.NotFound, check.Outcome);
            Assert.Null(check.Page);
        }
    }

    [Theory]
    [InlineData("XORDER-", "4815")]
    [InlineData("ORDER-", "48159")]
    [InlineData("\uFFFFORDER-", "4815")]
    [InlineData("ORDER-", "4815\uFFFF")]
    public void A_wrapped_number_inside_a_longer_identifier_is_not_found(string first, string last)
    {
        var invoice = TestInvoices.Simple() with { Number = "ORDER-Q7-4815" };
        var report = ConsistencyCheck.Check(invoice, Text([first, "Q7-", last]));
        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-1").Outcome);
    }

    [Fact]
    public void Dates_VAT_numbers_account_numbers_and_amounts_stay_line_local()
    {
        var invoice = TestInvoices.Simple();
        var text = Text(["03.12.", "2026", "DE1234", "56789", "DE0212030000", "0000202051", "1.190,", "00"]);

        var report = ConsistencyCheck.Check(invoice, text);

        Assert.All(["BT-2", "BT-31", "BT-84", "BT-112"], term =>
            Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, term).Outcome));
    }

    [Fact]
    public void Mismatch_reports_the_first_foreign_candidate()
    {
        var lines = Without(s_simple, "IBAN");
        var text = Text(lines, ["Konto: DE89 3704 0044 0532 0130 00"], ["Konto: GB82 WEST 1234 5698 7654 32"]);

        var check = Term(ConsistencyCheck.Check(TestInvoices.Simple(), text), "BT-84");

        Assert.Equal(PdfConsistencyOutcome.Mismatch, check.Outcome);
        Assert.Equal(OtherIban, check.PdfValue);
        Assert.Equal(2, check.Page);
    }

    [Fact]
    public void Debited_account_is_an_own_iban()
    {
        var invoice = TestInvoices.Simple() with
        {
            PaymentInstructions = TestInvoices.Simple().PaymentInstructions! with { DirectDebit = new DirectDebit { DebitedAccountIdentifier = "DE89 3704 0044 0532 0130 00" } },
        };
        var lines = Without(s_simple, "IBAN").Append("Lastschrift von DE89 3704 0044 0532 0130 00").ToArray();

        var check = Term(ConsistencyCheck.Check(invoice, Text(lines)), "BT-84");

        Assert.Equal(PdfConsistencyOutcome.NotFound, check.Outcome);
        Assert.Null(check.PdfValue);
        Assert.Equal($"BT-84: the PDF does not show the IBAN {Iban} of the invoice XML.", check.Message);
    }

    [Fact]
    public void Buyer_and_tax_representative_vat_ids_are_own_values()
    {
        var invoice = TestInvoices.Simple() with
        {
            Buyer = TestInvoices.Simple().Buyer with { VatIdentifier = "DE987654321" },
            TaxRepresentative = new TaxRepresentative { Name = "Steuer Vertretung GmbH", VatIdentifier = "DE111222333" },
        };
        var lines = Without(s_simple, "USt-IdNr.").Concat(["Käufer: DE 987 654 321", "Vertreter: DE.111.222.333"]).ToArray();

        var report = ConsistencyCheck.Check(invoice, Text(lines));

        Assert.Equal(PdfConsistencyOutcome.NotFound, Term(report, "BT-31").Outcome);
        Assert.Equal(PdfConsistencyOutcome.Found, Term(report, "BT-48").Outcome);
    }

    [Fact]
    public void Several_ibans_are_one_check()
    {
        var invoice = TestInvoices.Simple() with
        {
            PaymentInstructions = TestInvoices.Simple().PaymentInstructions! with
            {
                CreditTransfers = [new CreditTransfer { Iban = Iban }, new CreditTransfer { ProprietaryId = "123" }, new CreditTransfer { Iban = OtherIban }],
            },
        };

        var found = Term(ConsistencyCheck.Check(invoice, Text(Without(s_simple, "IBAN").Append("IBAN: DE89370400440532013000").ToArray())), "BT-84");
        var notFound = Term(ConsistencyCheck.Check(invoice, Text(Without(s_simple, "IBAN"))), "BT-84");

        Assert.Equal(PdfConsistencyOutcome.Found, found.Outcome);
        Assert.Equal($"{Iban}, {OtherIban}", found.XmlValue);
        Assert.Equal(PdfConsistencyOutcome.NotFound, notFound.Outcome);
        Assert.Equal($"BT-84: the PDF shows none of the IBANs {Iban}, {OtherIban} of the invoice XML.", notFound.Message);
    }

    [Fact]
    public void Gross_total_of_a_non_eur_invoice_is_information()
    {
        var checks = ConsistencyCheck.Compare(TestInvoices.Simple() with { CurrencyCode = "CHF" }, Text([]));

        Assert.Equal(IssueSeverity.Information, checks.Single(x => x.Term == "BT-112").Severity);
    }

    private static DocumentText Text(params string[][] pages)
        => new([.. pages.Select((lines, index) => Page(index + 1, lines))], TextReadability.Readable);

    private static DocumentText WithPages(string[] lines, params PageText[] more)
        => new([Page(1, lines), .. more], TextReadability.Readable);

    private static PageText Page(int number, string[] lines)
        => new(number, [.. lines], lines.Sum(x => x.Count(c => c != ' ')), 0, 0, IsReadable: true);

    private static PageText ImageOnly(int number) => new(number, [], 0, 0, 1, IsReadable: true);

    private static string[] Without(string[] lines, params string[] prefixes)
        => [.. lines.Where(line => !prefixes.Any(prefix => line.StartsWith(prefix, StringComparison.Ordinal)))];

    private static PdfConsistencyCheck Term(PdfConsistencyReport report, string term) => report.Checks.Single(x => x.Term == term);

    private static void AssertNotCheckable(PdfConsistencyReport report, PdfConsistencyNotCheckableReason reason, string notice)
    {
        Assert.Equal(PdfConsistencyStatus.NotCheckable, report.Status);
        Assert.Equal(reason, report.NotCheckableReason);
        Assert.Empty(report.Checks);
        Assert.Equal([notice], report.Notices);
    }
}
