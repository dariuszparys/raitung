#!/usr/bin/env python3
"""Derives deliberately invalid invoices from one valid instance of the XRechnung test suite.

Purpose: the rules that call xsl:function (u:slack, u:decimalOrZero, xr:checkIBAN) should not only pass
in the oracle comparison but also fire. The test suite itself is not checked in;
this script only describes the changes.

Usage: python3 testdata/mutants.py <directory-with-testsuite-cii> <target-directory>
"""

import sys
from pathlib import Path

SOURCE = Path(sys.argv[1]) / "01.01_comprehensive_test_uncefact.xml"
TARGET = Path(sys.argv[2])
TARGET.mkdir(parents=True, exist_ok=True)
base = SOURCE.read_text(encoding="utf-8")

# (file name, old text, new text, which occurrence): every mutant changes exactly one place.
MUTANTS = [
    ("m0-unchanged.xml", None, None, 0),
    ("m1-iban-check-digit.xml", "DE79000000001234567890", "DE78000000001234567890", 1),
    ("m2-iban-with-spaces.xml", "DE79000000001234567890", "DE79 0000 0000 1234 5678 90", 1),
    ("m3-iban-lowercase.xml", "DE79000000001234567890", "de79000000001234567890", 1),
    ("m4-allowance-percent-wrong.xml", "<ram:ActualAmount>20</ram:ActualAmount>", "<ram:ActualAmount>21</ram:ActualAmount>", 1),
    ("m5-allowance-within-tolerance.xml", "<ram:ActualAmount>20</ram:ActualAmount>", "<ram:ActualAmount>20.02</ram:ActualAmount>", 1),
    ("m6-allowance-just-outside-tolerance.xml", "<ram:ActualAmount>20</ram:ActualAmount>", "<ram:ActualAmount>20.021</ram:ActualAmount>", 1),
    ("m7-net-price-not-gross-minus-allowance.xml", "<ram:ChargeAmount>158.1250000000</ram:ChargeAmount>",
     "<ram:ChargeAmount>158.1350000000</ram:ChargeAmount>", 1),
    ("m8-line-net-wrong.xml", "<ram:LineTotalAmount>4743.75</ram:LineTotalAmount>",
     "<ram:LineTotalAmount>4748.75</ram:LineTotalAmount>", 1),
    ("m9-line-net-within-tolerance.xml", "<ram:LineTotalAmount>4743.75</ram:LineTotalAmount>",
     "<ram:LineTotalAmount>4743.77</ram:LineTotalAmount>", 1),
    ("m10-price-allowance-missing.xml", "<ram:ActualAmount>10.000000000000000000</ram:ActualAmount>", "", 1),
]

for file, old, new, occurrence in MUTANTS:
    text = base
    if old is not None:
        position = -1
        for _ in range(occurrence):
            position = text.index(old, position + 1)
        text = text[:position] + new + text[position + len(old):]
    (TARGET / file).write_text(text, encoding="utf-8")

print(f"{len(MUTANTS)} mutants in {TARGET}")
