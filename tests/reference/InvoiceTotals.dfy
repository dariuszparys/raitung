// Reference for the invoice totals rules BR-CO-10 to BR-CO-17 of EN 16931 and for the VAT breakdown they build on,
// independent of Raitung's code.
//
// Amounts are whole cents in one currency, without a size limit. The model takes these values as given:
//   - each line net amount (BT-131), allowance (BT-92) and charge (BT-99), already rounded to cents
//   - the VAT category and rate on each of them. Categories without tax always carry the same rate.
//   - that every line counts. Subtotals and information lines of the EXTENDED profile are not part of the model.
//
// `Rules` states what the rules demand and `Calculate` computes it. The proofs hold for every invoice of the model:
//   - `CalculateFollowsRules`: the computed totals satisfy all rules
//   - `RulesLeaveNoChoice`: no other totals do. It fails if a rule is dropped or weakened.
//   - `GroupsAreDistinct`, `GroupsAddUp`: every amount is in exactly one VAT group, and nothing is lost between them
//   - `OrderDoesNotMatter`: the taxable amount of a group doesn't depend on the order of lines, allowances and charges
// The order of the groups is only fixed so that there is one result. EN 16931 doesn't prescribe it.
// None of the proofs says anything about the C# code. TotalsReferenceTests.cs compares that with the cases printed by `Main`.

datatype Option = None | Some(value: int)

datatype Kind = Line | Allowance | Charge

// One entry of the VAT breakdown (BG-23) per category and rate. The rate is in units of 0.0001 %, so 19 % is 190000.
// Category O has no rate.
datatype Key = Key(category: string, rate: Option)

datatype Item = Item(kind: Kind, key: Key, cents: int)

datatype Invoice = Invoice(items: seq<Item>, prepaid: Option, rounding: Option)

datatype Totals = Totals(
  lines: int,             // BT-106
  allowances: Option,     // BT-107, absent without an allowance
  charges: Option,        // BT-108, absent without a charge
  taxExclusive: int,      // BT-109
  vat: int,               // BT-110
  taxInclusive: int,      // BT-112
  due: int,               // BT-115
  groups: seq<Key>,       // BT-118 and BT-119
  taxable: seq<int>,      // BT-116 per group
  tax: seq<int>)          // BT-117 per group

const RateScale := 1000000 // 100 % in units of 0.0001 %

function Sum(xs: seq<int>): int { if |xs| == 0 then 0 else xs[0] + Sum(xs[1..]) }

function Of(kind: Kind, items: seq<Item>): seq<int>
{
  if |items| == 0 then [] else (if items[0].kind == kind then [items[0].cents] else []) + Of(kind, items[1..])
}

// The categories and rates of the invoice in the order of their first appearance.
function Keys(items: seq<Item>): seq<Key>
{
  if |items| == 0 then [] else
    var keys := Keys(items[..|items| - 1]);
    var key := items[|items| - 1].key;
    if key in keys then keys else keys + [key]
}

function Signed(x: Item): int { if x.kind == Allowance then -x.cents else x.cents }

// The taxable amount of a group: its lines minus its allowances plus its charges.
function Base(items: seq<Item>, key: Key): int
{
  if |items| == 0 then 0 else (if items[0].key == key then Signed(items[0]) else 0) + Base(items[1..], key)
}

function Bases(items: seq<Item>, keys: seq<Key>): seq<int>
  ensures |Bases(items, keys)| == |keys|
  ensures forall k :: 0 <= k < |keys| ==> Bases(items, keys)[k] == Base(items, keys[k])
{ if |keys| == 0 then [] else [Base(items, keys[0])] + Bases(items, keys[1..]) }

function OrZero(x: Option): int { if x.Some? then x.value else 0 }
function Abs(x: int): nat { if x < 0 then -x else x }

// `r` is the whole number nearest to n / d, and the one further from zero if two are equally near.
ghost predicate IsRounded(n: int, d: int, r: int)
  requires d > 0
{
  && 2 * Abs(r * d - n) <= d
  && (2 * Abs(r * d - n) == d ==> Abs(r * d) > Abs(n))
}

