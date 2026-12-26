using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Raitung.Calculation;

namespace Raitung.Tests;

/// <summary>
/// Compares <see cref="InvoiceCalculator"/> with the results of the Dafny model in tests/reference, for BR-CO-10 to
/// BR-CO-17. Nothing here repeats the calculation. <c>just totals-reference</c> runs the same tests on new cases.
/// </summary>
public sealed class TotalsReferenceTests
{
    private static readonly string s_folder = Path.Combine(AppContext.BaseDirectory, "Reference");
    private static readonly string[] s_file = File.ReadAllLines(
        Environment.GetEnvironmentVariable("RAITUNG_TOTALS_REFERENCE") ?? Path.Combine(s_folder, "invoice-totals.txt"));

    private static readonly Case[] s_cases = [.. s_file.Where(line => !line.StartsWith('#')).Select(Case.Parse)];

    // Case 0 is worked by hand in the model. It uses every rule, and one tax amount lies halfway between two cents.
    private static readonly Case s_sale = s_cases[0];

    [Fact]
    public void The_calculator_agrees_with_the_reference_to_the_cent()
    {
        for (var i = 0; i < s_cases.Length; i++)
        {
            string? difference;
            try
            {
                var result = InvoiceCalculator.Calculate(s_cases[i].Draft());
                difference = s_cases[i].FitsDecimal ? s_cases[i].FirstDifference(result) : "expected an OverflowException";
            }
            catch (OverflowException exception)
            {
                // The documented result, but only if an amount cannot be stored to the cent.
                difference = s_cases[i].FitsDecimal ? exception.Message : null;
            }

            Assert.True(difference is null, $"{difference}\nCase {i} of {s_file[3]}\n{s_cases[i].Text}");
        }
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
        Assert.Contains(s_cases, c => c.Groups.Any(g => g.Lines.Length == 0));
        Assert.Contains(s_cases, c => c.Groups.Any(g => g.Rate is null));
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

    private sealed record Group(string Category, decimal? Rate, BigInteger[] Lines, BigInteger[] Allowances, BigInteger[] Charges);

    /// <summary>One line of the file: the invoice, and after the equals sign the totals that the model computes.</summary>
    private sealed record Case(
        string Text, List<Group> Groups, Dictionary<string, BigInteger?> Amounts, BigInteger[] Taxable, BigInteger[] Tax)
    {
        public static Case Parse(string text)
        {
            var words = new Queue<string>(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var groups = new List<Group>();
            var amounts = new Dictionary<string, BigInteger?>();
            BigInteger[] taxable = [], tax = [];
            while (words.TryDequeue(out var word))
            {
                switch (word)
                {
                    case "group":
                        var category = words.Dequeue();
                        var rate = Number(words.Dequeue());
                        groups.Add(new Group(category, (decimal?)rate / 10000m, List("lines"), List("allowances"), List("charges")));
                        break;
                    case "BT-116":
                        taxable = Numbers();
                        break;
                    case "BT-117":
                        tax = Numbers();
                        break;
                    case "=":
                        break;
                    default:
                        amounts.Add(word, Number(words.Dequeue()));
                        break;
                }
            }

            Assert.Equal(9, amounts.Count);
            Assert.Equal((groups.Count, groups.Count), (taxable.Length, tax.Length));
            return new(text, groups, amounts, taxable, tax);

            BigInteger[] List(string name)
            {
                Assert.Equal(name, words.Dequeue());
                return Numbers();
            }

            BigInteger[] Numbers()
            {
                var numbers = new List<BigInteger>();
                while (words.TryPeek(out var next) && (char.IsAsciiDigit(next[^1]) && !next.StartsWith("BT", StringComparison.Ordinal)))
                {
                    numbers.Add(Number(words.Dequeue())!.Value);
                }

                return [.. numbers];
            }

            static BigInteger? Number(string word) => word == "-" ? null : BigInteger.Parse(word, CultureInfo.InvariantCulture);
        }

        public Invoice Draft() => TestInvoices.Simple() with
        {
            // Take one line of each group in turn, so that the calculator has to sort them into their groups.
            Lines = Mix(group => group.Lines, (group, cents) => new InvoiceLine
            {
                Id = "1",
                Quantity = cents.Sign < 0 ? -1m : 1m,
                Price = new PriceDetails { NetPrice = Euro(BigInteger.Abs(cents)) },
                VatCategoryCode = group.Category,
                VatRate = group.Rate,
                Item = new Item { Name = "Item" },
            }),
            Allowances = Mix(group => group.Allowances, Adjustment),
            Charges = Mix(group => group.Charges, Adjustment),
            VatBreakdown = [],
            Totals = new DocumentTotals { PrepaidAmount = Euro(Amounts["BT-113"]), RoundingAmount = Euro(Amounts["BT-114"]) },
        };

        /// <summary>Follows the order of the calculation, so that the first difference is the cause of the later ones.</summary>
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
                ?? PerGroup("BT-116", Taxable, entry => entry?.TaxableAmount)
                ?? Compare("BT-109", Amounts["BT-109"], totals.TaxExclusiveTotal)
                ?? PerGroup("BT-117", Tax, entry => entry?.TaxAmount)
                ?? Compare("BT-110", Amounts["BT-110"], totals.VatTotal)
                ?? Compare("BT-112", Amounts["BT-112"], totals.TaxInclusiveTotal)
                ?? Compare("BT-115", Amounts["BT-115"], totals.AmountDue);

            string? PerGroup(string term, BigInteger[] expected, Func<VatBreakdown?, decimal?> amount) =>
                Groups.Select((group, i) => Compare(
                    string.Create(CultureInfo.InvariantCulture, $"{term} ({group.Category} {group.Rate:0.####})"), expected[i], amount(entries[i])))
                    .FirstOrDefault(difference => difference is not null);
        }

        /// <summary>Tells whether a decimal can store every result. It can drop trailing zeros, but no cent.</summary>
        public bool FitsDecimal => Amounts.Values.OfType<BigInteger>().Concat(Taxable).Concat(Tax).All(Fits);

        /// <summary>Tells whether adding the lines in their order as decimals would lose a cent on the way.</summary>
        public bool RunningSumExceedsDecimal
        {
            get
            {
                var sum = BigInteger.Zero;
                return Mix(group => group.Lines, (_, cents) => cents).Any(cents => !Fits(sum += cents));
            }
        }

        /// <summary>Tells whether a tax amount lies exactly halfway between two cents, seen from the published result.</summary>
        public bool HasTie(int sign) => Groups.Where((group, i) => Tax[i].Sign == sign
            && 2 * BigInteger.Abs((Tax[i] * 1000000) - (Taxable[i] * new BigInteger((group.Rate ?? 0m) * 10000m))) == 1000000).Any();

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

        private static DocumentAllowanceCharge Adjustment(Group group, BigInteger cents) =>
            new() { Amount = Euro(cents), VatCategoryCode = group.Category, VatRate = group.Rate, Reason = "Test" };

        private ValueList<T> Mix<T>(Func<Group, BigInteger[]> amounts, Func<Group, BigInteger, T> create) => Groups
            .SelectMany(group => amounts(group).Select((cents, i) => (i, item: create(group, cents))))
            .OrderBy(entry => entry.i)
            .Select(entry => entry.item)
            .ToValueList();
    }
}
