// Reference for the invoice totals rules BR-CO-10 to BR-CO-17 of EN 16931, independent of Raitung's code.
//
// Amounts are whole cents in one currency, without a size limit. The model takes these values as given:
//   - each line net amount (BT-131), allowance (BT-92) and charge (BT-99), already rounded to cents
//   - the VAT group that each of them belongs to
// It says nothing about how Raitung computes the first or chooses the second.
//
// `Rules` states what the rules demand and `Calculate` computes it. The proofs hold for every invoice of the model:
//   - `CalculateFollowsRules`: the computed totals satisfy all eight rules
//   - `RulesLeaveNoChoice`: no other totals do. It fails if a rule is dropped or weakened.
// Neither says anything about the C# code. TotalsReferenceTests.cs compares that with the cases printed by `Main`.

datatype Option = None | Some(value: int)

// The rate is in units of 0.0001 %, so 19 % is 190000. Category O has no rate.
datatype Group = Group(category: string, rate: Option, lines: seq<int>, allowances: seq<int>, charges: seq<int>)

datatype Invoice = Invoice(groups: seq<Group>, prepaid: Option, rounding: Option)

datatype Totals = Totals(
  lines: int,             // BT-106
  allowances: Option,     // BT-107, absent without an allowance
  charges: Option,        // BT-108, absent without a charge
  taxExclusive: int,      // BT-109
  vat: int,               // BT-110
  taxInclusive: int,      // BT-112
  due: int,               // BT-115
  taxable: seq<int>,      // BT-116 per group
  tax: seq<int>)          // BT-117 per group

const RateScale := 1000000 // 100 % in units of 0.0001 %

function Sum(xs: seq<int>): int { if |xs| == 0 then 0 else xs[0] + Sum(xs[1..]) }

function Lines(gs: seq<Group>): seq<int> { if |gs| == 0 then [] else gs[0].lines + Lines(gs[1..]) }
function Allowances(gs: seq<Group>): seq<int> { if |gs| == 0 then [] else gs[0].allowances + Allowances(gs[1..]) }
function Charges(gs: seq<Group>): seq<int> { if |gs| == 0 then [] else gs[0].charges + Charges(gs[1..]) }

function OrZero(x: Option): int { if x.Some? then x.value else 0 }
function Abs(x: int): nat { if x < 0 then -x else x }

function Base(g: Group): int { Sum(g.lines) - Sum(g.allowances) + Sum(g.charges) }

// `r` is the whole number nearest to n / d, and the one further from zero if two are equally near.
ghost predicate IsRounded(n: int, d: int, r: int)
  requires d > 0
{
  && 2 * Abs(r * d - n) <= d
  && (2 * Abs(r * d - n) == d ==> Abs(r * d) > Abs(n))
}

ghost predicate Rules(i: Invoice, t: Totals)
{
  && t.lines == Sum(Lines(i.groups))                                                  // BR-CO-10
  && t.allowances.Some? == (Allowances(i.groups) != [])
  && OrZero(t.allowances) == Sum(Allowances(i.groups))                                // BR-CO-11
  && t.charges.Some? == (Charges(i.groups) != [])
  && OrZero(t.charges) == Sum(Charges(i.groups))                                      // BR-CO-12
  && t.taxExclusive == t.lines - OrZero(t.allowances) + OrZero(t.charges)             // BR-CO-13
  && t.vat == Sum(t.tax)                                                              // BR-CO-14
  && t.taxInclusive == t.taxExclusive + t.vat                                         // BR-CO-15
  && t.due == t.taxInclusive - OrZero(i.prepaid) + OrZero(i.rounding)                 // BR-CO-16
  && |t.taxable| == |t.tax| == |i.groups|
  && (forall k :: 0 <= k < |i.groups| ==> t.taxable[k] == Base(i.groups[k]))
  && (forall k :: 0 <= k < |i.groups| ==>
        IsRounded(t.taxable[k] * OrZero(i.groups[k].rate), RateScale, t.tax[k]))      // BR-CO-17, without its tolerance
}

