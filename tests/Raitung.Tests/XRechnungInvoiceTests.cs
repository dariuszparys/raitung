using Raitung.CodeLists;
using Raitung.XRechnung;

namespace Raitung.Tests;

/// <summary>
/// <see cref="XRechnungInvoice"/>: the profile choice and the check of the BR-DE data. The verdicts of the real rules
/// on the written samples are tested in Raitung.Ubl.Tests (with the CEN rules).
/// </summary>
public sealed class XRechnungInvoiceTests
{
    [Fact]
    public void Prepare_sets_the_specification_identifier_and_the_business_process()
    {
        var invoice = XRechnungInvoice.Prepare(TestInvoices.Simple());

        Assert.Equal("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", invoice.SpecificationIdentifier);
        Assert.Equal("urn:fdc:peppol.eu:2017:poacc:billing:01:1.0", invoice.BusinessProcessType);
        Assert.Same(InvoiceProfiles.XRechnung, XRechnungInvoice.Profile);
    }

    [Fact]
    public void Prepare_keeps_a_given_business_process()
    {
        var invoice = XRechnungInvoice.Prepare(TestInvoices.Simple() with { BusinessProcessType = "urn:example:process" });

        Assert.Equal("urn:example:process", invoice.BusinessProcessType);
    }

    [Fact]
    public void Preparing_the_extension_sets_its_identifier_and_preserves_a_custom_process()
    {
        var extension = XRechnungInvoice.PrepareExtension(TestInvoices.Simple());
        Assert.Equal(XRechnungInvoice.ExtensionSpecificationIdentifier, extension.SpecificationIdentifier);
        Assert.Equal(XRechnungInvoice.Profile.BusinessProcessType, extension.BusinessProcessType);
        Assert.Equal("urn:example:process", XRechnungInvoice.PrepareExtension(extension with { BusinessProcessType = "urn:example:process" }).BusinessProcessType);
    }

