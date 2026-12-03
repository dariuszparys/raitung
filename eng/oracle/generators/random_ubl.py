#!/usr/bin/env python3
"""Writes random UBL 2.1 invoices and credit notes for the oracle corpus ubl-random (fixed seed, so repeatable).

Same spirit as random_cii.py, with more variety in structure: 1 to 5 lines, document level allowances and
charges (some with percentage and base amount), price allowances and price base quantities, line allowances and
charges, VAT categories S, Z, E and AE, optional invoice period and delivery, payment means 30, 58 and 59, and now
and then an IBAN with a wrong check digit. A quarter of the documents is kept clean (two decimal places, consistent
totals); the others get amounts with 0 to 4 decimal places, half cents, negative quantities and totals off by a cent,
half a cent or a tenth of a cent. All data is made up.

Usage: python3 -I eng/oracle/generators/random_ubl.py <target-directory> [count]
"""

import random
import sys
from decimal import ROUND_HALF_DOWN, ROUND_HALF_UP, Decimal
from pathlib import Path

sys.dont_write_bytecode = True  # keep the source tree free of __pycache__
sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_ubl import (CEN, XR, AllowanceCharge, Document, Line, Payment, iban,  # noqa: E402
                          wrong_check_digits, write)

SEED = 20261204
CENT = Decimal("0.01")
CATEGORY_SETS = [
    [("S", "19")],
    [("S", "19"), ("S", "7")],
    [("S", "19"), ("Z", "0")],
    [("S", "7"), ("E", "0")],
    [("S", "19"), ("S", "7"), ("Z", "0"), ("E", "0")],
    [("AE", "0")],
    [("AE", "0"), ("S", "19")],
]
NAMES = ["Beratung", "Fachbuch", "Wartung", "Kleinteil", "Lizenz", "Montage", "Schulung", "Versandkarton"]
UNITS = ["C62", "HUR", "KGM", "MTR", "H87"]


def text(value):
    return format(value, "f")