function Round(n: int, d: int): int
  requires d > 0
{
  var magnitude := (2 * Abs(n) + d) / (2 * d);
  if n < 0 then -magnitude else magnitude
}

function Calculate(i: Invoice): Totals
{
  var lines := Sum(Lines(i.groups));
  var allowances := Allowances(i.groups);
  var charges := Charges(i.groups);
  var taxable := seq(|i.groups|, k requires 0 <= k < |i.groups| => Base(i.groups[k]));
  var tax := seq(|i.groups|, k requires 0 <= k < |i.groups| => Round(Base(i.groups[k]) * OrZero(i.groups[k].rate), RateScale));
  var taxExclusive := lines - Sum(allowances) + Sum(charges);
  var taxInclusive := taxExclusive + Sum(tax);
  Totals(
    lines,
    if allowances == [] then None else Some(Sum(allowances)),
    if charges == [] then None else Some(Sum(charges)),
    taxExclusive,
    Sum(tax),
    taxInclusive,
    taxInclusive - OrZero(i.prepaid) + OrZero(i.rounding),
    taxable,
    tax)
}

lemma RoundIsRounded(n: int, d: int)
  requires d > 0
  ensures IsRounded(n, d, Round(n, d))
{
  var m := (2 * Abs(n) + d) / (2 * d);
  var rest := (2 * Abs(n) + d) % (2 * d);
  assert 2 * (m * d) + rest == 2 * Abs(n) + d by { assert 2 * Abs(n) + d == (2 * d) * m + rest; assert (2 * d) * m == 2 * (m * d); }
  assert (-m) * d == -(m * d);
  assert m * d >= 0;
}

lemma RoundedIsUnique(n: int, d: int, a: int, b: int)
  requires d > 0 && IsRounded(n, d, a) && IsRounded(n, d, b)
  ensures a == b
{
  if a != b {
    var step := a - b;
    assert a * d - b * d == step * d;
    if step > 0 { assert step * d == d + (step - 1) * d; NotNegative(step - 1, d); }
    else { assert -step * d == d + (-step - 1) * d; NotNegative(-step - 1, d); }
    // Both are half a unit away, on opposite sides, and no multiple of d lies between them. So zero does not either.
    if step == 1 { ZeroNotBetween(b, d); } else if step == -1 { ZeroNotBetween(a, d); }
  }
}

lemma ZeroNotBetween(k: int, d: int)
  requires d > 0
  ensures k * d >= 0 || k * d + d <= 0
{
  if k < 0 { assert k * d + d == -((-k - 1) * d); NotNegative(-k - 1, d); }
}

lemma NotNegative(a: nat, b: nat)
  ensures a * b >= 0
{ }

lemma CalculateFollowsRules(i: Invoice)
  ensures Rules(i, Calculate(i))
{
  forall k | 0 <= k < |i.groups|
    ensures IsRounded(Base(i.groups[k]) * OrZero(i.groups[k].rate), RateScale, Calculate(i).tax[k])
  {
    RoundIsRounded(Base(i.groups[k]) * OrZero(i.groups[k].rate), RateScale);
  }
}

lemma RulesLeaveNoChoice(i: Invoice, t: Totals)
  requires Rules(i, t)
  ensures t == Calculate(i)
{
  CalculateFollowsRules(i);
  var c := Calculate(i);
  forall k | 0 <= k < |i.groups|
    ensures t.tax[k] == c.tax[k]
  {
    RoundedIsUnique(t.taxable[k] * OrZero(i.groups[k].rate), RateScale, t.tax[k], c.tax[k]);
  }
  assert t.taxable == c.taxable;
  assert t.tax == c.tax;
}