ghost predicate Rules(i: Invoice, t: Totals)
{
  && t.lines == Sum(Of(Line, i.items))                                                // BR-CO-10
  && t.allowances.Some? == (Of(Allowance, i.items) != [])
  && OrZero(t.allowances) == Sum(Of(Allowance, i.items))                              // BR-CO-11
  && t.charges.Some? == (Of(Charge, i.items) != [])
  && OrZero(t.charges) == Sum(Of(Charge, i.items))                                    // BR-CO-12
  && t.taxExclusive == t.lines - OrZero(t.allowances) + OrZero(t.charges)             // BR-CO-13
  && t.vat == Sum(t.tax)                                                              // BR-CO-14
  && t.taxInclusive == t.taxExclusive + t.vat                                         // BR-CO-15
  && t.due == t.taxInclusive - OrZero(i.prepaid) + OrZero(i.rounding)                 // BR-CO-16
  && t.groups == Keys(i.items)
  && |t.taxable| == |t.tax| == |t.groups|
  && (forall k :: 0 <= k < |t.groups| ==> t.taxable[k] == Base(i.items, t.groups[k])) // BR-S-08 and its counterparts
  && (forall k :: 0 <= k < |t.groups| ==>
        IsRounded(t.taxable[k] * OrZero(t.groups[k].rate), RateScale, t.tax[k]))      // BR-CO-17, without its tolerance
}

function Round(n: int, d: int): int
  requires d > 0
{
  var magnitude := (2 * Abs(n) + d) / (2 * d);
  if n < 0 then -magnitude else magnitude
}

function Calculate(i: Invoice): Totals
{
  var lines := Sum(Of(Line, i.items));
  var allowances := Of(Allowance, i.items);
  var charges := Of(Charge, i.items);
  var groups := Keys(i.items);
  var taxable := Bases(i.items, groups);
  var tax := seq(|groups|, k requires 0 <= k < |groups| => Round(taxable[k] * OrZero(groups[k].rate), RateScale));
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
    groups,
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
  var t := Calculate(i);
  forall k | 0 <= k < |t.groups|
    ensures IsRounded(t.taxable[k] * OrZero(t.groups[k].rate), RateScale, t.tax[k])
  {
    RoundIsRounded(t.taxable[k] * OrZero(t.groups[k].rate), RateScale);
  }
}

lemma RulesLeaveNoChoice(i: Invoice, t: Totals)
  requires Rules(i, t)
  ensures t == Calculate(i)
{
  CalculateFollowsRules(i);
  var c := Calculate(i);
  forall k | 0 <= k < |t.groups|
    ensures t.tax[k] == c.tax[k]
  {
    RoundedIsUnique(t.taxable[k] * OrZero(t.groups[k].rate), RateScale, t.tax[k], c.tax[k]);
  }
  assert t.taxable == c.taxable;
  assert t.tax == c.tax;
}

// Every category and rate on the invoice has one group, and there are no other groups.
lemma GroupsAreDistinct(items: seq<Item>)
  ensures Distinct(Keys(items))
  ensures forall key :: key in Keys(items) <==> exists x :: x in items && x.key == key
{
  if |items| > 0 {
    var last := items[|items| - 1];
    GroupsAreDistinct(items[..|items| - 1]);
    assert items == items[..|items| - 1] + [last];
  }
}

ghost predicate Distinct(keys: seq<Key>) { forall j, k :: 0 <= j < k < |keys| ==> keys[j] != keys[k] }

// The taxable amounts of the groups add up to the invoice total without VAT.
lemma GroupsAddUp(i: Invoice)
  ensures Sum(Calculate(i).taxable) == Calculate(i).taxExclusive
{
  GroupsAreDistinct(i.items);
  BasesAddUp(i.items, Keys(i.items));
}

lemma BasesAddUp(items: seq<Item>, keys: seq<Key>)
  requires Distinct(keys) && forall x :: x in items ==> x.key in keys
  ensures Sum(Bases(items, keys)) == Sum(Of(Line, items)) - Sum(Of(Allowance, items)) + Sum(Of(Charge, items))
{
  if |items| == 0 {
    NothingAddsNothing(keys);
  } else {
    BasesAddUp(items[1..], keys);
    CountedOnce(items, keys);
    FirstOf(Line, items);
    FirstOf(Allowance, items);
    FirstOf(Charge, items);
  }
}

