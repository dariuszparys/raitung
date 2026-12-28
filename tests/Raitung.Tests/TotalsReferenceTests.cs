using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Raitung.Calculation;
using Raitung.CodeLists;

namespace Raitung.Tests;

/// <summary>
/// Compares <see cref="InvoiceCalculator"/> with the results of the Dafny model in tests/reference, for BR-CO-10 to
/// BR-CO-17 and the VAT groups. Every expected amount comes from the model. Only the operands of a trace are worked out here.
/// <c>just totals-reference</c> runs the comparisons on new cases.
/// </summary>
public sealed class TotalsReferenceTests
{
    private static readonly string s_folder = Path.Combine(AppContext.BaseDirectory, "Reference");
    private static readonly string[] s_file = File.ReadAllLines(
        Environment.GetEnvironmentVariable("RAITUNG_TOTALS_REFERENCE") ?? Path.Combine(s_folder, "invoice-totals.txt"));

    private static readonly Case[] s_cases = [.. s_file.Where(line => !line.StartsWith('#')).Select(Case.Parse)];

    // Case 0 is worked by hand in the model. It uses every rule, and one tax amount lies halfway between two cents.
    private static readonly Case s_sale = s_cases[0];

    /// <summary>How the calculator receives a case. None of them may change a result.</summary>
    public enum Variant
    {
        /// <summary>An EN 16931 invoice with the lines, allowances and charges in the order of the case.</summary>
        AsWritten,

        /// <summary>The same invoice with all three lists reversed.</summary>
        Reversed,

        /// <summary>An EXTENDED invoice with every second charge as a logistics fee, and with lines that must not count.</summary>
        Extended,
    }

    [Theory]
    [InlineData(Variant.AsWritten)]
    [InlineData(Variant.Reversed)]
    [InlineData(Variant.Extended)]
    public void The_calculator_agrees_with_the_reference_to_the_cent(Variant variant)
    {
        for (var i = 0; i < s_cases.Length; i++)
        {
            string? difference;
            try
            {
                var result = InvoiceCalculator.Calculate(s_cases[i].Draft(variant));
                difference = s_cases[i].FitsDecimal ? s_cases[i].FirstDifference(result) : "expected an OverflowException";
            }
            catch (OverflowException exception)
            {
                // The documented result, but only if an amount cannot be stored to the cent.
                difference = s_cases[i].FitsDecimal ? exception.Message : null;
            }

            Assert.True(difference is null, $"{difference}\n{variant}, case {i} of {s_file[3]}\n{s_cases[i].Text}");
        }
    }

    [Theory]
    [InlineData(Variant.AsWritten)]
    [InlineData(Variant.Reversed)]
    [InlineData(Variant.Extended)]
    public void The_trace_derives_every_reference_amount_from_the_right_operands(Variant variant)
    {
        foreach (var reference in s_cases.Where(c => c.Items.Any(item => item.Kind == "line")))
        {
            string? difference;
            try
            {
                var draft = reference.Draft(variant);
                var trace = InvoiceCalculator.Trace(draft);
                Assert.Same(draft, trace.Supplied);
                difference = !reference.FitsDecimal ? "expected an OverflowException"
                    : reference.FirstDifference(trace.Calculated!) ?? reference.FirstTraceDifference(trace, trace.Steps);
                if (difference is null)
                {
                    var comparison = InvoiceCalculator.Trace(trace.Calculated!).Reconcile(trace.Calculated!.Totals.AmountDue);
                    difference = (comparison.Outcome, comparison.Differences.Count) == (ReconciliationOutcome.Match, 0) ? null
                        : $"{comparison.Outcome}: {string.Join(", ", comparison.Differences)}";
                }
            }
            catch (OverflowException exception)
            {
                difference = reference.FitsDecimal ? exception.Message : null;
            }

            Assert.True(difference is null, $"{difference}\n{variant} of {s_file[3]}\n{reference.Text}");
        }
    }

    [Fact]
    public void The_trace_of_a_case_without_lines_names_them_as_missing()
    {
        var trace = InvoiceCalculator.Trace(s_cases.First(c => !c.Items.Any(item => item.Kind == "line")).Draft());

        Assert.Null(trace.Calculated);
        Assert.Empty(trace.Steps);
        Assert.Equal("BG-25", Assert.Single(trace.MissingInputs).Term);
    }

