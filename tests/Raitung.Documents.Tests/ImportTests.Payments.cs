using System.Xml.Linq;
using Raitung.Cii;
using Raitung.Tests;
using Raitung.Ubl;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Documents.Tests;

public sealed partial class ImportTests
{
    private const string DebitedIban = "DE75512108001245126199";

    [Theory]
    [InlineData(true, "380")]
    [InlineData(false, "380")]
    [InlineData(false, "381")]
    public void Direct_debit_card_and_transfers_that_are_kept_give_no_findings(bool cii, string type)
    {
        var bytes = Bytes(WithPayments(cii, type));
        var report = ReadBoth(bytes);
        Assert.Equal(new DirectDebit { MandateReference = "MANDATE", CreditorIdentifier = "DE98ZZZ09999999999", DebitedAccountIdentifier = DebitedIban },
            report.Invoice.PaymentInstructions!.DirectDebit);
        Assert.NotNull(report.Invoice.PaymentInstructions.Card);
        Assert.Equal(2, report.Invoice.PaymentInstructions.CreditTransfers.Count);

        // The fixture has several methods with the same code, which the report names since the first release.
        Assert.All(report.Findings, f => Assert.Equal((ImportEffect.Collapsed, "BT-81"), (f.Effect, f.Field?.Term)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_place_of_a_ubl_creditor_id_is_not_a_loss(bool seller, bool payee)
    {
        foreach (var type in new[] { "380", "381" })
        {
            var xml = WithPayments(cii: false, type);
            xml.Descendants(s_cac + "PartyIdentification").Where(e => (string?)e.Element(s_cbc + "ID")!.Attribute("schemeID") == "SEPA").Remove();
            var party = xml.Element(s_cac + "AccountingSupplierParty")!.Element(s_cac + "Party")!;
            party.Element(s_cac + "PostalAddress")!.AddBeforeSelf(seller ? Creditor("SELLER") : null);
            xml.Element(s_cac + "PaymentMeans")!.AddBeforeSelf(new XElement(s_cac + "PayeeParty",
                payee ? Creditor("PAYEE") : null, new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "Payee"))));

            var report = ReadBoth(Bytes(xml));
            Assert.Equal(payee ? "PAYEE" : "SELLER", report.Invoice.PaymentInstructions!.DirectDebit!.CreditorIdentifier);
            var findings = report.Findings.Where(f => f.Field?.Term != "BT-81").ToArray();
            if (seller && payee)
            {
                var finding = Assert.Single(findings);
                Assert.Equal((ImportEffect.Collapsed, new InvoiceField("PaymentInstructions.DirectDebit.CreditorIdentifier", "BT-90")), (finding.Effect, finding.Field));
                Assert.Contains("/AccountingSupplierParty[1]/", finding.SourcePath, StringComparison.Ordinal);
            }
            else
            {
                Assert.Empty(findings);
            }
        }

        static XElement Creditor(string id) => new(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "sepa"), id));
    }

    [Theory]
    [InlineData("SELLER", null, CreditorIdentifierParty.Seller)]
    [InlineData(null, "PAYEE", null)]
    [InlineData("SAME", "SAME", CreditorIdentifierParty.SellerAndPayee)]
    [InlineData("SELLER", "PAYEE", null)]
    [InlineData(null, null, null)]
    [InlineData("", "", null)]
    public void A_ubl_creditor_id_stays_with_its_party_after_an_edit(string? seller, string? payee, CreditorIdentifierParty? party)
    {
        foreach (var type in new[] { "380", "381" })
        {
            var xml = WithPayments(cii: false, type);
            xml.Descendants(s_cac + "PartyIdentification").Where(e => (string?)e.Element(s_cbc + "ID")!.Attribute("schemeID") == "SEPA").Remove();
            xml.Element(s_cac + "AccountingSupplierParty")!.Element(s_cac + "Party")!.Element(s_cac + "PostalAddress")!.AddBeforeSelf(Creditor(seller));
            xml.Element(s_cac + "PaymentMeans")!.AddBeforeSelf(new XElement(s_cac + "PayeeParty",
                Creditor(payee), new XElement(s_cac + "PartyName", new XElement(s_cbc + "Name", "Payee"))));

            var invoice = UblReader.Read(Bytes(xml));
            Assert.Equal(party, invoice.PaymentInstructions!.DirectDebit!.CreditorIdentifierParty);
            var edited = UblWriter.ToBytes(invoice with { BuyerReference = "Edited" });
            Assert.Equal([seller == payee || payee is null ? NullIfEmpty(seller) : null, NullIfEmpty(payee)], Places(edited));
            Assert.Equal(invoice.PaymentInstructions.DirectDebit.CreditorIdentifierParty, UblReader.Read(edited).PaymentInstructions!.DirectDebit!.CreditorIdentifierParty);

            // CII has one place for the identifier. The preview names the party and never calls the identifier lost.
            var lost = CiiWriter.Preview(invoice).Findings.Where(f => f.Field.Term == "BT-90").Select(f => (f.Effect, f.Field.Path));
            Assert.Equal(party is null ? [] : [(ExportEffect.Omitted, "PaymentInstructions.DirectDebit.CreditorIdentifierParty")], lost);
            var difference = InvoiceComparer.Compare(invoice, CiiReader.Read(CiiWriter.ToBytes(invoice))).Where(d => d.Before?.Term == "BT-90");
            Assert.Equal(party is null ? 0 : 1, difference.Count());
        }

        static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
        static XElement? Creditor(string? id) => id is null ? null : new(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "SEPA"), id));
    }

    [Fact]
    public void A_new_creditor_id_goes_to_the_payee_or_else_the_seller_unless_the_model_says_otherwise()
    {
        var debit = new DirectDebit { MandateReference = "M", CreditorIdentifier = "ID" };
        var payee = new Payee { Name = "Payee" };
        Invoice With(Payee? payee, CreditorIdentifierParty? party) => Raitung.Tests.XRechnungInvoices.Simple() with
        {
            Payee = payee, PaymentInstructions = new() { TypeCode = "59", DirectDebit = debit with { CreditorIdentifierParty = party } },
        };
        Assert.Equal(["ID", null], Places(UblWriter.ToBytes(With(null, null))));
        Assert.Equal([null, "ID"], Places(UblWriter.ToBytes(With(payee, null))));
        Assert.Equal(["ID", null], Places(UblWriter.ToBytes(With(payee, CreditorIdentifierParty.Seller))));
        Assert.Equal(["ID", "ID"], Places(UblWriter.ToBytes(With(payee, CreditorIdentifierParty.SellerAndPayee))));
        Assert.Empty(InvoiceComparer.Compare(With(payee, null), With(payee, CreditorIdentifierParty.Payee)));

        var without = With(null, CreditorIdentifierParty.Payee);
        Assert.Contains(UblWriter.Preview(without).Findings, f => f is { Effect: ExportEffect.RejectedByWriter, Field.Term: "BT-90" });
        Assert.Throws<InvalidOperationException>(() => UblWriter.ToBytes(without));
    }

    private static string?[] Places(byte[] ubl)
    {
        var root = Parse(ubl);
        return [.. new[] { root.Element(s_cac + "AccountingSupplierParty")!.Element(s_cac + "Party"), root.Element(s_cac + "PayeeParty") }
            .Select(p => p?.Elements(s_cac + "PartyIdentification").Elements(s_cbc + "ID").SingleOrDefault(id => (string?)id.Attribute("schemeID") == "SEPA")?.Value)];
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Competing_ubl_mandates_and_a_buyer_creditor_id_are_reported(string type)
    {
        var xml = WithPayments(cii: false, type);
        var mandate = xml.Descendants(s_cac + "PaymentMandate").First();
        var method = mandate.Parent!;
        foreach (var other in method.ElementsAfterSelf(s_cac + "PaymentMeans").Descendants(s_cac + "PaymentMandate").ToArray())
        {
            other.Remove();
        }

        method.AddAfterSelf(new XElement(s_cac + "PaymentMeans", new XElement(s_cbc + "PaymentMeansCode", "59"), new XElement(mandate)));
        mandate.Element(s_cac + "PayerFinancialAccount")!.Remove();
        xml.Element(s_cac + "AccountingCustomerParty")!.Element(s_cac + "Party")!.AddFirst(
            new XElement(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "SEPA"), "hidden")));

        var report = ReadBoth(Bytes(xml));
        Assert.Null(report.Invoice.PaymentInstructions!.DirectDebit!.DebitedAccountIdentifier);
        Assert.Equal(
            [
                (ImportEffect.Omitted, new InvoiceField("Buyer.Identifiers", "BT-46")),
                (ImportEffect.Collapsed, new InvoiceField("PaymentInstructions.DirectDebit.MandateReference", "BT-89")),
                (ImportEffect.Omitted, new InvoiceField("PaymentInstructions.DirectDebit.DebitedAccountIdentifier", "BT-91")),
            ],
            report.Findings.Where(f => f.Field?.Term != "BT-81").Select(f => (f.Effect, f.Field!)));
        Assert.DoesNotContain(DebitedIban, report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Competing_cii_accounts_and_cards_and_lost_bank_details_are_reported()
    {
        var xml = WithPayments(cii: true, "380");
        var first = xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").First(m => m.Element(s_ram + "PayerPartyDebtorFinancialAccount") is not null);
        first.Element(s_ram + "PayerPartyDebtorFinancialAccount")!.Add(new XElement(s_ram + "AccountName", "hidden"));
        first.Add(new XElement(s_ram + "PayerSpecifiedDebtorFinancialInstitution", new XElement(s_ram + "BICID", "hidden")));
        var last = xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").Last();
        last.AddAfterSelf(new XElement(last.Name, new XElement(s_ram + "TypeCode", "59"),
            new XElement(s_ram + "ApplicableTradeSettlementFinancialCard", new XElement(s_ram + "ID", "hidden")),
            new XElement(s_ram + "PayerPartyDebtorFinancialAccount", new XElement(s_ram + "IBANID", "hidden"))));

        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal(DebitedIban, report.Invoice.PaymentInstructions!.DirectDebit!.DebitedAccountIdentifier);
        Assert.Equal(
            [
                (ImportEffect.Omitted, "BG-19", "PayerPartyDebtorFinancialAccount[1]/AccountName[1]"),
                (ImportEffect.Omitted, "BG-19", "PayerSpecifiedDebtorFinancialInstitution[1]/BICID[1]"),
                (ImportEffect.Collapsed, "BG-18", "ApplicableTradeSettlementFinancialCard[1]"),
                (ImportEffect.Collapsed, "BT-91", "PayerPartyDebtorFinancialAccount[1]/IBANID[1]"),
            ],
            report.Findings.Where(f => f.Field?.Term != "BT-81")
                .Select(f => (f.Effect, f.Field?.Term, f.SourcePath[(f.SourcePath.IndexOf("PaymentMeans[", StringComparison.Ordinal) + 16)..])));
        Assert.DoesNotContain("hidden", report.Findings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_cii_card_does_not_stand_for_a_later_one()
    {
        var xml = WithPayments(cii: true, "380");
        var card = xml.Descendants(s_ram + "ApplicableTradeSettlementFinancialCard").First();
        var full = new XElement(card);
        card.RemoveNodes();
        var last = xml.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").Last();
        last.AddAfterSelf(new XElement(last.Name, new XElement(s_ram + "TypeCode", "59"), full));
        var report = ReadBoth(Bytes(xml));
        Assert.Equal(string.Empty, report.Invoice.PaymentInstructions!.Card!.PrimaryAccountNumber);
        var finding = Assert.Single(report.Findings, f => f.Field?.Term == "BG-18");
        Assert.Equal(ImportEffect.Omitted, finding.Effect);
    }

    [Theory]
    [InlineData("380")]
    [InlineData("381")]
    public void Lost_details_of_a_ubl_debited_account_are_omitted_and_a_blank_buyer_creditor_id_is_not(string type)
    {
        var xml = WithPayments(cii: false, type);
        xml.Descendants(s_cac + "PayerFinancialAccount").First().Add(new XElement(s_cbc + "Name", "hidden"),
            new XElement(s_cac + "FinancialInstitutionBranch", new XElement(s_cbc + "ID", "hidden")));
        xml.Element(s_cac + "AccountingCustomerParty")!.Element(s_cac + "Party")!.AddFirst(
            new XElement(s_cac + "PartyIdentification", new XElement(s_cbc + "ID", new XAttribute("schemeID", "SEPA"))));
        var report = ReadBoth(Bytes(xml));
        Assert.True(report.IsComplete);
        Assert.Equal([(ImportEffect.Omitted, "BG-19"), (ImportEffect.Omitted, "BG-19")],
            report.Findings.Where(f => f.Field?.Term != "BT-81").Select(f => (f.Effect, f.Field?.Term)));
    }

    [Fact]
    public void A_german_routing_code_is_lost_and_is_neither_iban_nor_bic()
    {
        var xml = WithPayments(cii: true, "380");
        var institutions = xml.Descendants(s_ram + "PayeeSpecifiedCreditorFinancialInstitution").ToArray();
        institutions[0].Add(new XElement(s_ram + "GermanBankleitzahlID", "10020030"));
        institutions[1].Add(new XElement(s_ram + "AustrianBankleitzahlID", " "));
        var report = ReadBoth(Bytes(xml));
        var finding = Assert.Single(report.Findings, f => f.Field?.Term != "BT-81");
        Assert.Equal((ImportEffect.Omitted, new InvoiceField("PaymentInstructions.CreditTransfers[0]", "BG-17")), (finding.Effect, finding.Field));
        Assert.EndsWith("/PayeeSpecifiedCreditorFinancialInstitution[1]/GermanBankleitzahlID[1]", finding.SourcePath, StringComparison.Ordinal);
        Assert.True(InvoiceReader.Open(Bytes(xml)).AssessConversion().HasChanges);

        // An institution without an account is a credit transfer of its own. The reader merges repeated accounts of one
        // method, so their place in the model cannot be told.
        institutions[0].Element(s_ram + "GermanBankleitzahlID")!.Remove();
        var account = institutions[0].Parent!.Element(s_ram + "PayeePartyCreditorFinancialAccount")!;
        var copy = new XElement(account);
        account.Remove();
        Assert.DoesNotContain(ReadBoth(Bytes(xml)).Findings, f => f.Field?.Term != "BT-81");
        institutions[0].AddBeforeSelf(copy, new XElement(copy));
        var merged = ReadBoth(Bytes(xml)).Findings.Where(f => f.Field?.Term != "BT-81").ToArray();
        Assert.Equal([ImportEffect.Unassessed, ImportEffect.Unassessed], merged.Select(f => f.Effect));
        Assert.All(merged, f => Assert.Contains("PayeePartyCreditorFinancialAccount", f.SourcePath, StringComparison.Ordinal));
    }

    [Fact]
    public void Values_that_a_blank_one_displaces_are_omitted_and_an_empty_card_is_no_loss()
    {
        // The fixture has several methods with the same code (BT-81).
        static ImportFinding[] Others(InvoiceImportReport report) => [.. report.Findings.Where(f => f.Field?.Term != "BT-81")];
        var ubl = WithPayments(cii: false, "380");
        var mandate = ubl.Descendants(s_cac + "PaymentMandate").First();
        mandate.Element(s_cbc + "ID")!.AddAfterSelf(new XElement(s_cbc + "ID"));
        var account = mandate.Element(s_cac + "PayerFinancialAccount")!;
        account.Element(s_cbc + "ID")!.AddAfterSelf(new XElement(s_cbc + "ID"));
        account.Add(new XElement(s_cac + "FinancialInstitutionBranch", new XElement(s_cbc + "Name", "hidden"),
            new XElement(s_cac + "FinancialInstitution", new XElement(s_cbc + "ID", "hidden"), new XElement(s_cbc + "Name", "hidden"))));
        var report = ReadBoth(Bytes(ubl));
        Assert.Null(report.Invoice.PaymentInstructions!.DirectDebit!.MandateReference);
        Assert.Null(report.Invoice.PaymentInstructions.DirectDebit.DebitedAccountIdentifier);
        Assert.Equal(["BT-89", "BT-91", "BG-19", "BG-19", "BG-19"], Others(report).Select(f => f.Field?.Term));
        Assert.All(Others(report), f => Assert.Equal(ImportEffect.Omitted, f.Effect));

        var cii = WithPayments(cii: true, "380");
        var means = cii.Descendants(s_ram + "SpecifiedTradeSettlementPaymentMeans").ToArray();
        means[^1].Elements(s_ram + "ApplicableTradeSettlementFinancialCard").Remove();
        means[^1].Element(s_ram + "TypeCode")!.AddAfterSelf(new XElement(s_ram + "ApplicableTradeSettlementFinancialCard", new XElement(s_ram + "ID")));
        Assert.True(means.Length > 1);
        Assert.Empty(Others(ReadBoth(Bytes(cii))));

        XNamespace foreign = "urn:example:cards";
        var marker = new XElement(foreign + "Revoked");
        means[^1].Element(s_ram + "ApplicableTradeSettlementFinancialCard")!.Add(marker);
        Assert.Equal(ImportEffect.UnsupportedExtension, Assert.Single(Others(ReadBoth(Bytes(cii)))).Effect);
        marker.Remove();

        // Within one method the last card and account count, even if they are empty.
        var method = means.Single(m => m.Descendants(s_ram + "CardholderName").Any());
        var card = method.Element(s_ram + "ApplicableTradeSettlementFinancialCard")!;
        var blankCard = new XElement(card.Name, new XElement(s_ram + "ID"));
        card.AddAfterSelf(blankCard);
        var debited = cii.Descendants(s_ram + "PayerPartyDebtorFinancialAccount").First().Element(s_ram + "IBANID")!;
        var blankId = new XElement(debited.Name);
        debited.AddAfterSelf(blankId);
        Assert.Equal([(ImportEffect.Omitted, "ApplicableTradeSettlementFinancialCard[1]"), (ImportEffect.Omitted, "IBANID[1]")],
            Others(ReadBoth(Bytes(cii))).Where(f => f.SourcePath.EndsWith("Card[1]", StringComparison.Ordinal) || f.Field?.Term == "BT-91")
                .Select(f => (f.Effect, f.SourcePath.Split('/')[^1])).Order());
        blankCard.Remove();
        blankId.Remove();
        var creditor = cii.Descendants(s_ram + "CreditorReferenceID").Single();
        creditor.AddAfterSelf(new XElement(s_ram + "CreditorReferenceID"));
        var finding = Assert.Single(Others(ReadBoth(Bytes(cii))));
        Assert.Equal((ImportEffect.Omitted, "BT-90"), (finding.Effect, finding.Field?.Term));
    }

    [Fact]
    public void Third_party_payments_are_separate_from_the_paid_amount()
    {
        var model = XRechnungInvoices.Simple();
        var invoice = XRechnungInvoice.PrepareExtension(model with
        {
            ThirdPartyPayments = [new ThirdPartyPayment { Type = "Fee", Amount = 10m, Description = "hidden" }, new ThirdPartyPayment { Type = "Fee", Amount = 10m, Description = "hidden" }],
            Totals = model.Totals with { AmountDue = model.Totals.AmountDue + 20m },
        });
        var xml = Parse(UblWriter.ToBytes(invoice));
        if (TestInputs.Cen is not null)
        {
            var validator = new InvoiceValidator(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });
            var verdict = validator.Validate(Bytes(xml));
            Assert.True(verdict.IsValid, verdict.ToString());
        }

        var kept = ReadBoth(Bytes(xml));
        Assert.Equal(2, kept.Invoice.ThirdPartyPayments.Count);
        Assert.Null(kept.Invoice.Totals.PrepaidAmount);
        Assert.Empty(kept.Findings);

        var second = xml.Elements(s_cac + "PrepaidPayment").Last();
        second.Element(s_cbc + "PaidAmount")!.SetAttributeValue("currencyID", " USD ");
        second.Add(new XElement(s_cbc + "PaidDate", "2026-01-01"));
        Assert.Equal(
            [(ImportEffect.Changed, new InvoiceField("ThirdPartyPayments[1].CurrencyCode", "BT-DEX-002")), (ImportEffect.Unassessed, new InvoiceField("ThirdPartyPayments[1]", "BG-DEX-09"))],
            ReadBoth(Bytes(xml)).Findings.Select(f => (f.Effect, f.Field!)));

        // Outside the extension the reader skips the group.
        xml.Element(s_cbc + "CustomizationID")!.Value = model.SpecificationIdentifier!;
        var other = ReadBoth(Bytes(xml));
        Assert.Empty(other.Invoice.ThirdPartyPayments);
        Assert.Equal([(ImportEffect.Unassessed, "PrepaidPayment[1]"), (ImportEffect.Unassessed, "PrepaidPayment[2]")],
            other.Findings.Select(f => (f.Effect, f.SourcePath.Split('/')[^1])));
    }

    private static XElement WithPayments(bool cii, string type)
    {
        var model = XRechnungInvoices.Simple() with
        {
            TypeCode = type,
            PaymentInstructions = new PaymentInstructions
            {
                TypeCode = "59",
                Card = new PaymentCard { PrimaryAccountNumber = "1234", HolderName = "Erika Beispiel" },
                CreditTransfers =
                [
                    new CreditTransfer { Iban = "DE02120300000000202051", AccountName = "Konto 1", ServiceProviderIdentifier = "BYLADEM1001" },
                    new CreditTransfer { Iban = "DE02120300000000202051", AccountName = "Konto 1", ServiceProviderIdentifier = "BYLADEM1001" },
                ],
                DirectDebit = new DirectDebit { MandateReference = "MANDATE", CreditorIdentifier = "DE98ZZZ09999999999", DebitedAccountIdentifier = DebitedIban },
            },
        };
        return Parse(cii ? CiiWriter.ToBytes(model) : UblWriter.ToBytes(model));
    }
}