    [Fact]
    public void Extension_checks_preserve_payment_precision_and_check_its_required_fields()
    {
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple()) with
        {
            ThirdPartyPayments =
            [
                new ThirdPartyPayment(),
                new ThirdPartyPayment { Type = "Fee", Amount = 2.000m, CurrencyCode = "USD", Description = "Survey" },
            ],
        };
        Assert.Equal(["BR-DEX-10", "BR-DEX-11", "BR-DEX-12", "BR-DEX-14", "BR-DEX-13", "BR-DEX-14"], RuleIds(invoice));
    }

    [Fact]
    public void Extension_checks_compare_each_parent_with_its_direct_children()
    {
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var line = invoice.Lines[0];
        var leaf = new SubInvoiceLine { Id = "1.1.1", NetAmount = line.NetAmount - 1m, Item = line.Item, VatCategoryCode = line.VatCategoryCode };
        var group = leaf with { Id = "1.1", NetAmount = line.NetAmount, SubLines = [leaf] };
        var issue = Assert.Single(XRechnungInvoice.Check(invoice with { Lines = [line with { SubLines = [group] }] }));
        Assert.Equal("BR-DEX-02", issue.RuleId);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);

        group = group with { SubLines = [leaf with { NetAmount = line.NetAmount }] };
        Assert.Empty(XRechnungInvoice.Check(invoice with { Lines = [line with { SubLines = [group] }] }));

        // An amount that is missing is not zero.
        group = group with { SubLines = [.. group.SubLines, leaf with { Id = "1.1.2", NetAmount = null }] };
        Assert.Equal("BR-DEX-02", Assert.Single(XRechnungInvoice.Check(invoice with { Lines = [line with { SubLines = [group] }] })).RuleId);
    }

    [Theory]
    [InlineData("application/xml", true)]
    [InlineData("application/pdf", true)]
    [InlineData("text/html", false)]
    public void Extension_checks_the_attachment_mime_type(string mime, bool allowed)
    {
        var invoice = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple()) with
        {
            SupportingDocuments = [new SupportingDocument
            {
                Reference = "schedule",
                Attachment = new Attachment { MimeCode = mime, FileName = "schedule", Content = "test"u8.ToArray() },
            }],
        };
        Assert.Equal(allowed ? [] : ["BR-DEX-01"], RuleIds(invoice));
    }

    [Theory]
    [MemberData(nameof(XRechnungInvoices.GeneratedNames), MemberType = typeof(XRechnungInvoices))]
    public void The_xrechnung_samples_pass_the_check(string name)
    {
        Assert.Empty(XRechnungInvoice.Check(XRechnungInvoices.Generated[name]()));
    }

    [Fact]
    public void An_en16931_invoice_lacks_the_buyer_reference_and_the_xrechnung_identifier()
    {
        var issues = XRechnungInvoice.Check(TestInvoices.Simple());

        Assert.Equal(["BR-DE-15", "BR-DE-21", "PEPPOL-EN16931-R001"], issues.Select(issue => issue.RuleId));
        Assert.Equal([IssueSeverity.Error, IssueSeverity.Warning, IssueSeverity.Error], issues.Select(issue => issue.Severity));
        Assert.All(issues, issue => Assert.Equal(IssueKind.BusinessRule, issue.Kind));
    }

    [Fact]
    public void Missing_seller_contact_and_addresses_are_reported()
    {
        var invoice = XRechnungInvoices.Simple() with
        {
            Seller = TestInvoices.Seller with { Contact = null, Address = new PostalAddress { CountryCode = "DE" } },
            Buyer = TestInvoices.Buyer with { Address = new PostalAddress { CountryCode = "DE" }, ElectronicAddress = null },
            Delivery = new Delivery { Address = new PostalAddress { CountryCode = "DE" } },
            PaymentInstructions = null,
        };

        Assert.Equal(
            ["BR-DE-1", "BR-DE-2", "BR-DE-3", "BR-DE-4", "BR-DE-8", "BR-DE-9", "BR-DE-10", "BR-DE-11", "BR-DE-TMP-32", "PEPPOL-EN16931-R010"],
            RuleIds(invoice));
    }

    [Fact]
    public void Incomplete_and_malformed_seller_contacts_are_reported()
    {
        var empty = XRechnungInvoices.Simple() with { Seller = TestInvoices.Seller with { Contact = new Contact() } };
        var malformed = XRechnungInvoices.Simple() with
        {
            Seller = TestInvoices.Seller with { Contact = new Contact { Name = "Sales", Telephone = "ext. 1", Email = "sales@muster" } },
        };

        Assert.Equal(["BR-DE-5", "BR-DE-6", "BR-DE-7", "BR-DE-27", "BR-DE-28"], RuleIds(empty));
        Assert.Equal(["BR-DE-27", "BR-DE-28"], RuleIds(malformed));
        Assert.All(XRechnungInvoice.Check(malformed), issue => Assert.Equal(IssueSeverity.Warning, issue.Severity));
    }

    [Theory]
    [InlineData("Sales", null, true)]
    [InlineData(null, "Sales department", true)]
    [InlineData(" ", "Sales department", true)]
    [InlineData("Sales", "Sales department", true)]
    [InlineData(null, null, false)]
    [InlineData(" ", "\n", false)]
    public void A_department_can_be_the_seller_contact_point(string? name, string? department, bool given)
    {
        var seller = XRechnungInvoices.Simple().Seller;
        var invoice = XRechnungInvoices.Simple() with
        {
            Seller = seller with { Contact = seller.Contact! with { Name = name, DepartmentName = department } },
        };

        Assert.Equal(given ? [] : ["BR-DE-5"], RuleIds(invoice));
    }

    [Fact]
    public void A_vat_breakdown_without_rate_and_a_seller_without_tax_identifiers_are_reported()
    {
        var invoice = XRechnungInvoices.Simple();
        invoice = invoice with
        {
            Seller = invoice.Seller with { VatIdentifier = null },
            VatBreakdown = [invoice.VatBreakdown[0] with { Rate = null }],
        };

        Assert.Equal(["BR-DE-14", "BR-DE-16"], RuleIds(invoice));
        Assert.Empty(XRechnungInvoice.Check(invoice with
        {
            Seller = invoice.Seller with { TaxRegistrationIdentifier = "30/123/45678" },
            VatBreakdown = XRechnungInvoices.Simple().VatBreakdown,
        }));
    }

    [Theory]
    [InlineData("380", null)]
    [InlineData("384", "BR-DE-26")]
    [InlineData("383", "BR-DE-17")]
    public void Type_codes_outside_the_xrechnung_list_and_corrections_without_reference_are_warned_about(string typeCode, string? ruleId)
    {
        var issues = XRechnungInvoice.Check(XRechnungInvoices.Simple() with { TypeCode = typeCode });

        Assert.Equal(ruleId is null ? [] : [ruleId], issues.Select(issue => issue.RuleId));
        Assert.All(issues, issue => Assert.Equal(IssueSeverity.Warning, issue.Severity));
    }

    [Theory]
    [InlineData("Payable within 30 days.", true)]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#\n", true)]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#\n#SKONTO#TAGE=28#PROZENT=1.00#BASISBETRAG=100.00#\n", true)]
    [InlineData("Terms\n#SKONTO#TAGE=14#PROZENT=2.00#\n", true)]
    [InlineData("#SKONTO#TAGE=14#PROZENT=2.00#", false)] // no line break after the cash discount line
    [InlineData("#SKONTO#TAGE=14#PROZENT=2#\n", false)]
    [InlineData("#skonto#TAGE=14#PROZENT=2.00#\n", false)]
    public void Cash_discount_lines_are_checked(string terms, bool wellFormed)
    {
        var issues = XRechnungInvoice.Check(XRechnungInvoices.Simple() with { PaymentTerms = terms });

        Assert.Equal(wellFormed ? [] : ["BR-DE-18"], issues.Select(issue => issue.RuleId));
    }

    [Fact]
    public void Payment_means_must_match_the_payment_data()
    {
        var card = new PaymentCard { PrimaryAccountNumber = "1234" };
        var debit = new DirectDebit { MandateReference = "M-1", CreditorIdentifier = "DE98ZZZ09999999999", DebitedAccountIdentifier = "DE75512108001245126199" };
        var transfer = new CreditTransfer { Iban = "DE02120300000000202051" };

        Assert.Equal(["BR-DE-19", "BR-DE-23-a", "BR-DE-23-b"], RuleIds(Payment(new PaymentInstructions { TypeCode = "58", Card = card })));
        Assert.Equal(["BR-DE-24-a", "BR-DE-24-b"], RuleIds(Payment(new PaymentInstructions { TypeCode = "48", CreditTransfers = [transfer] })));
        Assert.Equal(["BR-DE-20", "BR-DE-25-a", "BR-DE-25-b", "PEPPOL-EN16931-R061"], RuleIds(Payment(new PaymentInstructions { TypeCode = "59", CreditTransfers = [transfer] })));
        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "54", Card = card })));
        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "59", DirectDebit = debit })));
        Assert.Equal(["BR-DE-30", "BR-DE-31"], RuleIds(Payment(new PaymentInstructions { TypeCode = "59", DirectDebit = new DirectDebit { MandateReference = "M-1" } })).Where(id => id!.StartsWith("BR-DE-3", StringComparison.Ordinal)));
    }

    [Fact]
    public void Every_credit_transfer_needs_an_account_that_reaches_the_document()
    {
        var full = new CreditTransfer { Iban = "DE02120300000000202051" };
        CreditTransfer[] withoutAccount =
        [
            new CreditTransfer(),
            new CreditTransfer { Iban = " ", AccountName = "", ProprietaryId = "\n" },
            new CreditTransfer { ServiceProviderIdentifier = "BYLADEM1001" },
        ];

        foreach (var empty in withoutAccount)
        {
            Assert.Equal(["BR-DE-23-a"], RuleIds(Payment(new PaymentInstructions { TypeCode = "30", CreditTransfers = [empty] })));
            Assert.Equal(["BR-DE-23-a"], RuleIds(Payment(new PaymentInstructions { TypeCode = "30", CreditTransfers = [full, empty] })));
            Assert.Equal(["BR-DE-19", "BR-DE-23-a"], RuleIds(Payment(new PaymentInstructions { TypeCode = "58", CreditTransfers = [empty] })));
        }

        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "30", CreditTransfers = [full, full] })));
        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "30", CreditTransfers = [new CreditTransfer { ProprietaryId = "4711" }] })));
        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "30", CreditTransfers = [new CreditTransfer { AccountName = "Muster GmbH" }] })));
    }

    [Theory]
    [InlineData("48", "BR-DE-24-b")]
    [InlineData("54", "BR-DE-24-b")]
    [InlineData("55", "BR-DE-24-b")]
    [InlineData("59", "BR-DE-25-b")]
    public void An_empty_credit_transfer_is_not_reported_as_forbidden(string typeCode, string ruleId)
    {
        Invoice With(params CreditTransfer[] transfers) => Payment(new PaymentInstructions
        {
            TypeCode = typeCode,
            CreditTransfers = [.. transfers],
            Card = typeCode == "59" ? null : new PaymentCard { PrimaryAccountNumber = "1234" },
            DirectDebit = typeCode != "59" ? null : new DirectDebit { MandateReference = "M-1", CreditorIdentifier = "DE98ZZZ09999999999", DebitedAccountIdentifier = "DE75512108001245126199" },
        });

        Assert.Empty(RuleIds(With(new CreditTransfer())));
        Assert.Empty(RuleIds(With(new CreditTransfer { Iban = " ", AccountName = "", ProprietaryId = "\n", ServiceProviderIdentifier = " " })));
        Assert.Equal([ruleId], RuleIds(With(new CreditTransfer { AccountName = "Muster GmbH" })));
        Assert.Equal([ruleId], RuleIds(With(new CreditTransfer { ServiceProviderIdentifier = "BYLADEM1001" }))); // written in UBL

        // Each transfer gets a payment means of its own, and the second one has no card and no debited account.
        Assert.Equal([ruleId], RuleIds(With(new CreditTransfer(), new CreditTransfer())));
    }

    [Fact]
    public void An_empty_payment_card_is_not_reported_as_forbidden()
    {
        var transfer = new CreditTransfer { Iban = "DE02120300000000202051" };
        var debit = new DirectDebit { MandateReference = "M-1", CreditorIdentifier = "DE98ZZZ09999999999", DebitedAccountIdentifier = "DE75512108001245126199" };
        var empty = new PaymentCard { PrimaryAccountNumber = " ", HolderName = "" };
        var holder = new PaymentCard { PrimaryAccountNumber = "", HolderName = "Muster" };

        foreach (var typeCode in new[] { "30", "58" })
        {
            Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = typeCode, CreditTransfers = [transfer], Card = empty })));
            Assert.Equal(["BR-DE-23-b"], RuleIds(Payment(new PaymentInstructions { TypeCode = typeCode, CreditTransfers = [transfer], Card = holder })));
        }

        Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = "59", DirectDebit = debit, Card = empty })));
        Assert.Equal(["BR-DE-25-b"], RuleIds(Payment(new PaymentInstructions { TypeCode = "59", DirectDebit = debit, Card = holder })));
    }

    [Fact]
    public void An_empty_payment_card_counts_as_missing()
    {
        foreach (var typeCode in new[] { "48", "54", "55" })
        {
            Assert.Equal(["BR-DE-24-a"], RuleIds(Payment(new PaymentInstructions { TypeCode = typeCode, Card = new PaymentCard { PrimaryAccountNumber = " ", HolderName = "" } })));
            Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = typeCode, Card = new PaymentCard { PrimaryAccountNumber = "1234" } })));
            Assert.Empty(RuleIds(Payment(new PaymentInstructions { TypeCode = typeCode, Card = new PaymentCard { PrimaryAccountNumber = "", HolderName = "Muster" } })));
        }
    }

    [Fact]
    public void An_empty_preceding_invoice_reference_does_not_make_a_correction_complete()
    {
        static Invoice Correction(params PrecedingInvoiceReference[] references) =>
            XRechnungInvoices.Simple() with { TypeCode = "384", PrecedingInvoices = [.. references] };

        Assert.Equal(["BR-DE-26"], RuleIds(Correction(new PrecedingInvoiceReference())));
        Assert.Equal(["BR-DE-26"], RuleIds(Correction(new PrecedingInvoiceReference { Number = " " })));
        Assert.Empty(RuleIds(Correction(new PrecedingInvoiceReference { IssueDate = new DateOnly(2026, 1, 2) })));
        Assert.Empty(RuleIds(Correction(new PrecedingInvoiceReference { Number = " " }, new PrecedingInvoiceReference { Number = "RE-1" })));
    }

    [Theory]
    [InlineData("DE02120300000000202051", true)]
    [InlineData("DE02 1203 0000 0000 2020 51", true)]
    [InlineData("GB82WEST12345698765432", true)]
    [InlineData("DE02120300000000202052", false)]
    [InlineData("123456789", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Ibans_are_checked_by_mod_97(string? value, bool valid)
    {
        Assert.Equal(valid, XRechnungInvoice.IsIban(value));
    }

    [Fact]
    public void A_wrong_iban_is_warned_about()
    {
        var issues = XRechnungInvoice.Check(Payment(new PaymentInstructions
        {
            TypeCode = "58",
            CreditTransfers = [new CreditTransfer { Iban = "DE02120300000000202052" }],
        }));

        var issue = Assert.Single(issues);
        Assert.Equal("BR-DE-19", issue.RuleId);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
    }

    [Fact]
    public void Duplicate_attachment_file_names_are_reported()
    {
        var attachment = new Attachment { MimeCode = "application/pdf", FileName = "a.pdf", Content = new byte[] { 1 } };
        var invoice = XRechnungInvoices.Simple() with
        {
            SupportingDocuments =
            [
                new SupportingDocument { Reference = "1", Attachment = attachment },
                new SupportingDocument { Reference = "2", Attachment = attachment },
            ],
        };

        Assert.Equal(["BR-DE-22"], RuleIds(invoice));

        // The rule compares file names that are given; the writers leave a blank one out.
        var nameless = invoice.SupportingDocuments.Select(document => document with { Attachment = attachment with { FileName = " " } });
        Assert.Empty(RuleIds(invoice with { SupportingDocuments = [.. nameless] }));
    }

    [Fact]
    public void Attachment_file_names_that_differ_only_in_case_are_warned_about()
    {
        SupportingDocument Document(string name) => new()
        {
            Reference = name,
            Attachment = new Attachment { MimeCode = "application/pdf", FileName = name, Content = new byte[] { 1 } },
        };

        var invoice = XRechnungInvoices.Simple() with { SupportingDocuments = [Document("bill.pdf"), Document("BILL.PDF")] };

        var issue = Assert.Single(XRechnungInvoice.Check(invoice));
        Assert.Null(issue.RuleId);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Contains("BT-125", issue.Message, StringComparison.Ordinal);
        Assert.Empty(XRechnungInvoice.Check(invoice with { SupportingDocuments = [Document("bill.pdf"), Document("plan.pdf")] }));
    }

    [Theory]
    [InlineData("https://muster.example/specifications/1", true)]
    [InlineData("ftp://muster.example/a.pdf", true)]
    [InlineData("urn:example:document", true)]
    [InlineData("muster.example/specifications/1", false)]
    [InlineData("/specifications/1", false)]
    public void External_document_locations_must_be_absolute_urls(string location, bool valid)
    {
        var invoice = XRechnungInvoices.Simple() with { SupportingDocuments = [new SupportingDocument { Reference = "1", ExternalLocation = location }] };

        Assert.Equal(valid ? [] : ["BR-TMP-2"], RuleIds(invoice));
    }

    [Fact]
    public void A_buyer_reference_of_leitweg_form_with_wrong_check_digits_is_warned_about()
    {
        var issue = Assert.Single(XRechnungInvoice.Check(XRechnungInvoices.Simple() with { BuyerReference = "04011000-12345-34" }));

        Assert.Null(issue.RuleId);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Contains("Leitweg-ID", issue.Message, StringComparison.Ordinal);
        Assert.Empty(XRechnungInvoice.Check(XRechnungInvoices.Simple() with { BuyerReference = "ORDER-4711" }));
    }

    [Theory]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", true)]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0", true)]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9", true)]
    [InlineData("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_2.3", false)]
    [InlineData("urn:cen.eu:en16931:2017", false)]
    [InlineData(null, false)]
    public void Xrechnung_identifiers_are_recognized(string? identifier, bool expected)
    {
        Assert.Equal(expected, XRechnungInvoice.IsXRechnung(identifier));
    }

    private static Invoice Payment(PaymentInstructions payment) => XRechnungInvoices.Simple() with { PaymentInstructions = payment };

    private static string?[] RuleIds(Invoice invoice) => XRechnungInvoice.Check(invoice).Select(issue => issue.RuleId).ToArray();
}
