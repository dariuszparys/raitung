using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Tests;
using Raitung.Validation;
using Raitung.Validation.Tests;
using Raitung.XRechnung;

namespace Raitung.Ubl.Tests;

/// <summary>
/// Every written UBL document against the bundled UBL 2.1 XSD, and, with the CEN rules, every written UBL document
/// and every written XRechnung CII document against the rules of its KoSIT scenario.
/// </summary>
public sealed class UblValidationTests
{
    private static readonly InvoiceValidator s_formatOnly = new(new InvoiceValidatorOptions { Scenarios = ValidationScenarios.KoSit });

    [Fact]
    public void The_quoted_price_stays_out_of_ordinary_CII_and_UBL_and_survives_EXTENDED()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var quote = new VatInclusiveLine
        {
            Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
            PriceIncludingVat = 9.99m, VatCategoryCode = "S", VatRate = 19m,
        }.Calculate();
        var calculated = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [quote.Line] });
        var cii = CiiWriter.ToBytes(calculated);
        var ubl = UblWriter.ToBytes(calculated);
        var validator = Validator();

        foreach (var output in new[] { cii, ubl })
        {
            var report = validator.Validate(output);
            Assert.True(report.IsValid, string.Join(", ", report.Errors));
        }

        Assert.Equal(quote.Line, CiiReader.Read(cii).Lines[0]);
        Assert.Equal(quote.Line, UblReader.Read(ubl).Lines[0]);
        var extended = InvoiceCalculator.Calculate(TestInvoices.Extended() with { Lines = [quote.ExtendedLine] });
        var xml = CiiWriter.ToBytes(extended, FacturXRelease.V110);
        var result = new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V110 }).Validate(xml);
        Assert.True(result.IsValid, string.Join(", ", result.Errors));
        Assert.Equal(quote.ExtendedLine, CiiReader.Read(xml).Lines[0]);
    }

    [Fact]
    public void Vat_inclusive_lines_with_split_document_adjustments_validate_in_both_syntaxes()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var quote = new VatInclusiveLine
        {
            Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
            PriceIncludingVat = 9.99m, VatCategoryCode = "S", VatRate = 19m,
        };
        var book = quote with { Id = "2", Item = new Item { Name = "Book" }, PriceIncludingVat = 10.70m, VatRate = 7m };
        var basket = TestInvoices.Simple() with { Lines = [quote.Calculate().Line, book.Calculate().Line] };
        ValueList<VatAllocationGroup> groups = [new("S", 19m), new("S", 7m)];
        var discount = AdjustmentAllocation.ForAllowance(basket, new() { Amount = 1.01m, ReasonCode = "95" }, groups);
        var shipping = AdjustmentAllocation.ForCharge(discount.Invoice, new() { Amount = 0.01m, ReasonCode = "FC" }, groups);
        var calculated = InvoiceCalculator.Calculate(shipping.Invoice);

        Assert.Equal([0.55m, 0.46m], calculated.Allowances.Select(a => a.Amount));
        Assert.Equal(7m, Assert.Single(calculated.Charges).VatRate);
        Assert.Equal(17.39m, calculated.Totals.TaxExclusiveTotal);
        Assert.Equal(2.17m, calculated.Totals.VatTotal);
        Assert.Equal(19.56m, calculated.Totals.AmountDue);
        var validator = Validator();
        foreach (var xml in new[] { CiiWriter.ToBytes(calculated), UblWriter.ToBytes(calculated) })
        {
            var report = validator.Validate(xml);
            Assert.True(report.IsValid, string.Join(", ", report.Errors));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconciliation_and_validation_are_independent_after_a_round_trip(bool ubl)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var priced = new VatInclusiveLine
        {
            Id = "1", Quantity = 1m, UnitCode = "H87", Item = new Item { Name = "Notebook" },
            PriceIncludingVat = 9.99m, VatCategoryCode = "S", VatRate = 19m,
        }.Calculate();
        var calculated = InvoiceCalculator.Calculate(TestInvoices.Simple() with { Lines = [priced.Line] });
        var adjusted = InvoiceCalculator.Calculate(calculated with { Totals = calculated.Totals with { RoundingAmount = 0.01m } });
        var invalid = adjusted with { Seller = adjusted.Seller with { VatIdentifier = "123456789" } };
        var validator = Validator();

        Verify(calculated, true, ReconciliationOutcome.QuoteRounding, 9.98m);
        Verify(adjusted, true, ReconciliationOutcome.Match, 9.99m);
        Verify(invalid, false, ReconciliationOutcome.Match, 9.99m);

        void Verify(Invoice model, bool valid, ReconciliationOutcome outcome, decimal payable)
        {
            var bytes = ubl ? UblWriter.ToBytes(model) : CiiWriter.ToBytes(model);
            var report = validator.Validate(bytes);
            Assert.Equal(valid, report.IsValid);
            if (!valid)
            {
                Assert.Contains(report.Errors, finding => finding.RuleId == "BR-CO-09");
            }

            var read = ubl ? UblReader.Read(bytes) : CiiReader.Read(bytes);
            var comparison = InvoiceCalculator.Trace(read).Reconcile(9.99m, priced);
            Assert.Same(read, comparison.Trace.Supplied);
            Assert.Equal(outcome, comparison.Outcome);
            Assert.Equal(9.98m, comparison.Gross.Stored);
            Assert.Equal(payable, comparison.Payable.Calculated);
            Assert.Equal(9.99m - payable, comparison.Payable.ExpectedMinusStored);
            Assert.Equal(bytes, ubl ? UblWriter.ToBytes(read) : CiiWriter.ToBytes(read));
            Assert.Equal(report.Findings, validator.Validate(bytes).Findings);
        }
    }

    [Theory]
    [InlineData("01.04a-INVOICE_uncefact.xml", false)]
    [InlineData("01.04a-INVOICE_ubl.xml", true)]
    [InlineData("01.05_minimal_test_uncefact.xml", false)]
    [InlineData("01.05_minimal_test_ubl.xml", true)]
    public void Recalculated_XRechnung_category_O_keeps_the_breakdown_and_omits_line_rates(string file, bool ubl)
    {
        var directory = TestInputs.CorpusDirectory(ubl ? "ubl-xr-testsuite" : "cii-xr-testsuite");
        Assert.SkipWhen(directory is null, "Run just fetch-test-inputs to get the XRechnung test suite.");
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var xml = File.ReadAllBytes(Path.Combine(directory!, file));
        var invoice = ubl ? UblReader.Read(xml) : CiiReader.Read(xml);

        var calculated = InvoiceCalculator.Calculate(invoice);
        var output = ubl ? UblWriter.ToBytes(calculated) : CiiWriter.ToBytes(calculated);
        var report = Validator().Validate(output);

        Assert.True(report.IsValid, string.Join(", ", report.Errors));
        var read = ubl ? UblReader.Read(output) : CiiReader.Read(output);
        Assert.Equal(invoice.Totals.AmountDue, read.Totals.AmountDue);
        Assert.Equal(invoice.VatBreakdown, read.VatBreakdown);
        Assert.Equal(0m, Assert.Single(read.VatBreakdown).Rate);
        Assert.Equal(invoice.Lines.Count, read.Lines.Count);
        Assert.All(read.Lines, line => Assert.Null(line.VatRate));
        Assert.Equal(calculated, InvoiceCalculator.Calculate(calculated));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_is_valid_against_the_ubl_xsd(string name)
    {
        var invoice = UblSamples.All[name]();

        var report = s_formatOnly.Validate(UblWriter.ToBytes(invoice));

        Assert.Empty(report.FormatFindings);
        Assert.Equal(UblDocumentTypes.IsCreditNote(invoice.TypeCode) ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice, report.Syntax);
        Assert.Equal(ValidationStatus.NotCheckable, report.Status);
        Assert.Equal(NotCheckableReason.RulesNotSupplied, report.NotCheckableReason);
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Written_ubl_is_valid_with_the_cen_rules(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var report = Validator().Validate(UblWriter.ToBytes(invoice));

        Assert.True(report.IsValid, report.ToString());
        Assert.Empty(report.Errors);
        Assert.Equal(ExpectedScenario(invoice, ubl: true), report.Scenario);
    }

    [Theory]
    [MemberData(nameof(UblSamples.XRechnungNames), MemberType = typeof(UblSamples))]
    public void Written_xrechnung_cii_is_valid_with_the_cen_rules(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var report = Validator().Validate(CiiWriter.ToBytes(invoice));

        Assert.True(report.IsValid, report.ToString());
        Assert.Empty(report.Errors);
        Assert.Equal(ValidationScenarios.XRechnungCii, report.Scenario);
    }

    [Theory]
    [MemberData(nameof(UblSamples.XRechnungNames), MemberType = typeof(UblSamples))]
    public void Xrechnung_samples_have_no_xrechnung_issues_and_no_warnings(string name)
    {
        var invoice = UblSamples.All[name]();
        Assert.Empty(XRechnungInvoice.Check(invoice));
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);

        foreach (var xml in new[] { UblWriter.ToBytes(invoice), CiiWriter.ToBytes(invoice) })
        {
            var report = Validator().Validate(xml);
            Assert.True(report.IsValid, report.ToString());
            Assert.DoesNotContain(report.Findings, finding => finding.Severity == IssueSeverity.Warning);
        }
    }

    [Theory]
    [InlineData(null, "Sales department")]
    [InlineData(" ", "Sales department")]
    [InlineData("Sales", "Sales department")]
    [InlineData(null, null)]
    [InlineData(" ", " ")]
    public void The_check_and_the_rules_agree_on_the_seller_contact_point(string? name, string? department)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var seller = XRechnungInvoices.Simple().Seller;
        var invoice = XRechnungInvoices.Simple() with
        {
            Seller = seller with { Contact = seller.Contact! with { Name = name, DepartmentName = department } },
        };
        var check = XRechnungInvoice.Check(invoice).Select(issue => issue.RuleId);

        foreach (var xml in new[] { CiiWriter.ToBytes(invoice), UblWriter.ToBytes(invoice) })
        {
            // CEN also warns about a name next to a department in CII (CII-SR-465); Check covers the BR-DE rules.
            var rules = Validator().Validate(xml).BusinessRuleFindings.Select(finding => finding.RuleId);
            Assert.Equal(check, rules.Where(id => id!.StartsWith("BR-DE-", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void A_cii_document_without_file_names_note_text_and_card_number_is_valid_and_can_be_read()
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var file = new Attachment { MimeCode = "", FileName = "", Content = new byte[] { 1 } };
        var invoice = XRechnungInvoices.Simple() with
        {
            Notes = [new Note { Text = "", SubjectCode = "AAI" }],
            PaymentInstructions = new PaymentInstructions { TypeCode = "48", Card = new PaymentCard { PrimaryAccountNumber = "", HolderName = "Muster" } },
            SupportingDocuments = [new SupportingDocument { Reference = "1", Attachment = file }, new SupportingDocument { Reference = "2", Attachment = file }],
        };

        var xml = CiiWriter.ToBytes(invoice);

        var report = Validator().Validate(xml);
        Assert.True(report.IsValid, report.ToString());
        Assert.Empty(XRechnungInvoice.Check(invoice));
        Assert.Equal(invoice, CiiReader.Read(xml));
    }

    [Theory]
    [MemberData(nameof(UblSamples.AllNames), MemberType = typeof(UblSamples))]
    public void Cii_and_ubl_of_the_same_model_get_the_same_verdict(string name)
    {
        Assert.SkipWhen(TestInputs.Cen is null, TestInputs.CenMissingMessage);
        var invoice = UblSamples.All[name]();

        var cii = Validator().Validate(CiiWriter.ToBytes(invoice));
        var ubl = Validator().Validate(UblWriter.ToBytes(invoice));

        Assert.Equal(cii.Status, ubl.Status);
        Assert.Equal(ExpectedScenario(invoice, ubl: false), cii.Scenario);
    }

    private static InvoiceValidator Validator() =>
        new(new InvoiceValidatorOptions { CenRules = TestInputs.Cen, Scenarios = ValidationScenarios.KoSit });

    private static ValidationScenario ExpectedScenario(Invoice invoice, bool ubl)
    {
        var xrechnung = XRechnungInvoice.IsXRechnung(invoice.SpecificationIdentifier);
        var creditNote = UblDocumentTypes.IsCreditNote(invoice.TypeCode);
        return (ubl, xrechnung, creditNote) switch
        {
            (false, true, _) => ValidationScenarios.XRechnungCii,
            (false, false, _) => ValidationScenarios.En16931Cii,
            (true, true, true) => ValidationScenarios.XRechnungUblCreditNote,
            (true, true, false) => ValidationScenarios.XRechnungUblInvoice,
            (true, false, true) => ValidationScenarios.En16931UblCreditNote,
            (true, false, false) => ValidationScenarios.En16931UblInvoice,
        };
    }
}
