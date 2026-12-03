#!/usr/bin/env python3
"""Derives deliberately invalid UBL invoices from one valid instance of the XRechnung test suite.

The UBL counterpart of mutants_cii.py. Purpose: the XRechnung UBL rules that call xsl:function (u:slack in
PEPPOL-EN16931-R040 and R120, xr:checkIBAN in BR-DE-19) and the price rule PEPPOL-EN16931-R046 should not only
pass in the oracle comparison but also fire. The test suite is downloaded by eng/fetch-test-inputs.sh and never
checked in; this script only describes the changes. Every mutant changes exactly one place.

Places in 01.01_comprehensive_test_ubl.xml:
  - the IBAN DE79000000001234567890 of the first PaymentMeans (code 58)
  - the first document level AllowanceCharge: a charge of 10 % of BaseAmount 100, Amount 10
  - the first InvoiceLine: LineExtensionAmount 4743.75 = 30 x 158.125 (net price), plus two charges of 20, minus
    two allowances of 20; its Price has a price allowance of 10 from the gross price 168.125

Usage: python3 -I eng/oracle/generators/mutants_ubl.py <test-suite-instances-directory> <target-directory>
"""

import sys
from pathlib import Path

sys.dont_write_bytecode = True  # keep the source tree free of __pycache__
sys.path.insert(0, str(Path(__file__).resolve().parent))
import mutants_cii  # noqa: E402

SOURCE_NAME = "01.01_comprehensive_test_ubl.xml"

AMOUNT_10 = '<cbc:Amount currencyID="EUR">10</cbc:Amount>'
LINE_NET = '<cbc:LineExtensionAmount currencyID="EUR">4743.75</cbc:LineExtensionAmount>'

# (file name, old text, new text, which occurrence)
MUTANTS = [
    ("m0-unchanged.xml", None, None, 0),
    ("m1-iban-check-digit.xml", "DE79000000001234567890", "DE78000000001234567890", 1),
    ("m2-iban-with-spaces.xml", "DE79000000001234567890", "DE79 0000 0000 1234 5678 90", 1),
    ("m3-iban-lowercase.xml", "DE79000000001234567890", "de79000000001234567890", 1),
    ("m4-allowance-percent-wrong.xml", AMOUNT_10, '<cbc:Amount currencyID="EUR">11</cbc:Amount>', 1),
    ("m5-allowance-within-tolerance.xml", AMOUNT_10, '<cbc:Amount currencyID="EUR">10.02</cbc:Amount>', 1),
    ("m6-allowance-just-outside-tolerance.xml", AMOUNT_10, '<cbc:Amount currencyID="EUR">10.021</cbc:Amount>', 1),
    ("m7-net-price-not-gross-minus-allowance.xml", '<cbc:PriceAmount currencyID="EUR">158.125</cbc:PriceAmount>',
     '<cbc:PriceAmount currencyID="EUR">158.135</cbc:PriceAmount>', 1),
    ("m8-line-net-wrong.xml", LINE_NET,
     '<cbc:LineExtensionAmount currencyID="EUR">4748.75</cbc:LineExtensionAmount>', 1),
    ("m9-line-net-within-tolerance.xml", LINE_NET,
     '<cbc:LineExtensionAmount currencyID="EUR">4743.77</cbc:LineExtensionAmount>', 1),
    # The fifth Amount of 10 is the price allowance of the first line (BT-147).
    ("m10-price-allowance-missing.xml", AMOUNT_10, "", 5),
]


def write_all(source_directory, target):
    matches = sorted(Path(source_directory).rglob(SOURCE_NAME))
    if len(matches) != 1:
        sys.exit(f"expected exactly one {SOURCE_NAME} under {source_directory}, found {len(matches)}")
    base = matches[0].read_text(encoding="utf-8")
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    for file, old, new, occurrence in MUTANTS:
        text = mutants_cii.apply(base, old, new, occurrence)
        if old is not None and text == base:
            sys.exit(f"{file}: the change does not alter the document")
        (target / file).write_text(text, encoding="utf-8")
    return len(MUTANTS)


def main(argv):
    if len(argv) != 3:
        sys.exit("usage: mutants_ubl.py <test-suite-instances-directory> <target-directory>")
    count = write_all(argv[1], argv[2])
    print(f"{count} UBL mutants in {argv[2]}")


if __name__ == "__main__":
    main(sys.argv)
