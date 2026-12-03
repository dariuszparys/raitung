#!/usr/bin/env python3
"""Derives deliberately invalid CII invoices from one valid instance of the XRechnung test suite.

Ported from the Schematron spike (spike/schematron/testdata/mutants.py). Purpose: the rules that call
xsl:function (u:slack, u:decimalOrZero, xr:checkIBAN) should not only pass in the oracle comparison but also
fire. The test suite is downloaded by eng/fetch-test-inputs.sh and never checked in; this script only describes
the changes. Every mutant changes exactly one place.

Usage: python3 -I eng/oracle/generators/mutants_cii.py <test-suite-instances-directory> <target-directory>
"""

import sys
from pathlib import Path

SOURCE_NAME = "01.01_comprehensive_test_uncefact.xml"

# (file name, old text, new text, which occurrence)
MUTANTS = [
    ("m0-unchanged.xml", None, None, 0),
    ("m1-iban-check-digit.xml", "DE79000000001234567890", "DE78000000001234567890", 1),
    ("m2-iban-with-spaces.xml", "DE79000000001234567890", "DE79 0000 0000 1234 5678 90", 1),
    ("m3-iban-lowercase.xml", "DE79000000001234567890", "de79000000001234567890", 1),
    ("m4-allowance-percent-wrong.xml", "<ram:ActualAmount>20</ram:ActualAmount>",
     "<ram:ActualAmount>21</ram:ActualAmount>", 1),
    ("m5-allowance-within-tolerance.xml", "<ram:ActualAmount>20</ram:ActualAmount>",
     "<ram:ActualAmount>20.02</ram:ActualAmount>", 1),
    ("m6-allowance-just-outside-tolerance.xml", "<ram:ActualAmount>20</ram:ActualAmount>",
     "<ram:ActualAmount>20.021</ram:ActualAmount>", 1),
    ("m7-net-price-not-gross-minus-allowance.xml", "<ram:ChargeAmount>158.1250000000</ram:ChargeAmount>",
     "<ram:ChargeAmount>158.1350000000</ram:ChargeAmount>", 1),
    ("m8-line-net-wrong.xml", "<ram:LineTotalAmount>4743.75</ram:LineTotalAmount>",
     "<ram:LineTotalAmount>4748.75</ram:LineTotalAmount>", 1),
    ("m9-line-net-within-tolerance.xml", "<ram:LineTotalAmount>4743.75</ram:LineTotalAmount>",
     "<ram:LineTotalAmount>4743.77</ram:LineTotalAmount>", 1),
    ("m10-price-allowance-missing.xml", "<ram:ActualAmount>10.000000000000000000</ram:ActualAmount>", "", 1),
]


def find_source(directory):
    matches = sorted(Path(directory).rglob(SOURCE_NAME))
    if len(matches) != 1:
        sys.exit(f"expected exactly one {SOURCE_NAME} under {directory}, found {len(matches)}")
    return matches[0]


def apply(base, old, new, occurrence):
    if old is None:
        return base
    position = -1
    for _ in range(occurrence):
        position = base.index(old, position + 1)
    return base[:position] + new + base[position + len(old):]


def write_all(source_directory, target, mutants=MUTANTS):
    base = find_source(source_directory).read_text(encoding="utf-8")
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    for file, old, new, occurrence in mutants:
        (target / file).write_text(apply(base, old, new, occurrence), encoding="utf-8")
    return len(mutants)


def main(argv):
    if len(argv) != 3:
        sys.exit("usage: mutants_cii.py <test-suite-instances-directory> <target-directory>")
    count = write_all(argv[1], argv[2])
    print(f"{count} CII mutants in {argv[2]}")


if __name__ == "__main__":
    main(sys.argv)