lemma FirstOf(kind: Kind, items: seq<Item>)
  requires |items| > 0
  ensures Sum(Of(kind, items)) == Sum(Of(kind, items[1..])) + if items[0].kind == kind then items[0].cents else 0
{
  if items[0].kind == kind {
    assert Of(kind, items) == [items[0].cents] + Of(kind, items[1..]);
  } else {
    assert Of(kind, items) == [] + Of(kind, items[1..]) == Of(kind, items[1..]);
  }
}

lemma NothingAddsNothing(keys: seq<Key>)
  ensures Sum(Bases([], keys)) == 0
{ if |keys| > 0 { NothingAddsNothing(keys[1..]); } }

// The first item changes the taxable amount of one group only.
lemma CountedOnce(items: seq<Item>, keys: seq<Key>)
  requires |items| > 0 && Distinct(keys)
  ensures Sum(Bases(items, keys)) == Sum(Bases(items[1..], keys)) + if items[0].key in keys then Signed(items[0]) else 0
{
  if |keys| > 0 { CountedOnce(items, keys[1..]); }
}

lemma OrderDoesNotMatter(a: seq<Item>, b: seq<Item>, key: Key)
  requires multiset(a) == multiset(b)
  ensures Base(a, key) == Base(b, key)
{
  if |a| == 0 {
    assert |multiset(b)| == 0;
  } else {
    assert a[0] in multiset(b);
    var k :| 0 <= k < |b| && b[k] == a[0];
    var rest := b[..k] + b[k + 1..];
    assert a == [a[0]] + a[1..];
    assert b == b[..k] + [b[k]] + b[k + 1..];
    assert multiset(a) == multiset([a[0]]) + multiset(a[1..]);
    assert multiset(b) == multiset(b[..k]) + multiset([b[k]]) + multiset(b[k + 1..]);
    assert multiset(rest) == multiset(b[..k]) + multiset(b[k + 1..]);
    assert multiset(a[1..]) == multiset(a) - multiset([a[0]]);
    assert multiset(rest) == multiset(b) - multiset([b[k]]);
    OrderDoesNotMatter(a[1..], rest, key);
    BaseAppend(b[..k], b[k + 1..], key);
    BaseAppend(b[..k], b[k..], key);
    assert b[..k] + b[k..] == b;
    assert b[k..][1..] == b[k + 1..];
  }
}

lemma BaseAppend(a: seq<Item>, b: seq<Item>, key: Key)
  ensures Base(a + b, key) == Base(a, key) + Base(b, key)
{
  if |a| == 0 { assert a + b == b; } else { assert (a + b)[1..] == a[1..] + b; }
}

const S19 := Key("S", Some(190000))
const S7 := Key("S", Some(70000))
const L7 := Key("L", Some(70000))
const Z := Key("Z", Some(0))
const E := Key("E", Some(0))
const O := Key("O", None)

// Worked by hand. 19 % of 140.50 is 26.695, which is halfway between two cents.
const Sale := Invoice(
  [Item(Line, S19, 10000), Item(Line, S7, 2000), Item(Line, S19, 5050), Item(Allowance, S19, 1000), Item(Charge, S7, 500)],
  Some(5000), Some(5))
const SaleTotals := Totals(17050, Some(1000), Some(500), 16550, 2845, 19395, 14400, [S19, S7], [14050, 2500], [2670, 175])

// The credit note for it must be its exact mirror.
const Credit := Invoice(
  [Item(Line, S19, -10000), Item(Line, S7, -2000), Item(Line, S19, -5050), Item(Allowance, S19, -1000), Item(Charge, S7, -500)],
  Some(-5000), Some(-5))
const CreditTotals := Totals(-17050, Some(-1000), Some(-500), -16550, -2845, -19395, -14400, [S19, S7], [-14050, -2500], [-2670, -175])

// One cent between amounts that cancel. On the way the sum exceeds what a decimal can hold with two decimal places.
const Huge := 40000000000000000000000000000
const Cent := Invoice(
  [Item(Line, Z, Huge), Item(Line, Z, Huge), Item(Line, Z, 1), Item(Line, Z, -Huge), Item(Line, Z, -Huge)], None, None)
