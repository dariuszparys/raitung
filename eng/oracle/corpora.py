#!/usr/bin/env python3
"""Builds the oracle test corpora.

  corpora.py committed   regenerates the checked-in corpora tests/oracle/corpora/<corpus>/ from the generators
  corpora.py fetched     builds the corpora from downloaded inputs into .tools/corpora/<corpus>/ (never committed):
                         cii-xr-testsuite, ubl-xr-testsuite  the XRechnung test suite split by root element
                         cii-xr-mutants, ubl-xr-mutants      mutants of one comprehensive test suite instance each
                         cii-cen-examples, ubl-cen-examples  the CEN examples (EUPL-1.2)
                         peppol-examples{,-3.1.0}             whole UBL examples, Peppol BIS Billing 3.0.22 and 3.1.0

Every corpus directory is emptied and rebuilt, so the result does not depend on earlier runs. Standard library only.
"""

import shutil
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
sys.dont_write_bytecode = True  # keep the source tree free of __pycache__
sys.path.insert(0, str(HERE / "generators"))

import generate_cii  # noqa: E402
import generate_ubl  # noqa: E402
import mutants_cii  # noqa: E402
import mutants_ubl  # noqa: E402
import random_cii  # noqa: E402
import random_ubl  # noqa: E402

COMMITTED = REPO / "tests" / "oracle" / "corpora"
FETCHED = REPO / ".tools" / "corpora"
TEST_SUITE = REPO / ".tools" / "oracle" / "xr-testsuite" / "instances"
CEN = REPO / ".tools" / "rules" / "cen-1.3.16"
PEPPOL_EXAMPLES = {
    "peppol-examples": REPO / ".tools" / "oracle" / "peppol-3.0.22" / "examples",
    "peppol-examples-3.1.0": REPO / ".tools" / "oracle" / "peppol-3.1.0" / "examples",
}

CII_ROOT = "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice"
UBL_ROOTS = ("{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice",
             "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote")


def fresh(directory):
    if directory.exists():
        shutil.rmtree(directory)
    directory.mkdir(parents=True)
    return directory


def root_tag(path):
    for _, element in ET.iterparse(path, events=("start",)):
        return element.tag
    return None


def xml_files(directory):
    return sorted(p for p in Path(directory).rglob("*") if p.is_file() and p.suffix.lower() == ".xml")


def copy_flat(files, target):
    """Copies files into one directory under their original names; the names must stay unique."""
    seen = {}
    for path in files:
        if path.name in seen:
            sys.exit(f"duplicate file name {path.name}: {seen[path.name]} and {path}")
        seen[path.name] = path
        shutil.copyfile(path, target / path.name)
    return len(files)


def committed():
    counts = {
        "cii-testdata": generate_cii.write_all(fresh(COMMITTED / "cii-testdata")),
        "cii-random": random_cii.write_all(fresh(COMMITTED / "cii-random")),
        "ubl-testdata": generate_ubl.write_all(fresh(COMMITTED / "ubl-testdata")),
        "ubl-random": random_ubl.write_all(fresh(COMMITTED / "ubl-random")),
    }
    for name, count in counts.items():
        print(f"{name}: {count} files in {(COMMITTED / name).relative_to(REPO)}")


def fetched():
    missing = [p for p in (TEST_SUITE, CEN / "cii" / "examples", CEN / "ubl" / "examples", *PEPPOL_EXAMPLES.values())
               if not p.is_dir()]
    if missing:
        sys.exit("missing inputs (run eng/fetch-test-inputs.sh): " + ", ".join(str(p) for p in missing))
    suite = xml_files(TEST_SUITE)
    counts = {
        "cii-xr-testsuite": copy_flat([p for p in suite if root_tag(p) == CII_ROOT],
                                      fresh(FETCHED / "cii-xr-testsuite")),
        "ubl-xr-testsuite": copy_flat([p for p in suite if root_tag(p) in UBL_ROOTS],
                                      fresh(FETCHED / "ubl-xr-testsuite")),
        "cii-xr-mutants": mutants_cii.write_all(TEST_SUITE, fresh(FETCHED / "cii-xr-mutants")),
        "ubl-xr-mutants": mutants_ubl.write_all(TEST_SUITE, fresh(FETCHED / "ubl-xr-mutants")),
        "cii-cen-examples": copy_flat(xml_files(CEN / "cii" / "examples"), fresh(FETCHED / "cii-cen-examples")),
        "ubl-cen-examples": copy_flat(xml_files(CEN / "ubl" / "examples"), fresh(FETCHED / "ubl-cen-examples")),
    }
    for name, directory in PEPPOL_EXAMPLES.items():
        counts[name] = copy_flat(xml_files(directory), fresh(FETCHED / name))
    other = [p for p in suite if root_tag(p) != CII_ROOT and root_tag(p) not in UBL_ROOTS]
    if other:
        sys.exit("test suite files with an unknown root element: " + ", ".join(str(p) for p in other))
    for name, count in counts.items():
        print(f"{name}: {count} files in {(FETCHED / name).relative_to(REPO)}")


def main(argv):
    if argv[1:] == ["committed"]:
        committed()
    elif argv[1:] == ["fetched"]:
        fetched()
    else:
        sys.exit("usage: corpora.py committed|fetched")


if __name__ == "__main__":
    main(sys.argv)