// The taxable amounts of the groups add up to the invoice total without VAT.
lemma GroupsAddUp(i: Invoice)
  ensures Sum(Calculate(i).taxable) == Calculate(i).taxExclusive
{
  BasesAddUp(i.groups);
  assert Calculate(i).taxable == Bases(i.groups);
}

ghost function Bases(gs: seq<Group>): seq<int>
  ensures |Bases(gs)| == |gs| && forall k :: 0 <= k < |gs| ==> Bases(gs)[k] == Base(gs[k])
{ if |gs| == 0 then [] else [Base(gs[0])] + Bases(gs[1..]) }

lemma BasesAddUp(gs: seq<Group>)
  ensures Sum(Bases(gs)) == Sum(Lines(gs)) - Sum(Allowances(gs)) + Sum(Charges(gs))
{
  if |gs| > 0 {
    BasesAddUp(gs[1..]);
    SumAppend(gs[0].lines, Lines(gs[1..]));
    SumAppend(gs[0].allowances, Allowances(gs[1..]));
    SumAppend(gs[0].charges, Charges(gs[1..]));
  }
}

lemma SumAppend(a: seq<int>, b: seq<int>)
  ensures Sum(a + b) == Sum(a) + Sum(b)
{
  if |a| == 0 { assert a + b == b; } else { assert (a + b)[1..] == a[1..] + b; }
}

// Worked by hand. 19 % of 140.50 is 26.695, which is halfway between two cents.
const Sale := Invoice(
  [Group("S", Some(190000), [10000, 5050], [1000], []), Group("S", Some(70000), [2000], [], [500])], Some(5000), Some(5))
const SaleTotals := Totals(17050, Some(1000), Some(500), 16550, 2845, 19395, 14400, [14050, 2500], [2670, 175])

// The credit note for it must be its exact mirror.
const Credit := Invoice(
  [Group("S", Some(190000), [-10000, -5050], [-1000], []), Group("S", Some(70000), [-2000], [], [-500])], Some(-5000), Some(-5))
const CreditTotals := Totals(-17050, Some(-1000), Some(-500), -16550, -2845, -19395, -14400, [-14050, -2500], [-2670, -175])

// One cent between amounts that cancel. On the way the sum exceeds what a decimal can hold with two decimal places.
const Huge := 40000000000000000000000000000
const Cent := Invoice([Group("Z", Some(0), [Huge, Huge, 1, -Huge, -Huge], [], [])], None, None)
const CentTotals := Totals(1, None, None, 1, 0, 1, 1, [1], [0])

// Prints the three worked examples and then `count` generated cases. The same seed gives the same cases.
method Main(args: seq<string>)
{
  expect |args| == 3, "usage: InvoiceTotals.dfy <seed> <count>";
  var seed := Parse(args[1]);
  var count := Parse(args[2]);
  expect 0 < seed < Modulus, "the seed must be between 1 and 2147483646";
  expect Calculate(Sale) == SaleTotals, "the sale differs from the result worked by hand";
  expect Calculate(Credit) == CreditTotals, "the credit note differs from the result worked by hand";

  expect Calculate(Cent) == CentTotals, "the lost cent differs from the result worked by hand";

  print "# seed ", seed, ", ", count, " generated cases after three worked by hand\n";
  PrintCase(Sale);
  PrintCase(Credit);
  PrintCase(Cent);
  var state: nat := seed;
  for n := 0 to count {
    var i;
    i, state := Generate(state);
    PrintCase(i);
  }
}