const CentTotals := Totals(1, None, None, 1, 0, 1, 1, [Z], [1], [0])

// Categories that share a rate stay apart, and so do categories without tax.
const SameRate := Invoice(
  [Item(Line, S7, 1000), Item(Line, L7, 2000), Item(Line, Z, 500), Item(Line, E, 700), Item(Line, O, 300)], None, None)
const SameRateTotals := Totals(4500, None, None, 4500, 210, 4710, 4710, [S7, L7, Z, E, O], [1000, 2000, 500, 700, 300], [70, 140, 0, 0, 0])

// Prints the four worked examples and then `count` generated cases. The same seed gives the same cases.
method Main(args: seq<string>)
{
  expect |args| == 3, "usage: InvoiceTotals.dfy <seed> <count>";
  var seed := Parse(args[1]);
  var count := Parse(args[2]);
  expect 0 < seed < Modulus, "the seed must be between 1 and 2147483646";
  expect Calculate(Sale) == SaleTotals, "the sale differs from the result worked by hand";
  expect Calculate(Credit) == CreditTotals, "the credit note differs from the result worked by hand";

  expect Calculate(Cent) == CentTotals, "the lost cent differs from the result worked by hand";
  expect Calculate(SameRate) == SameRateTotals, "the shared rate differs from the result worked by hand";

  print "# seed ", seed, ", ", count, " generated cases after four worked by hand\n";
  PrintCase(Sale);
  PrintCase(Credit);
  PrintCase(Cent);
  PrintCase(SameRate);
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
  for k := 0 to |i.items| {
    var x := i.items[k];
    print match x.kind case Line => "line " case Allowance => "allowance " case Charge => "charge ";
    PrintKey(x.key);
    print x.cents, " ";
  }
  print "BT-113 ";
  PrintOption(i.prepaid);
  print " BT-114 ";
  PrintOption(i.rounding);
  print " = BT-106 ", t.lines, " BT-107 ";
  PrintOption(t.allowances);
  print " BT-108 ";
  PrintOption(t.charges);
  print " BT-109 ", t.taxExclusive;
  print " BT-110 ", t.vat, " BT-112 ", t.taxInclusive, " BT-115 ", t.due;
  for k := 0 to |t.groups| {
    print " group ";
    PrintKey(t.groups[k]);
    print t.taxable[k], " ", t.tax[k];
  }
  print "\n";
}

method PrintOption(x: Option) { if x.Some? { print x.value; } else { print "-"; } }

method PrintKey(key: Key)
{
  print key.category, " ";
  PrintOption(key.rate);
  print " ";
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

method Generate(state: nat) returns (i: Invoice, next: nat)
{
  var all := [S19, S7, Key("S", Some(55000)), Key("S", Some(107000)), Key("S", Some(50000)), Key("S", Some(3333)),
              Key("S", Some(1)), L7, Z, E, O];
  // Choose among a few groups, so that several items share one. Choosing one twice is fine.
  var keys: seq<Key>, size := [], 0;
  size, next := Next(state, 4);
  for k := 0 to size + 1
    invariant |keys| == k
  {
    var pick;
    pick, next := Next(next, |all|);
    keys := keys + [all[pick]];
  }

  var items: seq<Item>, count := [], 0;
  count, next := Next(next, 12);
  for k := 0 to count + 1 {
    var kind, key, cents;
    kind, next := Next(next, 6);
    key, next := Next(next, |keys|);
    cents, next := Amount(next, if items == [] then 0 else items[|items| - 1].cents);
    items := items + [Item(if kind == 0 then Allowance else if kind == 1 then Charge else Line, keys[key], cents)];
  }

  var prepaid, rounding;
  prepaid, next := OptionalAmount(next);
  rounding, next := OptionalAmount(next);
  i := Invoice(items, prepaid, rounding);
}

method OptionalAmount(state: nat) returns (x: Option, next: nat)
{
  var some, cents;
  some, next := Next(state, 2);
  cents, next := Amount(next, 0);
  x := if some == 0 then None else Some(cents);
}
