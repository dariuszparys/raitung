#!/usr/bin/env python3
"""Generates random invoices for the broad oracle comparison (fixed seed, so repeatable).

The invoices are made up and deliberately often wrong: amounts with 0 to 4 decimal places, half cents,
negative quantities, totals off by a cent or half a cent. The targets are the places where
xs:double, xs:decimal and round() drift apart.

Usage: python3 testdata/random_invoices.py <target-directory> [count]
"""

import random
import sys
from decimal import ROUND_HALF_DOWN, ROUND_HALF_UP, Decimal
from pathlib import Path

import generate  # as a side effect this rewrites the 14 fixed test invoices; that is harmless by design

TARGET = Path(sys.argv[1])
COUNT = int(sys.argv[2]) if len(sys.argv) > 2 else 150
TARGET.mkdir(parents=True, exist_ok=True)
generate.HERE = TARGET
rng = random.Random(20261203)
CENT = Decimal("0.01")
RATES = [("S", "19"), ("S", "7"), ("Z", "0")]


def text(value):
    return format(value, "f")


def amount(places=None, limit=5000):
    places = rng.choice([0, 1, 2, 2, 2, 3, 3, 4]) if places is None else places
    return Decimal(rng.randint(1, limit * 10 ** places)).scaleb(-places)


def round_cent(value):
    return value.quantize(CENT, rounding=rng.choice([ROUND_HALF_UP, ROUND_HALF_UP, ROUND_HALF_DOWN]))


def disturb(value):
    """Sometimes right, sometimes off by a cent, half a cent or a tenth of a cent."""
    pick = rng.random()
    if pick < 0.6:
        return value
    return value + rng.choice([Decimal("0.01"), Decimal("-0.01"), Decimal("0.005"), Decimal("-0.005"),
                                 Decimal("0.001"), Decimal("-0.001"), Decimal("0.02"), Decimal("1")])


for number in range(1, COUNT + 1):
    large = rng.random() < 0.1
    sign = -1 if rng.random() < 0.15 else 1
    lines = []
    per_rate = {}
    for _ in range(rng.randint(1, 4)):
        quantity = Decimal(rng.randint(1, 20)) if rng.random() < 0.7 else amount(rng.choice([1, 2, 3]), 50)
        price = amount(limit=2_000_000 if large else 500)
        net = quantity * price * sign
        # A quarter of the lines stays unrounded, another quarter ends on half a cent.
        pick = rng.random()
        if pick < 0.5:
            net = round_cent(net)
        elif pick < 0.75:
            net = round_cent(net) + rng.choice([Decimal("0.005"), Decimal("-0.005")])
        category, rate = rng.choice(RATES)
        lines.append(("Position", text(quantity * sign), "C62", text(price), text(net), category, rate))
        per_rate[(category, rate)] = per_rate.get((category, rate), Decimal(0)) + net

    allowances = []
    allowance_sum = charge_sum = Decimal(0)
    for _ in range(rng.choice([0, 0, 1, 2])):
        charge = rng.random() < 0.4
        value = amount(rng.choice([2, 2, 3]), 50)
        category, rate = rng.choice(list(per_rate))
        allowances.append((charge, text(value), "Random", category, rate))
        per_rate[(category, rate)] += value if charge else -value
        if charge:
            charge_sum += value
        else:
            allowance_sum += value

    taxes = []
    tax_sum = Decimal(0)
    for (category, rate), basis in per_rate.items():
        tax = round_cent(basis * Decimal(rate) / 100)
        tax_sum += tax
        taxes.append((text(disturb(tax)), text(disturb(round_cent(basis))), category, rate))

    net_sum = round_cent(sum(Decimal(p[4]) for p in lines))
    basis_sum = net_sum - allowance_sum + charge_sum
    grand_total = basis_sum + tax_sum
    more = {}
    if allowance_sum:
        more["AllowanceTotalAmount"] = text(disturb(allowance_sum))
    if charge_sum:
        more["ChargeTotalAmount"] = text(disturb(charge_sum))
    generate.invoice(
        f"r{number:03d}.xml", "Random invoice, seed 20261203.", lines, taxes,
        generate.totals(text(disturb(net_sum)), text(disturb(tax_sum)), text(disturb(grand_total)),
                        basis=text(disturb(basis_sum)), due=text(disturb(grand_total)), **more),
        allowances=allowances, type_code="381" if sign < 0 else "380")

print(f"{COUNT} random invoices in {TARGET}")