    [Fact]
    public void A_wrong_step_is_found_even_if_every_total_is_right()
    {
        var trace = InvoiceCalculator.Trace(s_sale.Draft());
        Assert.Null(s_sale.FirstTraceDifference(trace, trace.Steps));

        // One cent moves from the tax of one group to the other. BT-110, BT-112 and BT-115 stay the same.
        Assert.StartsWith("VatBreakdown[0].TaxAmount", Difference(step => step.Field.Path switch
        {
            "VatBreakdown[0].TaxAmount" => step with { Result = step.Result + 0.01m },
            "VatBreakdown[1].TaxAmount" => step with { Result = step.Result - 0.01m },
            _ => step,
        }), StringComparison.Ordinal);

        // The result is right, but the step names the line of 20.00 as the source of 100.00.
        Assert.StartsWith("VatBreakdown[0].TaxableAmount", Difference(step => step.Field.Path != "VatBreakdown[0].TaxableAmount" ? step
            : step with { Inputs = [step.Inputs[0] with { Field = new("Lines[1].NetAmount", "BT-131") }, .. step.Inputs.Skip(1)] }), StringComparison.Ordinal);

        Assert.StartsWith("Totals.AmountDue", Difference(step => step.Field.Term != "BT-115" ? step
            : step with { Inputs = [.. step.Inputs.Select(input => input with { Subtract = false })] }), StringComparison.Ordinal);
        Assert.StartsWith("VatBreakdown[0].TaxAmount", Difference(step => step with { Rounded = false }), StringComparison.Ordinal);
        Assert.StartsWith("Totals.TaxExclusiveTotal: uses Totals.AllowanceTotal", s_sale.FirstTraceDifference(
            trace, trace.Steps.Where(step => step.Field.Term != "BT-107")), StringComparison.Ordinal);
        Assert.StartsWith("Totals.AmountDue: no step", s_sale.FirstTraceDifference(
            trace, trace.Steps.Where(step => step.Field.Term != "BT-115")), StringComparison.Ordinal);
        Assert.StartsWith("Totals.AmountDue", s_sale.FirstTraceDifference(trace, trace.Steps.Reverse()), StringComparison.Ordinal);
        Assert.EndsWith("recorded twice", s_sale.FirstTraceDifference(trace, [.. trace.Steps, trace.Steps[^1]]), StringComparison.Ordinal);
        Assert.StartsWith("VatBreakdown[0].TaxAmount", Difference(step => step.Field.Term != "BT-117" ? step
            : step with { Operation = CalculationOperation.Exempt }), StringComparison.Ordinal);
        Assert.StartsWith("Lines[0].NetAmount", Difference(step => step with
        {
            Inputs = [.. step.Inputs.Select(input => input.Origin == CalculationOrigin.Calculated
                ? input with { Origin = CalculationOrigin.Supplied } : input)],
        }), StringComparison.Ordinal);

        string? Difference(Func<CalculationStep, CalculationStep> change) => s_sale.FirstTraceDifference(trace, trace.Steps.Select(change));
    }

