#!/usr/bin/env python3
"""Regenerates the bundled code lists (src/Rechnungswerk/CodeLists/Data/*.txt).

Source: the Factur-X 1.09.2 code list database for the EN 16931 profile, published by FeRD under
Apache-2.0 and mirrored in the Mustang repository. The commit is pinned so the output is reproducible.

Usage: python3 -I eng/extract-codelists.py
"""
import pathlib
import sys
import urllib.request
import xml.etree.ElementTree as ET

COMMIT = "63db372a59227776615bbaaeb675bbd800e3fe59"
URL = (
    "https://raw.githubusercontent.com/ZUGFeRD/mustangproject/"
    + COMMIT
    + "/validator/src/main/resources/schematron/ZF_250/FACTUR-X_EN16931_codedb.xml"
)

# codedb list id -> (file name, title). The ids were mapped by looking at the rule contexts that
# reference each list in FACTUR-X_EN16931.sch.
LISTS = {
    "2": ("UNTDID-1001", "Document type (BT-3)"),
    "4": ("UNTDID-4451", "Text subject qualifier (BT-21)"),
    "6": ("UNTDID-7143", "Item type identification (BT-158 scheme)"),
    "7": ("ISO-3166-1", "Country (BT-40, BT-55, BT-159 and others)"),
    "8": ("UNECE-REC20-REC21", "Unit of measure (BT-130, BT-150)"),
    "10": ("UNTDID-5305", "VAT category (BT-95, BT-102, BT-118, BT-151)"),
    "11": ("UNTDID-5189", "Allowance reason (BT-98, BT-140)"),
    "12": ("UNTDID-7161", "Charge reason (BT-105, BT-145)"),
    "14": ("UNTDID-1153", "Reference qualifier (BT-18 and BT-128 scheme)"),
    "16": ("ISO-6523-ICD", "Identifier scheme (BT-29, BT-30 and others)"),
    "17": ("EAS", "Electronic address scheme (BT-34, BT-49)"),
    "21": ("MIME", "Attachment MIME code (BT-125)"),
    "24": ("ISO-4217", "Currency (BT-5, BT-6)"),
    "25": ("UNTDID-4461", "Payment means (BT-81)"),
    "26": ("VATEX", "VAT exemption reason (BT-121)"),
    "28": ("UNTDID-2475", "VAT point date code (BT-8)"),
}


def main() -> int:
    target = pathlib.Path(__file__).resolve().parent.parent / "src" / "Rechnungswerk" / "CodeLists" / "Data"
    target.mkdir(parents=True, exist_ok=True)
    with urllib.request.urlopen(URL) as response:
        root = ET.fromstring(response.read())
    lists = {cl.get("id"): [e.get("value") for e in cl] for cl in root}
    for list_id, (name, title) in LISTS.items():
        codes = lists[list_id]
        lines = [
            f"# {title}",
            "# Source: Factur-X 1.09.2, EN 16931 code list database (FeRD, Apache-2.0)",
            f"# Mustang commit {COMMIT}, list {list_id}",
            *codes,
        ]
        (target / f"{name}.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"{name}: {len(codes)} codes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