def write_all(target, count=150, seed=SEED):
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    rng = random.Random(seed)

    def amount(places, limit):
        return Decimal(rng.randint(1, limit * 10 ** places)).scaleb(-places)

    def round_cent(value, messy):
        rounding = rng.choice([ROUND_HALF_UP, ROUND_HALF_UP, ROUND_HALF_DOWN]) if messy else ROUND_HALF_UP
        return value.quantize(CENT, rounding=rounding)

    def disturb(value, messy):
        """In messy documents: sometimes off by a cent, half a cent or a tenth of a cent."""
        if not messy or rng.random() < 0.6:
            return value
        return value + rng.choice([Decimal("0.01"), Decimal("-0.01"), Decimal("0.005"), Decimal("-0.005"),
                                   Decimal("0.001"), Decimal("-0.001"), Decimal("0.02"), Decimal("1")])

    def places(messy):
        return rng.choice([0, 1, 2, 2, 2, 3, 3, 4]) if messy else rng.choice([0, 2, 2])

    for number in range(1, count + 1):
        messy = rng.random() < 0.75
        credit = rng.random() < 0.25
        sign = -1 if rng.random() < 0.15 else 1
        large = rng.random() < 0.1
        categories = rng.choice(CATEGORY_SETS)

        lines = []
        per_rate = {}
        for _ in range(rng.randint(1, 5)):
            quantity = Decimal(rng.randint(1, 20)) if rng.random() < 0.7 else amount(rng.choice([1, 2, 3]), 50)
            price = amount(places(messy), 2_000_000 if large else 500)
            base_quantity = rng.choice([None, None, None, None, Decimal(10), Decimal(100)])
            net = quantity * price / (base_quantity or 1) * sign
            gross = discount = None
            if rng.random() < 0.2:
                discount = amount(2, 20)
                gross = price + discount
                if messy and rng.random() < 0.3:
                    gross += rng.choice([Decimal("0.01"), Decimal("-0.01"), Decimal("0.5")])
            line_charges = []
            for _ in range(rng.choice([0, 0, 0, 0, 1, 2])):
                is_charge = rng.random() < 0.4
                value = amount(2, 30)
                line_charges.append(AllowanceCharge(is_charge, text(value), "Zuschlag" if is_charge else "Rabatt",
                                                    "ABL" if is_charge else "95"))
                net += value if is_charge else -value
            pick = rng.random()
            if not messy or pick < 0.5:
                net = round_cent(net, messy)
            elif pick < 0.75:
                net = round_cent(net, messy) + rng.choice([Decimal("0.005"), Decimal("-0.005")])
            if messy and rng.random() < 0.1:
                # Beyond the tolerance of u:slack (0.02): PEPPOL-EN16931-R120 warns.
                net = round_cent(net, messy) + rng.choice([Decimal("0.03"), Decimal("-0.05"), Decimal("1")])
            category, rate = rng.choice(categories)
            period = ("2026-11-01", "2026-11-15") if rng.random() < 0.15 else None
            lines.append(Line(rng.choice(NAMES), text(quantity * sign), rng.choice(UNITS), text(price), text(net),
                              category, rate, base_quantity=text(base_quantity) if base_quantity else None,
                              gross=text(gross) if gross is not None else None,
                              discount=text(discount) if discount is not None else None,
                              allowances=line_charges, period=period))
            per_rate[(category, rate)] = per_rate.get((category, rate), Decimal(0)) + net

        allowances = []
        allowance_sum = charge_sum = Decimal(0)
        for _ in range(rng.choice([0, 0, 1, 2])):
            is_charge = rng.random() < 0.4
            category, rate = rng.choice(list(per_rate))
            base = percent = None
            if rng.random() < 0.4:
                base = round_cent(abs(per_rate[(category, rate)]) or Decimal(100), messy)
                percent = Decimal(rng.choice([2, 3, 5, 10]))
                value = disturb(round_cent(base * percent / 100, messy), messy)
            else:
                value = amount(rng.choice([2, 2, 3]) if messy else 2, 50)
            allowances.append(AllowanceCharge(is_charge, text(value), "Fracht" if is_charge else "Rabatt",
                                              "FC" if is_charge else "95", category, rate,
                                              base=text(base) if base is not None else None,
                                              percent=text(percent) if percent is not None else None))
            per_rate[(category, rate)] += value if is_charge else -value
            if is_charge:
                charge_sum += value
            else:
                allowance_sum += value

        subtotals = []
        tax_sum = Decimal(0)
        for (category, rate), basis in per_rate.items():
            tax = round_cent(basis * Decimal(rate) / 100, messy)
            tax_sum += tax
            subtotals.append((text(disturb(round_cent(basis, messy), messy)), text(disturb(tax, messy)),
                              category, rate))

        net_sum = round_cent(sum(Decimal(line.net) for line in lines), messy)
        exclusive = net_sum - allowance_sum + charge_sum
        inclusive = exclusive + tax_sum
        totals = {"LineExtensionAmount": text(disturb(net_sum, messy)),
                  "TaxExclusiveAmount": text(disturb(exclusive, messy)),
                  "TaxInclusiveAmount": text(disturb(inclusive, messy))}
        if allowance_sum:
            totals["AllowanceTotalAmount"] = text(disturb(allowance_sum, messy))
        if charge_sum:
            totals["ChargeTotalAmount"] = text(disturb(charge_sum, messy))
        payable = inclusive
        if rng.random() < 0.1 and inclusive > 0:
            prepaid = round_cent(inclusive / 4, messy)
            totals["PrepaidAmount"] = text(prepaid)
            payable -= prepaid
        totals["PayableAmount"] = text(disturb(payable, messy))

        account = iban(f"{rng.randint(10000000, 89999999)}", f"{rng.randint(0, 9999999999)}")
        if rng.random() < 0.1:
            account = wrong_check_digits(account)
        code = rng.choice(["30", "58", "58", "59"])
        payment = Payment(code, account, f"MANDAT-{number:03d}" if code == "59" else None)

        kind = "CreditNote" if credit else "Invoice"
        type_code = "381" if credit or (sign < 0 and rng.random() < 0.5) else "380"
        write(target, Document(
            f"u{number:03d}.xml", f"Random {'credit note' if credit else 'invoice'}, seed {seed}"
            + (", messy." if messy else ", clean."),
            lines, subtotals, text(disturb(tax_sum, messy)), totals, kind=kind, type_code=type_code,
            number=f"U-{number:03d}",
            customization=XR if rng.random() < 0.6 else CEN, allowances=allowances, payment=payment,
            period=("2026-11-01", "2026-11-30") if rng.random() < 0.5 else None,
            delivery=("2026-11-20", "Hamburg", "20095", "DE") if rng.random() < 0.4 else None,
            buyer_vat="DE987654321" if any(c == "AE" for c, _ in per_rate) else None))
    return count


def main(argv):
    if len(argv) not in (2, 3):
        sys.exit("usage: random_ubl.py <target-directory> [count]")
    count = write_all(argv[1], int(argv[2]) if len(argv) == 3 else 150)
    print(f"{count} random UBL documents in {argv[1]}")


if __name__ == "__main__":
    main(sys.argv)
