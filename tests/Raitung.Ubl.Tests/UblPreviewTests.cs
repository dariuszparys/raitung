using Raitung.Calculation;
using Raitung.CodeLists;
using Raitung.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

public sealed class UblPreviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_documented_changes_match_the_actual_write_and_read(bool credit)
    {
        var sample = credit ? TestInvoices.CreditNote() : TestInvoices.Simple();
        var line = sample.Lines[0];
        var invoice = sample with
        {
            Seller = sample.Seller with { Contact = new Contact { Name = "Contact", DepartmentName = "Accounts" } },
            Buyer = sample.Buyer with { Contact = new Contact { DepartmentName = "Purchasing" } },
            Project = new ProjectReference { Id = "P", Name = "Custom name" },
            PaymentInstructions = TestInvoices.SepaTransfer with
            {
                CreditTransfers = [new CreditTransfer { Iban = "proprietary" }, new CreditTransfer { ProprietaryId = "DE00 0000 0000 0000 0000 00" }],
            },
            Lines = [line, line with { Id = "2", Price = line.Price with { PriceDiscount = 0m, GrossPrice = line.Price.NetPrice } }],
        };
        var xml = UblWriter.ToBytes(invoice);
        var report = UblWriter.Preview(invoice);
        Assert.Equal(invoice.SpecificationIdentifier, report.SpecificationIdentifier);
        Assert.False(report.HasWriteBlocker);
        Assert.Equal(6, report.Findings.Count);
        Expect(report, ExportEffect.Omitted, "Seller.Contact.DepartmentName", "BT-41");
        Expect(report, ExportEffect.Normalized, "Buyer.Contact.DepartmentName", "BT-56", "Buyer.Contact.Name");
        Expect(report, ExportEffect.Normalized, "Project.Name", null, "Project.Name");
        Expect(report, ExportEffect.Normalized, "PaymentInstructions.CreditTransfers[0].Iban", "BT-84", "PaymentInstructions.CreditTransfers[0].ProprietaryId");
        Expect(report, ExportEffect.Normalized, "PaymentInstructions.CreditTransfers[1].ProprietaryId", "BT-84", "PaymentInstructions.CreditTransfers[1].Iban");
        Expect(report, ExportEffect.Omitted, "Lines[1].Price.PriceDiscount", "BT-147");
        Assert.Equal(report, UblWriter.Preview(invoice));
        Assert.DoesNotContain("DE00", string.Join(" ", report.Findings), StringComparison.Ordinal);
        Assert.Equal(xml, UblWriter.ToBytes(invoice));
        Assert.Equal("Accounts", invoice.Seller.Contact!.DepartmentName);
        var result = UblReader.Read(xml);
        Assert.Equal("Purchasing", result.Buyer.Contact!.Name);
        Assert.Equal(ProjectReference.DefaultName, result.Project!.Name);
        Assert.Null(result.Lines[1].Price.PriceDiscount);
        AssertMatches(report, invoice, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_zero_without_gross_price_and_already_canonical_fields_survive(bool credit)
    {
        var sample = credit ? TestInvoices.CreditNote() : TestInvoices.Simple();
        var line = sample.Lines[0];
        var invoice = sample with
        {
            Project = new ProjectReference { Id = "P" },
            PaymentInstructions = TestInvoices.SepaTransfer with
            {
                CreditTransfers = [new CreditTransfer { Iban = "DE00 0000 0000 0000 0000 00" }, new CreditTransfer { ProprietaryId = "local" }],
            },
            Lines =
            [
                line with { Price = line.Price with { PriceDiscount = 0m } },
                line with { Id = "2", Price = line.Price with { GrossPrice = line.Price.NetPrice } },
                line with { Id = "3", Price = line.Price with { PriceDiscount = 1m, GrossPrice = line.Price.NetPrice + 1m } },
            ],
        };
        Assert.Empty(UblWriter.Preview(invoice).Findings);
        Assert.Equal(invoice, UblReader.Read(UblWriter.ToBytes(invoice)));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Predictions_account_for_the_sample_round_trips(string name)
    {
        var model = UblSamples.All[name]();
        var prediction = UblWriter.Preview(model);
        Assert.False(prediction.HasWriteBlocker);
        AssertMatches(prediction, model, UblReader.Read(UblWriter.ToBytes(model)));
    }

    [Fact]
    public void An_identifier_that_exists_only_in_CII_is_reported()
    {
        foreach (var profile in InvoiceProfiles.All)
        {
            foreach (var identifier in profile.AlternativeIdentifiers.Prepend(profile.SpecificationIdentifier))
            {
                var report = UblWriter.Preview(TestInvoices.Simple() with { SpecificationIdentifier = identifier });
                Assert.False(report.HasWriteBlocker);
                if (profile == InvoiceProfiles.En16931 || profile == InvoiceProfiles.XRechnung)
                {
                    Assert.Empty(report.Findings);
                }
                else
                {
                    Assert.Single(report.Findings);
                    Expect(report, ExportEffect.UnsupportedByProfile, "SpecificationIdentifier", "BT-24");
                }
            }
        }

        // Identifiers outside the known profiles, such as Peppol's, stay the caller's choice.
        foreach (var identifier in new[]
        {
            XRechnungInvoice.ExtensionSpecificationIdentifier, XRechnungInvoice.CvdSpecificationIdentifier,
            "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0",
        })
        {
            Assert.Empty(UblWriter.Preview(TestInvoices.Simple() with { SpecificationIdentifier = identifier }).Findings);
        }
    }

    [Fact]
    public void Account_classification_uses_the_trimmed_identifier_and_the_returned_slot()
    {
        var invoice = TestInvoices.Simple() with
        {
            PaymentInstructions = TestInvoices.SepaTransfer with
            {
                CreditTransfers = [new CreditTransfer(), new CreditTransfer { ProprietaryId = "  DE00000000000000000000  " }],
            },
        };
        var report = UblWriter.Preview(invoice);
        Expect(report, ExportEffect.Normalized, "PaymentInstructions.CreditTransfers[1].ProprietaryId", "BT-84", "PaymentInstructions.CreditTransfers[0].Iban");
        Assert.Equal("DE00000000000000000000", Assert.Single(UblReader.Read(UblWriter.ToBytes(invoice)).PaymentInstructions!.CreditTransfers).Iban);
    }

    [Fact]
    public void Invalid_combinations_and_unavailable_bindings_are_distinct()
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0];
        var invoice = sample with
        {
            PrecedingInvoices = [new PrecedingInvoiceReference { Number = "1" }, new PrecedingInvoiceReference()],
            SupportingDocuments = [new SupportingDocument()],
            PaymentInstructions = TestInvoices.SepaTransfer with { CreditTransfers = [new CreditTransfer { Iban = "both", ProprietaryId = "second" }] },
            VatBreakdown = [sample.VatBreakdown[0] with { TaxAmount = null }],
            Totals = sample.Totals with { LineNetTotal = null, VatTotalInAccountingCurrency = 1m },
            Lines = [line with { Price = line.Price with { BaseQuantityUnitCode = "HUR" } }],
        };
        var report = Blocked(invoice, ExportEffect.InvalidInput);
        Expect(report, ExportEffect.InvalidInput, "PrecedingInvoices[1].Number", "BT-25");
        Expect(report, ExportEffect.InvalidInput, "SupportingDocuments[0].Reference", "BT-122");
        Expect(report, ExportEffect.InvalidInput, "PaymentInstructions.CreditTransfers[0].ProprietaryId", "BT-84");
        Expect(report, ExportEffect.InvalidInput, "VatBreakdown[0].TaxAmount", "BT-117");
        Expect(report, ExportEffect.InvalidInput, "Totals.LineNetTotal", "BT-106");
        Expect(report, ExportEffect.InvalidInput, "VatAccountingCurrencyCode", "BT-6");
        Expect(report, ExportEffect.InvalidInput, "Lines[0].Price.BaseQuantityUnitCode", "BT-150");
        Expect(Blocked(sample with { Totals = sample.Totals with { VatTotal = null } }, ExportEffect.InvalidInput),
            ExportEffect.InvalidInput, "Totals.VatTotal", "BT-110");

        var unsupported = Blocked(TestInvoices.PriceDecrease(), ExportEffect.RejectedByWriter);
        Expect(unsupported, ExportEffect.RejectedByWriter, "Lines[0].Price.NetPriceVariations[0].TypeCode", "BT-X-618");
        var extended = Blocked(TestInvoices.Adjustments(), ExportEffect.RejectedByWriter);
        Expect(extended, ExportEffect.RejectedByWriter, "LogisticsServiceCharges[0]", "BG-X-42");
        Expect(extended, ExportEffect.RejectedByWriter, "Lines[0].AmountIncludingVat", "BT-X-330");
        Expect(extended, ExportEffect.RejectedByWriter, "VatBreakdown[0].TaxableAmountIncludingVat", "BT-X-629");
    }

    [Fact]
    public void An_allowance_or_charge_without_an_amount_blocks_writing_at_every_level()
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0];
        var document = new DocumentAllowanceCharge { Reason = "Discount", VatCategoryCode = "S", VatRate = 19m };
        var detail = new LineAllowanceCharge { Reason = "Discount" };
        foreach (var (invoice, path, term) in new[]
        {
            (sample with { Allowances = [document] }, "Allowances[0].Amount", "BT-92"),
            (sample with { Charges = [document] }, "Charges[0].Amount", "BT-99"),
            (sample with { Lines = [line with { Allowances = [detail] }] }, "Lines[0].Allowances[0].Amount", "BT-136"),
            (sample with { Lines = [line with { Charges = [detail] }] }, "Lines[0].Charges[0].Amount", "BT-141"),
        })
        {
            Expect(Blocked(invoice, ExportEffect.InvalidInput), ExportEffect.InvalidInput, path, term);
        }

        // The calculator doesn't add up sub-lines, but it fills in a percentage at any depth and keeps a supplied amount.
        var extension = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var top = extension.Lines[0];
        var percentage = detail with { BaseAmount = 50m, Percentage = 10m };
        var child = new SubInvoiceLine { Id = "a", Item = top.Item, NetAmount = 0m, VatCategoryCode = top.VatCategoryCode, Allowances = [percentage] };
        child = child with { SubLines = [child with { Id = "b", Allowances = [], Charges = [percentage, percentage with { Amount = 7m }] }] };
        var nested = extension with { Lines = [top with { SubLines = [child] }] };
        Expect(UblWriter.Preview(nested), ExportEffect.InvalidInput, "Lines[0].SubLines[0].Allowances[0].Amount", "BT-136");
        Expect(Blocked(nested, ExportEffect.InvalidInput), ExportEffect.InvalidInput, "Lines[0].SubLines[0].SubLines[0].Charges[0].Amount", "BT-141");
        var returned = UblReader.Read(UblWriter.ToBytes(InvoiceCalculator.Calculate(nested))).Lines[0].SubLines[0];
        Assert.Equal(5m, Assert.Single(returned.Allowances).Amount);
        Assert.Equal([5m, 7m], returned.SubLines[0].Charges.Select(item => item.Amount));
    }

    [Fact]
    public void Extension_terms_respect_document_type_and_nested_occurrences()
    {
        var sample = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple());
        var line = sample.Lines[0];
        var child = new SubInvoiceLine { Id = "a", Item = line.Item, NetAmount = 0m, VatCategoryCode = line.VatCategoryCode };
        var grandchild = child with { Id = "b", Price = line.Price with { PriceDiscount = 0m, GrossPrice = line.Price.NetPrice } };
        var invoice = sample with
        {
            TypeCode = "81",
            Lines = [line with { SubLines = [child with { SubLines = [grandchild] }] }],
            ThirdPartyPayments = [new ThirdPartyPayment { Amount = 2m, CurrencyCode = sample.CurrencyCode }],
        };
        var report = UblWriter.Preview(invoice);
        Assert.False(report.HasWriteBlocker);
        Expect(report, ExportEffect.Omitted, "Lines[0].SubLines[0].SubLines[0].Price.PriceDiscount", "BT-147");
        Expect(report, ExportEffect.Omitted, "ThirdPartyPayments[0].CurrencyCode", "BT-DEX-002");
        AssertMatches(report, invoice, UblReader.Read(UblWriter.ToBytes(invoice)));
        var incomplete = invoice with { Lines = [line with { SubLines = [child with { NetAmount = null, Price = new() { NetPrice = null } }] }] };
        Expect(Blocked(incomplete, ExportEffect.InvalidInput), ExportEffect.InvalidInput, "Lines[0].SubLines[0].NetAmount", "BT-131");
        Expect(UblWriter.Preview(incomplete), ExportEffect.InvalidInput, "Lines[0].SubLines[0].Price.NetPrice", "BT-146");
        foreach (var target in new[] { invoice with { TypeCode = "381" }, XRechnungInvoice.Prepare(invoice) })
        {
            var unsupported = Blocked(target, ExportEffect.RejectedByWriter);
            Expect(unsupported, ExportEffect.RejectedByWriter, "Lines[0].SubLines[0]", "BG-DEX-01");
            Expect(unsupported, ExportEffect.RejectedByWriter, "ThirdPartyPayments[0]", "BG-DEX-09");
        }
    }

    [Fact]
    public void A_card_holder_without_card_number_is_a_write_blocker_but_an_empty_card_is_not()
    {
        static Invoice With(PaymentCard card) =>
            TestInvoices.Simple() with { PaymentInstructions = new PaymentInstructions { TypeCode = "48", Card = card } };

        Expect(
            Blocked(With(new PaymentCard { PrimaryAccountNumber = " ", HolderName = "Muster" }), ExportEffect.InvalidInput),
            ExportEffect.InvalidInput,
            "PaymentInstructions.Card.PrimaryAccountNumber",
            "BT-87");
        Assert.False(UblWriter.Preview(With(new PaymentCard { PrimaryAccountNumber = " ", HolderName = "" })).HasWriteBlocker);
        Assert.False(UblWriter.Preview(With(new PaymentCard { PrimaryAccountNumber = "1234" })).HasWriteBlocker);
    }

    [Fact]
    public void Credit_note_due_date_requires_a_payment_means_code()
    {
        var model = TestInvoices.CreditNote() with { PaymentDueDate = new DateOnly(2027, 1, 1) };
        Expect(Blocked(model, ExportEffect.InvalidInput), ExportEffect.InvalidInput, "PaymentInstructions.TypeCode", "BT-81");
        Assert.Empty(UblWriter.Preview(model with { TypeCode = "380" }).Findings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Contact_text_project_identifiers_and_order_placeholders_follow_the_selected_syntax(bool credit)
    {
        var sample = credit ? TestInvoices.CreditNote() : TestInvoices.Simple();
        var model = sample with
        {
            Project = new ProjectReference { Id = " P " },
            Buyer = sample.Buyer with { Contact = new Contact { Name = "First\r\nLast", DepartmentName = "Team" } },
            Seller = sample.Seller with { Contact = new Contact { Name = "  ", DepartmentName = "Desk" } },
            PurchaseOrderReference = "NA",
            SalesOrderReference = "S",
        };
        var report = UblWriter.Preview(model);
        Expect(report, ExportEffect.Normalized, "Buyer.Contact.Name", "BT-56", "Buyer.Contact.Name");
        Expect(report, ExportEffect.Omitted, "Buyer.Contact.DepartmentName", "BT-56");
        Expect(report, ExportEffect.Normalized, "Seller.Contact.DepartmentName", "BT-41", "Seller.Contact.Name");
        Expect(report, ExportEffect.Omitted, "PurchaseOrderReference", "BT-13");
        AssertMatches(report, model, UblReader.Read(UblWriter.ToBytes(model)));
    }

    [Fact]
    public void Empty_text_and_files_are_omitted_but_totals_are_not_checked_or_changed()
    {
        var sample = TestInvoices.Simple();
        var line = sample.Lines[0];
        var model = sample with
        {
            Lines = [line with { Item = line.Item with { Description = "", BuyerIdentifier = " " } }],
            SupportingDocuments = [new SupportingDocument
            {
                Reference = "DOC", Attachment = new Attachment { Content = ReadOnlyMemory<byte>.Empty, FileName = "test.txt", MimeCode = "text/plain" },
            }],
            Totals = sample.Totals with { AmountDue = -15m },
        };
        var report = UblWriter.Preview(model);
        Assert.Equal(3, report.Findings.Count);
        Expect(report, ExportEffect.Omitted, "Lines[0].Item.Description", "BT-154");
        Expect(report, ExportEffect.Omitted, "Lines[0].Item.BuyerIdentifier", "BT-156");
        Expect(report, ExportEffect.Omitted, "SupportingDocuments[0].Attachment", "BT-125");
        var returned = UblReader.Read(UblWriter.ToBytes(model));
        Assert.Null(returned.SupportingDocuments[0].Attachment);
        Assert.Null(returned.Lines[0].Item.Description);
        Assert.Null(returned.Lines[0].Item.BuyerIdentifier);
        Assert.Equal(-15m, returned.Totals.AmountDue);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Account_line_endings_change_even_when_the_classification_stays_the_same(bool credit)
    {
        var model = (credit ? TestInvoices.CreditNote() : TestInvoices.Simple()) with
        {
            PaymentInstructions = TestInvoices.SepaTransfer with
            {
                CreditTransfers = [new CreditTransfer { ProprietaryId = "abc\rdef" }, new CreditTransfer { ProprietaryId = "xyz\r\nghi" }],
            },
        };
        var prediction = UblWriter.Preview(model);
        Assert.Equal(2, prediction.Findings.Count);
        Assert.All(prediction.Findings, f =>
        {
            Assert.Equal(ExportEffect.Normalized, f.Effect);
            Assert.Equal("BT-84", f.Field.Term);
            Assert.Equal(f.Field, f.TargetField);
        });
        var after = UblReader.Read(UblWriter.ToBytes(model));
        Assert.Equal("abc\ndef", after.PaymentInstructions!.CreditTransfers[0].ProprietaryId);
        AssertMatches(prediction, model, after);
    }

    [Fact]
    public void Third_party_currencies_are_trimmed_before_making_the_invoice_currency_implicit()
    {
        var model = XRechnungInvoice.PrepareExtension(XRechnungInvoices.Simple()) with
        {
            ThirdPartyPayments =
            [
                new ThirdPartyPayment { Amount = 2m, CurrencyCode = " EUR " },
                new ThirdPartyPayment { Amount = 3m, CurrencyCode = " USD " },
                new ThirdPartyPayment { Amount = 4m, CurrencyCode = " " },
                new ThirdPartyPayment { Amount = 5m, CurrencyCode = "USD" },
            ],
        };
        var preview = UblWriter.Preview(model);
        Expect(preview, ExportEffect.Omitted, "ThirdPartyPayments[0].CurrencyCode", "BT-DEX-002");
        Expect(preview, ExportEffect.Normalized, "ThirdPartyPayments[1].CurrencyCode", "BT-DEX-002", "ThirdPartyPayments[1].CurrencyCode");
        Expect(preview, ExportEffect.Omitted, "ThirdPartyPayments[2].CurrencyCode", "BT-DEX-002");
        AssertMatches(preview, model, UblReader.Read(UblWriter.ToBytes(model)));
    }

    private static void AssertMatches(InvoiceExportReport report, Invoice before, Invoice after)
    {
        var predicted = report.Findings.SelectMany(f => new[] { f.Field, f.TargetField }).OfType<InvoiceField>().ToHashSet();
        var observed = InvoiceComparer.Compare(before, after).SelectMany(d => new[] { d.Before, d.After }).OfType<InvoiceField>().ToHashSet();
        Assert.True(observed.SetEquals(predicted), $"Predicted {string.Join(", ", predicted)}, observed {string.Join(", ", observed)}.");
    }

    private static void Expect(InvoiceExportReport report, ExportEffect effect, string path, string? term, string? target = null) =>
        Assert.Contains(report.Findings, f => f.Effect == effect && f.Field == new InvoiceField(path, term)
            && f.TargetField == (target is null ? null : new InvoiceField(target, term)));

    private static InvoiceExportReport Blocked(Invoice model, ExportEffect effect)
    {
        var original = Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(model));
        var report = UblWriter.Preview(model);
        Assert.True(report.HasWriteBlocker);
        Assert.Contains(report.Findings, f => f.Effect == effect);
        using var stream = new MemoryStream();
        Assert.Equal(original.Message, Assert.Throws<InvalidOperationException>(() => UblWriter.Write(model, stream)).Message);
        Assert.Equal(0, stream.Length);
        return report;
    }
}