method PrintCase(i: Invoice)
{
  var t := Calculate(i);
  for k := 0 to |i.groups| {
    var g := i.groups[k];
    print "group ", g.category, " ";
    PrintOption(g.rate);
    PrintAmounts(" lines", g.lines);
    PrintAmounts(" allowances", g.allowances);
    PrintAmounts(" charges", g.charges);
    print " ";
  }
  print "BT-113 ";
  PrintOption(i.prepaid);
  print " BT-114 ";
  PrintOption(i.rounding);
  print " = BT-106 ", t.lines, " BT-107 ";
  PrintOption(t.allowances);
  print " BT-108 ";
  PrintOption(t.charges);
  PrintAmounts(" BT-116", t.taxable);
  print " BT-109 ", t.taxExclusive;
  PrintAmounts(" BT-117", t.tax);
  print " BT-110 ", t.vat, " BT-112 ", t.taxInclusive, " BT-115 ", t.due, "\n";
}

method PrintOption(x: Option) { if x.Some? { print x.value; } else { print "-"; } }

method PrintAmounts(name: string, xs: seq<int>)
{
  print name;
  for k := 0 to |xs| { print " ", xs[k]; }
}

method Parse(s: string) returns (n: nat)
{
  n := 0;
  for k := 0 to |s| {
    expect '0' <= s[k] <= '9', "expected a whole number";
    n := 10 * n + (s[k] - '0') as int;
  }
}

const Modulus := 2147483647

// The minimal standard generator of Park and Miller. The high digits choose, because the low ones are less random.
method Next(state: nat, choices: nat) returns (pick: nat, next: nat)
  requires choices > 0
  ensures pick < choices
{
  next := state * 48271 % Modulus;
  pick := next / 1000 % choices;
}

// Favours what goes wrong: halves of a cent, zeros, amounts that cancel and sums that a decimal cannot hold to the cent.
method Amount(state: nat, previous: int) returns (cents: int, next: nat)
{
  var kind, size, sign;
  kind, next := Next(state, 12);
  size, next := Next(next, 20000);
  sign, next := Next(next, 3);
  cents := match kind
    case 0 => size % 10
    case 1 => 0
    case 2 => previous
    case 3 => size * 50
    case 4 => size * 1000000000000000000000
    case 5 => Huge
    case _ => size;
  if sign == 0 || kind == 2 { cents := -cents; }
}

method AmountList(state: nat, atLeast: nat) returns (xs: seq<int>, next: nat)
{
  var count;
  count, next := Next(state, 4);
  xs := [];
  for k := 0 to if count < atLeast then atLeast else count {
    var x;
    x, next := Amount(next, if xs == [] then 0 else xs[|xs| - 1]);
    xs := xs + [x];
  }
}

method Generate(state: nat) returns (i: Invoice, next: nat)
{
  var kinds := [("S", Some(190000)), ("S", Some(70000)), ("S", Some(55000)), ("S", Some(107000)), ("S", Some(50000)),
                ("S", Some(3333)), ("S", Some(1)), ("L", Some(70000)), ("Z", Some(0)), ("E", Some(0)), ("O", None)];
  var groups := [];
  next := state;
  var size;
  size, next := Next(next, 4); // the average number of groups varies from one to four
  for k := 0 to |kinds| {
    var pick;
    pick, next := Next(next, |kinds|);
    if pick <= size {
      // Without a line the group consists of adjustments only.
      var hasLines, lines, allowances, charges, some;
      hasLines, next := Next(next, 5);
      lines, next := AmountList(next, 1);
      some, next := Next(next, 2);
      allowances, next := AmountList(next, if hasLines == 0 then 1 else 0);
      charges, next := AmountList(next, 0);
      groups := groups + [Group(kinds[k].0, kinds[k].1, if hasLines == 0 then [] else lines,
                                if some == 0 || hasLines == 0 then allowances else [], if some == 0 then charges else [])];
    }
  }
  var prepaid, rounding;
  prepaid, next := OptionalAmount(next);
  rounding, next := OptionalAmount(next);
  i := Invoice(groups, prepaid, rounding);
}

method OptionalAmount(state: nat) returns (x: Option, next: nat)
{
  var some, cents;
  some, next := Next(state, 2);
  cents, next := Amount(next, 0);
  x := if some == 0 then None else Some(cents);
}
