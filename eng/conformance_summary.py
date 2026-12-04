"""Compares the veraPDF and Mustang results of the conformance gate with the manifest.

Usage: conformance_summary.py <manifest.tsv> <verapdf.xml> <mustang report folder>

The manifest has one line per file, tab-separated: the file name, "valid" or "invalid", and optionally a comma-separated
list of ISO 19005-3 clauses. A valid file must pass veraPDF (PDF/A-3b) and Mustang without any warning; an invalid file
(a negative probe) must be rejected by Mustang, or by veraPDF on a listed clause when clauses are specified. Both reports are required.
Prints one line per file and exits with 1 if any file does not do what the manifest says.
"""
import pathlib
import sys
import xml.etree.ElementTree as ET


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def verapdf_results(path: pathlib.Path) -> dict[str, tuple[str, list[str]]]:
    """File name to (compliant, failed rule ids)."""
    results: dict[str, tuple[str, list[str]]] = {}
    text = path.read_text(encoding="utf-8", errors="replace")
    start = text.find("<report")
    if start < 0:
        return results
    root = ET.fromstring(text[start:])
    for job in root.iter("job"):
        name = job.findtext("item/name") or ""
        report = job.find("validationReport")
        status = "no verdict"
        if report is not None and report.get("jobEndStatus") == "normal":
            status = {"true": "pass", "false": "fail"}.get(report.get("isCompliant"), "no verdict")
        rules = [] if report is None else [
            f"{rule.get('clause')}-{rule.get('testNumber')}"
            for rule in report.iter("rule")
            if rule.get("status") == "failed"
        ]
        if report is None:
            rules = ["no validation report (" + (job.findtext("taskResult/exceptionMessage") or "parse failure")[:80] + ")"]
        results[pathlib.PurePosixPath(name).name] = (status, rules)
    return results


def mustang_result(path: pathlib.Path) -> tuple[str, list[str], list[str]]:
    """(status, errors, warnings) of one Mustang report."""
    if not path.exists():
        return "missing", [], []
    text = path.read_text(encoding="utf-8", errors="replace")
    start = text.find("<validation")
    if start < 0:
        return "no report", [], []
    root = ET.fromstring(text[start:text.rfind("</validation>") + len("</validation>")])
    summary = next((e for e in root if local(e.tag) == "summary"), None)
    status = summary.get("status", "no verdict") if summary is not None else "no verdict"
    def messages(kind: str) -> list[str]:
        return [" ".join((e.text or "").split())[:140] for e in root.iter() if local(e.tag) == kind]
    return status, messages("error"), messages("warning")


def main() -> int:
    manifest = pathlib.Path(sys.argv[1])
    verapdf = verapdf_results(pathlib.Path(sys.argv[2]))
    mustang = pathlib.Path(sys.argv[3])

    entries = [(line.split("\t") + ["", ""])[:3] for line in manifest.read_text(encoding="utf-8").splitlines() if line.strip()]
    failures = 0
    print(f"  {'file':48s} {'expected':20s} {'veraPDF':8s} {'Mustang':8s} result")
    print(f"  {'':48s} {'':20s} (invalid with clauses: veraPDF must fail one of them)")
    for name, expected, clauses in entries:
        pdf_status, rules = verapdf.get(name, ("missing", ["not in the veraPDF report"]))
        status, errors, warnings = mustang_result(mustang / (name.removesuffix(".pdf") + ".xml"))
        if pdf_status not in ("pass", "fail") or status not in ("valid", "invalid"):
            ok = False
        elif expected == "valid":
            ok = pdf_status == "pass" and status == "valid" and not warnings
        elif expected == "invalid" and clauses:
            wanted = [clause.strip() for clause in clauses.split(",") if clause.strip()]
            ok = pdf_status == "fail" and any(rule.startswith(clause + "-") for rule in rules for clause in wanted)
        elif expected == "invalid":
            ok = status == "invalid"
        else:
            ok = False
        failures += not ok
        verdict = "ok" if ok else "FAILED"
        label = f"{expected} {clauses}".strip()
        print(f"  {name:48s} {label:20s} {pdf_status:8s} {status:8s} {verdict}")
        if not ok or expected == "invalid":
            for rule in rules[:6]:
                print(f"      veraPDF: {rule}")
            for message in errors[:4]:
                print(f"      Mustang error: {message}")
        for message in warnings[:4]:
            print(f"      Mustang warning: {message}")

    print(f"{len(entries) - failures} of {len(entries)} files as expected")
    if not entries:
        print("the manifest is empty")
        return 1
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
