using System.Text;
using Raitung.Cii;
using Raitung.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

/// <summary>Where the writer puts the terms whose UBL binding is not one-to-one, and what it refuses to write.</summary>
public sealed class UblWriterTests
{
    [Fact]
    public void A_third_party_payment_cannot_store_a_currency_without_its_amount()
    {
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple()) with
        {
            ThirdPartyPayments = [new ThirdPartyPayment { CurrencyCode = "USD" }],
        };
        var exception = Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice));
        Assert.Contains("BT-DEX-002", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Writers_reject_a_target_that_would_drop_extension_terms_before_writing(bool subLine)
    {
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var line = invoice.Lines[0];
        invoice = subLine
            ? invoice with { Lines = [line with { SubLines = [new SubInvoiceLine { Id = "1.1", Item = line.Item, NetAmount = 0m, VatCategoryCode = line.VatCategoryCode }] }] }
            : invoice with { ThirdPartyPayments = [new ThirdPartyPayment { Type = "Fee", Amount = 5m, Description = "Survey" }] };

        using var output = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => CiiWriter.Write(invoice, output));
        Assert.Throws<InvalidOperationException>(() => UblWriter.Write(invoice with { TypeCode = "381" }, output));
        Assert.Throws<InvalidOperationException>(() => UblWriter.Write(XRechnungInvoice.Prepare(invoice), output));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void The_UBL_binding_cannot_discard_EXTENDED_prices_or_adjustments_even_on_XRechnung_sub_lines()
    {
        var sample = TestInvoices.Adjustments();
        var detail = sample.Lines[0];
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var line = invoice.Lines[0];
        var sub = new SubInvoiceLine { Id = "1.1", Item = line.Item, NetAmount = 0m, VatCategoryCode = line.VatCategoryCode };
        var change = TestInvoices.PriceDecrease().Lines[0].Price;
        foreach (var price in new[]
        {
            line.Price with { NetPriceVariations = change.NetPriceVariations },
            line.Price with { GrossPriceVariations = change.GrossPriceVariations },
            line.Price with { EffectiveNetPrice = change.EffectiveNetPrice },
            line.Price with { GrossPrice = 113m, Adjustments = detail.Price.Adjustments },
            line.Price with { GrossPrice = 113m, GrossPriceIncludingVat = 134.47m },
            line.Price with { NetPriceVat = detail.Price.NetPriceVat },
        })
        {
            Reject(invoice with { Lines = [line with { Price = price }] }, "BG-29");
            Reject(invoice with { Lines = [line with { SubLines = [sub with { Price = price }] }] }, "BG-29");
        }

        Reject(invoice with { Lines = [line with { SubLines = [sub with { Allowances = detail.Allowances }] }] }, "BT-X-625");
        Reject(invoice with { Lines = [line with { SubLines = [sub with { NetAmount = null }] }] }, "BT-131");
        Reject(invoice with { Lines = [line with { SubLines = [sub with { VatCategoryCode = null }] }] }, "BT-151");
        Reject(invoice with { Lines = [line with { SubLines = [sub with { Price = new() { NetPrice = null } }] }] }, "BT-146");
        Reject(invoice with { Lines = [line with { AmountIncludingVat = 1190m }] }, "BT-X-330");
        Reject(invoice with { Lines = [line with { SubtypeCode = "GROUP" }] }, "BT-X-8");
        Reject(invoice with { Lines = [line with { ParentLineId = "G" }] }, "BT-X-304");
        Reject(invoice with { Lines = [line with { VatExemptionReason = "A" }] }, "BT-X-96");
        Reject(invoice with { Lines = [line with { Charges = detail.Charges }] }, "BT-193");
        Reject(invoice with { Charges = sample.Charges }, "BT-177");
        Reject(invoice with { Allowances = sample.Allowances }, "BT-X-627");
        Reject(invoice with { VatBreakdown = sample.VatBreakdown }, "BT-X-629");
        Reject(invoice with { LogisticsServiceCharges = sample.LogisticsServiceCharges }, "BG-X-42");

        static void Reject(Invoice supplied, string term)
        {
            using var output = new MemoryStream();
            var error = Assert.Throws<InvalidOperationException>(() => UblWriter.Write(supplied, output));
            Assert.Contains(term, error.Message, StringComparison.Ordinal);
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void An_invoice_carries_due_date_and_project_reference_in_their_own_elements()
    {
        var text = Write(TestInvoices.Full());

        Assert.Contains("<cbc:DueDate>2027-01-02</cbc:DueDate>", text, StringComparison.Ordinal);
        Assert.Contains("<cac:ProjectReference>\n    <cbc:ID>PRJ-42</cbc:ID>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PaymentDueDate", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Project Apollo", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_credit_note_carries_the_due_date_in_the_payment_means_and_the_project_as_document_reference()
    {
        var text = Write(TestInvoices.FullCreditNote());

        Assert.Contains("<cbc:PaymentDueDate>2027-01-02</cbc:PaymentDueDate>", text, StringComparison.Ordinal);
        Assert.Equal(1, Count(text, "<cbc:PaymentDueDate>"));
        Assert.DoesNotContain("<cbc:DueDate>", text, StringComparison.Ordinal);
        Assert.Contains("<cbc:ID>PRJ-42</cbc:ID>\n    <cbc:DocumentTypeCode>50</cbc:DocumentTypeCode>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ProjectReference", text, StringComparison.Ordinal);
        Assert.Contains("<cbc:TaxPointDate>2026-11-30</cbc:TaxPointDate>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_vat_point_date_code_is_written_as_untdid_2005()
    {
        var text = Write(TestInvoices.Full());

        Assert.Contains("<cbc:DescriptionCode>3</cbc:DescriptionCode>", text, StringComparison.Ordinal);
        Assert.Equal("5", UblReader.Read(Encoding.UTF8.GetBytes(text)).VatPointDateCode);
    }

    [Fact]
    public void Note_subject_codes_are_written_as_a_prefix()
    {
        Assert.Contains("<cbc:Note>#AAI#Delivery terms: free on board.</cbc:Note>", Write(TestInvoices.Full()), StringComparison.Ordinal);
    }

    [Fact]
    public void Card_mandate_and_payment_means_name_go_into_the_first_payment_means_only()
    {
        var text = Write(TestInvoices.Full());

        Assert.Equal(2, Count(text, "<cac:PaymentMeans>"));
        Assert.Equal(1, Count(text, "<cbc:PaymentMeansCode name=\"SEPA credit transfer\">58</cbc:PaymentMeansCode>"));
        Assert.Equal(1, Count(text, "<cbc:PaymentMeansCode>58</cbc:PaymentMeansCode>"));
        Assert.Equal(1, Count(text, "<cac:CardAccount>"));
        Assert.Contains($"<cbc:NetworkID>{UblWriter.UnknownCardNetwork}</cbc:NetworkID>", text, StringComparison.Ordinal);
        Assert.Equal(1, Count(text, "<cac:PaymentMandate>"));
        Assert.Equal(2, Count(text, "<cbc:PaymentID>RE-2026-0042</cbc:PaymentID>"));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(" ", "\n")]
    public void An_empty_card_leaves_no_trace_although_its_network_is_a_placeholder(string number, string? holder)
    {
        var sample = XRechnungInvoices.Simple();
        var withoutCard = sample with { PaymentInstructions = sample.PaymentInstructions! with { Card = null } };
        var withEmptyCard = sample with
        {
            PaymentInstructions = sample.PaymentInstructions! with { Card = new PaymentCard { PrimaryAccountNumber = number, HolderName = holder } },
        };

        Assert.Equal(Write(withoutCard), Write(withEmptyCard));
        Assert.Null(UblReader.Read(UblWriter.ToBytes(withEmptyCard)).PaymentInstructions!.Card);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_card_with_a_holder_needs_its_number(string number)
    {
        var sample = XRechnungInvoices.Simple();
        var card = new PaymentCard { PrimaryAccountNumber = number, HolderName = "Muster" };
        var invoice = sample with { PaymentInstructions = new PaymentInstructions { TypeCode = "48", Card = card } };

        var exception = Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice));
        Assert.Contains("BT-87", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_creditor_identifier_goes_to_the_payee_when_there_is_one()
    {
        var withPayee = Write(XRechnungInvoices.Full());
        var withoutPayee = Write(XRechnungInvoices.Full() with { Payee = null });

        Assert.Contains("<cac:PayeeParty>\n    <cac:PartyIdentification>\n      <cbc:ID schemeID=\"SEPA\">DE98ZZZ09999999999</cbc:ID>", withPayee, StringComparison.Ordinal);
        Assert.Equal(1, Count(withPayee, "schemeID=\"SEPA\""));
        Assert.Contains("<cac:AccountingSupplierParty>\n    <cac:Party>\n      <cbc:EndpointID schemeID=\"EM\">rechnung@muster.example</cbc:EndpointID>\n      <cac:PartyIdentification>\n        <cbc:ID schemeID=\"SEPA\">", withoutPayee, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sales_order_reference_alone_gets_a_placeholder_order_number()
    {
        var invoice = TestInvoices.Simple() with { SalesOrderReference = "SO-1" };

        var text = Write(invoice);

        Assert.Contains($"<cac:OrderReference>\n    <cbc:ID>{UblWriter.NoPurchaseOrder}</cbc:ID>\n    <cbc:SalesOrderID>SO-1</cbc:SalesOrderID>", text, StringComparison.Ordinal);
        Assert.Equal(invoice, UblReader.Read(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void A_contact_department_becomes_the_contact_name()
    {
        var text = Write(TestInvoices.Full());

        Assert.Contains("<cac:Contact>\n        <cbc:Name>Purchasing</cbc:Name>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Attachments_are_embedded_as_base64_with_mime_code_and_file_name()
    {
        var text = Write(TestInvoices.Full());

        var expected = Convert.ToBase64String("%PDF-1.7\n% Rechnungswerk test attachment\n"u8);
        Assert.Contains($"<cbc:EmbeddedDocumentBinaryObject mimeCode=\"application/pdf\" filename=\"timesheet-11.pdf\">{expected}</cbc:EmbeddedDocumentBinaryObject>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_vat_accounting_currency_gets_a_second_tax_total()
    {
        var text = Write(TestInvoices.Full());

        Assert.Contains("<cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode>", text, StringComparison.Ordinal);
        Assert.Contains("<cac:TaxTotal>\n    <cbc:TaxAmount currencyID=\"USD\">201.85</cbc:TaxAmount>\n  </cac:TaxTotal>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_preceding_invoice_without_number_is_refused()
    {
        var invoice = TestInvoices.CreditNote() with { PrecedingInvoices = [new PrecedingInvoiceReference { IssueDate = new DateOnly(2026, 1, 1) }] };

        Assert.Contains("BT-25", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void A_supporting_document_without_reference_is_refused()
    {
        var invoice = TestInvoices.Simple() with { SupportingDocuments = [new SupportingDocument { Description = "No reference" }] };

        Assert.Contains("BT-122", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void A_credit_transfer_with_iban_and_proprietary_identifier_is_refused()
    {
        var invoice = TestInvoices.Simple() with
        {
            PaymentInstructions = TestInvoices.SepaTransfer with
            {
                CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202051", ProprietaryId = "123" }],
            },
        };

        Assert.Contains("BT-84", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void A_credit_note_with_due_date_but_without_payment_means_is_refused()
    {
        var invoice = TestInvoices.CreditNote() with { PaymentDueDate = new DateOnly(2027, 1, 2) };

        Assert.Contains("BT-9", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void Payment_data_without_payment_means_code_is_refused()
    {
        var invoice = TestInvoices.Simple() with { PaymentInstructions = TestInvoices.SepaTransfer with { TypeCode = null } };

        Assert.Contains("BT-81", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void A_vat_breakdown_without_total_vat_is_refused()
    {
        var invoice = TestInvoices.Simple();
        invoice = invoice with { Totals = invoice.Totals with { VatTotal = null } };

        Assert.Contains("BT-110", Refused(invoice), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_to_a_stream_gives_the_same_bytes()
    {
        using var stream = new MemoryStream();

        UblWriter.Write(TestInvoices.Full(), stream);

        Assert.Equal(UblWriter.ToBytes(TestInvoices.Full()), stream.ToArray());
    }

    [Theory]
    [InlineData("380", false)]
    [InlineData("381", true)]
    [InlineData(" 81 ", true)]
    [InlineData("384", false)]
    [InlineData("396", true)]
    [InlineData(null, false)]
    public void Credit_note_type_codes_follow_br_cl_01(string? typeCode, bool creditNote)
    {
        Assert.Equal(creditNote, UblDocumentTypes.IsCreditNote(typeCode));
    }

    private static string Write(Invoice invoice) => Encoding.UTF8.GetString(UblWriter.ToBytes(invoice));

    private static string Refused(Invoice invoice) =>
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(invoice)).Message;

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