    [Fact]
    public void The_stored_results_come_from_the_current_model()
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(s_folder, "InvoiceTotals.dfy"))));

        Assert.True(s_file[1].EndsWith(digest, StringComparison.Ordinal), "Run: just update-totals-reference");
        // Catches an edited result, not a forged file.
        var cases = string.Concat(s_file.Where(line => !line.StartsWith('#')).Select(line => line + "\n"));
        Assert.EndsWith(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cases))), s_file[2], StringComparison.Ordinal);
    }

    [Fact]
    public void The_cases_include_the_situations_that_go_wrong()
    {
        Assert.Contains(s_cases, c => c.HasTie(sign: 1));
        Assert.Contains(s_cases, c => c.HasTie(sign: -1));
        Assert.Contains(s_cases, c => c.Groups.Count(g => g.Category == "S") > 1);
        Assert.Contains(s_cases, c => c.Groups.Any(g => !c.Items.Any(item => item.Kind == "line" && item.IsIn(g))));
        Assert.Contains(s_cases, c => c.Groups.Any(g => g.Rate is null));
        Assert.Contains(s_cases, c => c.Groups.Count(g => g.Rate == 7m) > 1);
        foreach (var term in new[] { "BT-107", "BT-108", "BT-113", "BT-114" })
        {
            Assert.Contains(s_cases, c => c.Amounts[term] is null);
            Assert.Contains(s_cases, c => c.Amounts[term] is { IsZero: true });
            Assert.Contains(s_cases, c => c.Amounts[term] is { Sign: < 0 });
        }

        Assert.Contains(s_cases, c => !c.FitsDecimal);
        Assert.Contains(s_cases, c => c.FitsDecimal && c.RunningSumExceedsDecimal);
    }

    [Theory]
    [InlineData("BT-106")]
    [InlineData("BT-107")]
    [InlineData("BT-108")]
    [InlineData("BT-109")]
    [InlineData("BT-110")]
    [InlineData("BT-112")]
    [InlineData("BT-115")]
    [InlineData("BT-116")]
    [InlineData("BT-117")]
    public void One_wrong_cent_is_reported_with_its_business_term(string term)
    {
        const decimal cent = 0.01m;
        var right = InvoiceCalculator.Calculate(s_sale.Draft());
        var totals = right.Totals;
        var group = right.VatBreakdown[1];
        var wrong = term switch
        {
            "BT-106" => right with { Totals = totals with { LineNetTotal = totals.LineNetTotal + cent } },
            "BT-107" => right with { Totals = totals with { AllowanceTotal = totals.AllowanceTotal + cent } },
            "BT-108" => right with { Totals = totals with { ChargeTotal = totals.ChargeTotal + cent } },
            "BT-109" => right with { Totals = totals with { TaxExclusiveTotal = totals.TaxExclusiveTotal + cent } },
            "BT-110" => right with { Totals = totals with { VatTotal = totals.VatTotal + cent } },
            "BT-112" => right with { Totals = totals with { TaxInclusiveTotal = totals.TaxInclusiveTotal + cent } },
            "BT-115" => right with { Totals = totals with { AmountDue = totals.AmountDue + cent } },
            "BT-116" => right with { VatBreakdown = [right.VatBreakdown[0], group with { TaxableAmount = group.TaxableAmount + cent }] },
            _ => right with { VatBreakdown = [right.VatBreakdown[0], group with { TaxAmount = group.TaxAmount + cent }] },
        };

        Assert.Null(s_sale.FirstDifference(right));
        Assert.StartsWith(term, s_sale.FirstDifference(wrong), StringComparison.Ordinal);
    }

    [Fact]
    public void An_absent_total_is_not_the_same_as_zero()
    {
        var zero = s_cases.First(c => c.FitsDecimal && c.Amounts["BT-107"] is { IsZero: true });
        var result = InvoiceCalculator.Calculate(zero.Draft());

        Assert.StartsWith("BT-107", zero.FirstDifference(result with { Totals = result.Totals with { AllowanceTotal = null } }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_rounding_rule_is_found_even_if_all_totals_agree_with_it()
    {
        // The credit note of case 0. Rounding halves towards positive infinity gives 26.69 instead of 26.70, and
        // BR-CO-17 tolerates it.
        var credit = s_cases[1];
        var right = InvoiceCalculator.Calculate(credit.Draft());
        var totals = right.Totals;
        var wrong = right with
        {
            VatBreakdown = [right.VatBreakdown[0] with { TaxAmount = Amounts.RoundAsSchematron(-140.50m * 0.19m) }, right.VatBreakdown[1]],
            Totals = totals with
            {
                VatTotal = totals.VatTotal + 0.01m,
                TaxInclusiveTotal = totals.TaxInclusiveTotal + 0.01m,
                AmountDue = totals.AmountDue + 0.01m,
            },
        };

        Assert.Empty(TotalsVerifier.Verify(wrong));
        Assert.StartsWith("BT-117 (S 19)", credit.FirstDifference(wrong), StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_swapped_between_two_rates_are_found_in_both_groups_even_if_the_net_total_is_right()
    {
        // The line of 20.00 at 7 % and the line of 50.50 at 19 % change places.
        var draft = s_sale.Draft();
        var wrong = InvoiceCalculator.Calculate(draft with
        {
            Lines = [draft.Lines[0], draft.Lines[1] with { VatRate = 19m }, draft.Lines[2] with { VatRate = 7m }],
        });

        Assert.Equal(165.50m, wrong.Totals.TaxExclusiveTotal);
        Assert.Empty(TotalsVerifier.Verify(wrong));
        Assert.Equal("BT-116 (S 19): expected 140.5, got 110.00; BT-116 (S 7): expected 25, got 55.50", s_sale.FirstDifference(wrong));
    }

    [Fact]
    public void Lines_swapped_between_two_categories_are_found_even_if_every_total_is_right()
    {
        // Case 3 is worked by hand in the model. Categories S and L share the rate of 7 %.
        var shared = s_cases[3];
        var draft = shared.Draft();
        var wrong = InvoiceCalculator.Calculate(draft with
        {
            Lines = [draft.Lines[0] with { VatCategoryCode = "L" }, draft.Lines[1] with { VatCategoryCode = "S" }, .. draft.Lines.Skip(2)],
        });

        Assert.Equal(InvoiceCalculator.Calculate(draft).Totals, wrong.Totals);
        Assert.Empty(TotalsVerifier.Verify(wrong));
        Assert.Equal("BT-116 (S 7): expected 10, got 20.00; BT-116 (L 7): expected 20, got 10.00", shared.FirstDifference(wrong));
    }

    /// <summary>An amount of the draft with its VAT category, and the field that holds its rate.</summary>
    private sealed record Source(string? Category, decimal? Rate, CalculationInput Amount, InvoiceField RateField);

    private sealed record Group(string Category, decimal? Rate, BigInteger Taxable, BigInteger Tax);

    private sealed record Item(string Kind, string Category, decimal? Rate, BigInteger Cents)
    {
        public bool IsIn(Group group) => (Category, Rate) == (group.Category, group.Rate);
    }

    /// <summary>One line of the file: the invoice, and after the equals sign the totals that the model computes.</summary>
    private sealed record Case(string Text, List<Item> Items, List<Group> Groups, Dictionary<string, BigInteger?> Amounts)
    {
        public static Case Parse(string text)
        {
            var words = new Queue<string>(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var items = new List<Item>();
            var groups = new List<Group>();
            var amounts = new Dictionary<string, BigInteger?>();
            while (words.TryDequeue(out var word))
            {
                switch (word)
                {
                    case "line" or "allowance" or "charge":
                        items.Add(new Item(word, words.Dequeue(), Rate(), Number(words.Dequeue())!.Value));
                        break;
                    case "group":
                        groups.Add(new Group(words.Dequeue(), Rate(), Number(words.Dequeue())!.Value, Number(words.Dequeue())!.Value));
                        break;
                    case "=":
                        break;
                    default:
                        amounts.Add(word, Number(words.Dequeue()));
                        break;
                }
            }

            Assert.Equal(9, amounts.Count);
            return new(text, items, groups, amounts);

            decimal? Rate() => (decimal?)Number(words.Dequeue()) / 10000m;

            static BigInteger? Number(string word) => word == "-" ? null : BigInteger.Parse(word, CultureInfo.InvariantCulture);
        }

        public Invoice Draft(Variant variant = Variant.AsWritten)
        {
            var draft = TestInvoices.Simple() with
            {
                Lines = Of("line", item => new InvoiceLine
                {
                    Id = "1",
                    Quantity = item.Cents.Sign < 0 ? -1m : 1m,
                    Price = new PriceDetails { NetPrice = Euro(BigInteger.Abs(item.Cents)) },
                    VatCategoryCode = item.Category,
                    VatRate = item.Rate,
                    Item = new Raitung.Item { Name = "Item" },
                }),
                Allowances = Of("allowance", Adjustment),
                Charges = Of("charge", Adjustment),
                VatBreakdown = [],
                Totals = new DocumentTotals { PrepaidAmount = Euro(Amounts["BT-113"]), RoundingAmount = Euro(Amounts["BT-114"]) },
            };
            return variant switch
            {
                Variant.Reversed => draft with
                {
                    Lines = draft.Lines.Reverse().ToValueList(),
                    Allowances = draft.Allowances.Reverse().ToValueList(),
                    Charges = draft.Charges.Reverse().ToValueList(),
                },
                Variant.Extended => draft with
                {
                    SpecificationIdentifier = TestInvoices.Extended().SpecificationIdentifier,
                    Lines = [NotCounted(LineSubtypeCodes.Group), .. draft.Lines, NotCounted(LineSubtypeCodes.Information)],
                    Charges = draft.Charges.Where((_, i) => i % 2 == 1).ToValueList(),
                    LogisticsServiceCharges = Of("charge", item => new LogisticsServiceCharge
                    {
                        Description = "Delivery",
                        Amount = Euro(item.Cents),
                        Taxes = [new() { CategoryCode = item.Category, Rate = item.Rate }],
                    }).Where((_, i) => i % 2 == 0).ToValueList(),
                },
                _ => draft,
            };

            // At a rate of its own, so that it would also add a group.
            static InvoiceLine NotCounted(string subtype) => TestInvoices.Simple().Lines[0] with { SubtypeCode = subtype, VatRate = 12m, NetAmount = 999m };
        }

        /// <summary>Follows the order of the calculation, so that the first difference is the cause of the later ones. Finds a group by its key, not its place.</summary>
        public string? FirstDifference(Invoice actual)
        {
            var totals = actual.Totals;
            var entries = Groups.Select(group => actual.VatBreakdown.SingleOrDefault(entry =>
                entry.CategoryCode == group.Category && entry.Rate == group.Rate)).ToArray();
            return Compare("BT-113", Amounts["BT-113"], totals.PrepaidAmount)
                ?? Compare("BT-114", Amounts["BT-114"], totals.RoundingAmount)
                ?? Compare("BT-106", Amounts["BT-106"], totals.LineNetTotal)
                ?? Compare("BT-107", Amounts["BT-107"], totals.AllowanceTotal)
                ?? Compare("BT-108", Amounts["BT-108"], totals.ChargeTotal)
                ?? (actual.VatBreakdown.Count == Groups.Count ? null : $"BG-23: expected {Groups.Count} groups, got {actual.VatBreakdown.Count}")
                ?? PerGroup("BT-116", group => group.Taxable, entry => entry?.TaxableAmount)
                ?? Compare("BT-109", Amounts["BT-109"], totals.TaxExclusiveTotal)
                ?? PerGroup("BT-117", group => group.Tax, entry => entry?.TaxAmount)
                ?? Compare("BT-110", Amounts["BT-110"], totals.VatTotal)
                ?? Compare("BT-112", Amounts["BT-112"], totals.TaxInclusiveTotal)
                ?? Compare("BT-115", Amounts["BT-115"], totals.AmountDue);

            // Names every group that differs, because a misplaced amount changes two of them.
            string? PerGroup(string term, Func<Group, BigInteger> expected, Func<VatBreakdown?, decimal?> amount)
            {
                var differences = Groups.Select((group, i) => Compare(
                    string.Create(CultureInfo.InvariantCulture, $"{term} ({group.Category} {group.Rate:0.####})"), expected(group), amount(entries[i])));
                return string.Join("; ", differences.OfType<string>()) is { Length: > 0 } text ? text : null;
            }
        }

        /// <summary>
        /// Compares each step with the one that the case demands: business term, operation, result, whether it was rounded, and
        /// the path, term, origin, value and sign of every operand. A calculated operand must have an earlier step.
        /// </summary>
        public string? FirstTraceDifference(CalculationTrace trace, IEnumerable<CalculationStep> steps)
        {
            var expected = ExpectedSteps(trace.Supplied, trace.Calculated!.VatBreakdown);
            var done = new HashSet<string>();
            foreach (var step in steps)
            {
                var path = step.Field.Path;
                var actual = Describe(step);
                if (!expected.TryGetValue(path, out var right) || actual != right)
                {
                    return $"{path}: expected {right ?? "no step"}, got {actual}";
                }

                if (step.Inputs.FirstOrDefault(i => i.Origin == CalculationOrigin.Calculated && !done.Contains(i.Field.Path)) is { } early)
                {
                    return $"{path}: uses {early.Field.Path} before it is calculated";
                }

                if (!done.Add(path))
                {
                    return $"{path}: recorded twice";
                }
            }

            return expected.Keys.FirstOrDefault(path => !done.Contains(path)) is { } missing ? $"{missing}: no step" : null;
        }

        private Dictionary<string, string> ExpectedSteps(Invoice draft, ValueList<VatBreakdown> breakdown)
        {
            var steps = new Dictionary<string, string>();
            var lines = new List<Source>();
            for (var i = 0; i < draft.Lines.Count; i++)
            {
                var line = draft.Lines[i];
                if (line.SubtypeCode is null)
                {
                    // The quantity of a case is 1 or -1.
                    var path = $"Lines[{i}]";
                    var product = Add(path + ".PriceProduct", null, CalculationOperation.PriceProduct, line.Quantity!.Value * line.Price.NetPrice!.Value,
                        [
                            Supplied(path + ".Price.NetPrice", "BT-146", line.Price.NetPrice!.Value), Supplied(path + ".Quantity", "BT-129", line.Quantity!.Value),
                            Supplied(path + ".Price.BaseQuantity", "BT-149", 1m) with { Origin = CalculationOrigin.Default },
                        ]);
                    lines.Add(new(line.VatCategoryCode, line.VatRate, Sum(path + ".NetAmount", "BT-131", product.Value, [product]),
                        new(path + ".VatRate", "BT-152")));
                }
            }

            List<Source> allowances = [.. draft.Allowances.Select((item, i) => new Source(item.VatCategoryCode, item.VatRate,
                Supplied($"Allowances[{i}].Amount", "BT-92", item.Amount!.Value), new($"Allowances[{i}].VatRate", "BT-96")))];
            List<Source> charges =
            [
                .. draft.Charges.Select((item, i) => new Source(item.VatCategoryCode, item.VatRate,
                    Supplied($"Charges[{i}].Amount", "BT-99", item.Amount!.Value), new($"Charges[{i}].VatRate", "BT-103"))),
                .. draft.LogisticsServiceCharges.Select((fee, i) => new Source(fee.Taxes[0].CategoryCode, fee.Taxes[0].Rate,
                    Supplied($"LogisticsServiceCharges[{i}].Amount", "BT-X-272", fee.Amount),
                    new($"LogisticsServiceCharges[{i}].Taxes[0].Rate", "BT-X-274"))),
            ];

            List<Source> all = [.. lines, .. allowances.Select(source => source with { Amount = Minus(source.Amount) }), .. charges];
            var taxes = new List<CalculationInput>();
            for (var i = 0; i < breakdown.Count; i++)
            {
                var group = Groups.Single(g => (g.Category, g.Rate) == (breakdown[i].CategoryCode, breakdown[i].Rate));
                var members = all.Where(source => (source.Category, source.Rate) == (group.Category, group.Rate)).ToList();
                var taxable = Sum($"VatBreakdown[{i}].TaxableAmount", "BT-116", Euro(group.Taxable), [.. members.Select(source => source.Amount)]);

                // The rate comes from the first amount in the group.
                taxes.Add(Add($"VatBreakdown[{i}].TaxAmount", "BT-117",
                    group.Category is "S" or "L" ? CalculationOperation.Percentage : CalculationOperation.Exempt, Euro(group.Tax),
                    group.Rate is { } rate ? [taxable, new(members[0].RateField, rate)] : [taxable],
                    rounded: group.Taxable * new BigInteger((group.Rate ?? 0m) * 10000m) != group.Tax * 1000000));
            }

            List<CalculationInput> net = [Sum("Totals.LineNetTotal", "BT-106", Total("BT-106")!.Value, [.. lines.Select(line => line.Amount)])];
            if (Total("BT-107") is { } allowance)
            {
                net.Add(Minus(Sum("Totals.AllowanceTotal", "BT-107", allowance, [.. allowances.Select(source => source.Amount)])));
            }

            if (Total("BT-108") is { } charge)
            {
                net.Add(Sum("Totals.ChargeTotal", "BT-108", charge, [.. charges.Select(source => source.Amount)]));
            }

            var taxExclusive = Sum("Totals.TaxExclusiveTotal", "BT-109", Total("BT-109")!.Value, net);
            var vat = Sum("Totals.VatTotal", "BT-110", Total("BT-110")!.Value, taxes);
            List<CalculationInput> due = [Sum("Totals.TaxInclusiveTotal", "BT-112", Total("BT-112")!.Value, [taxExclusive, vat])];
            if (Total("BT-113") is { } prepaid)
            {
                due.Add(Minus(Supplied("Totals.PrepaidAmount", "BT-113", prepaid)));
            }

            if (Total("BT-114") is { } rounding)
            {
                due.Add(Supplied("Totals.RoundingAmount", "BT-114", rounding));
            }

            Sum("Totals.AmountDue", "BT-115", Total("BT-115")!.Value, due);
            return steps;

            CalculationInput Add(string path, string? term, CalculationOperation operation, decimal result,
                List<CalculationInput> inputs, bool rounded = false)
            {
                var field = new InvoiceField(path, term);
                steps.Add(path, Describe(new(field, operation, inputs.ToValueList(), result, rounded, null)));
                return new(field, result, CalculationOrigin.Calculated);
            }

            CalculationInput Sum(string path, string term, decimal result, List<CalculationInput> inputs) =>
                Add(path, term, CalculationOperation.Sum, result, inputs);

            decimal? Total(string term) => Euro(Amounts[term]);

            static CalculationInput Supplied(string path, string term, decimal value) => new(new(path, term), value);

            static CalculationInput Minus(CalculationInput input) => input with { Subtract = true };
        }

        private static string Describe(CalculationStep step) =>
            $"{step.Field.Term} {step.Operation} {Number(step.Result)}{(step.Rounded ? " rounded" : "")} from " + string.Join(", ",
                step.Inputs.Select(i => $"{(i.Subtract ? "minus " : "")}{i.Origin} {i.Field.Term} {i.Field.Path} {Number(i.Value)}"));

        // Without trailing zeros, and with one form of zero.
        private static string Number(decimal value) => (value == 0m ? 0m : value).ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>Tells whether a decimal can store every result. It can drop trailing zeros, but no cent.</summary>
        public bool FitsDecimal => Amounts.Values.OfType<BigInteger>().Concat(Groups.SelectMany(group => new[] { group.Taxable, group.Tax })).All(Fits);

        /// <summary>Tells whether adding the lines in their order as decimals would lose a cent on the way.</summary>
        public bool RunningSumExceedsDecimal
        {
            get
            {
                var sum = BigInteger.Zero;
                return Items.Where(item => item.Kind == "line").Any(item => !Fits(sum += item.Cents));
            }
        }

        /// <summary>Tells whether a tax amount lies exactly halfway between two cents, seen from the published result.</summary>
        public bool HasTie(int sign) => Groups.Any(group => group.Tax.Sign == sign
            && 2 * BigInteger.Abs((group.Tax * 1000000) - (group.Taxable * new BigInteger((group.Rate ?? 0m) * 10000m))) == 1000000);

        private static bool Fits(BigInteger cents) =>
            BigInteger.Abs((cents % 100).IsZero ? cents / 100 : (cents % 10).IsZero ? cents / 10 : cents) <= new BigInteger(decimal.MaxValue);

        private static string? Compare(string term, BigInteger? expected, decimal? actual) => Euro(expected) == actual
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{term}: expected {Euro(expected)?.ToString(CultureInfo.InvariantCulture) ?? "none"}, got {actual?.ToString(CultureInfo.InvariantCulture) ?? "none"}");

        private static decimal? Euro(BigInteger? cents) => cents is { } value ? Euro(value) : null;

        private static decimal Euro(BigInteger cents)
        {
            var euro = BigInteger.DivRem(cents, 100, out var rest);
            var amount = (decimal)euro + ((decimal)rest / 100m);
            Assert.Equal((euro, rest), (new BigInteger(amount), new BigInteger((amount - (decimal)euro) * 100m)));
            return amount;
        }

        private static DocumentAllowanceCharge Adjustment(Item item) =>
            new() { Amount = Euro(item.Cents), VatCategoryCode = item.Category, VatRate = item.Rate, Reason = "Test" };

        private ValueList<T> Of<T>(string kind, Func<Item, T> create) => Items.Where(item => item.Kind == kind).Select(create).ToValueList();
    }
}
