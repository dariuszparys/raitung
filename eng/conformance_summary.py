"""Compares the veraPDF and Mustang results of the conformance gate with the manifest.

Usage: conformance_summary.py <manifest.tsv> <verapdf.xml> <mustang report folder>

The tab-separated manifest gives a file name, "valid" or "invalid", and optionally ISO 19005-3 clauses
or one exact rule (clause-test). A valid file must pass veraPDF (PDF/A-3b) and all three Mustang checks
without errors or warnings. Negative invoice probes require a Mustang rejection. Carrier probes must fail
on a listed clause. An exact rule also requires Mustang to reject the PDF and accept the XML.
Prints one line per file and exits with 1 if any file does not do what the manifest says.
"""
import pathlib
import sys
from typing import NamedTuple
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
        if (report is not None and report.get("jobEndStatus") == "normal"
                and report.get("profileName") == "PDF/A-3b validation profile"):
            status = {"true": "pass", "false": "fail"}.get(report.get("isCompliant"), "no verdict")
        rules = [] if report is None else [
            f"{rule.get('clause')}-{rule.get('testNumber')}"
            for rule in report.iter("rule")
            if rule.get("status") == "failed"
        ]
        if report is None:
            rules = ["no validation report (" + (job.findtext("taskResult/exceptionMessage") or "parse failure")[:80] + ")"]
        filename = pathlib.PurePosixPath(name).name
        if filename in results:
            results[filename] = ("duplicate", ["multiple veraPDF jobs for this file"])
        else:
            results[filename] = (status, rules)
    return results


class MustangResult(NamedTuple):
    overall: str
    pdf: str
    xml: str
    errors: list[str]
    warnings: list[str]


def mustang_report(path: pathlib.Path):
    text = path.read_text(encoding="utf-8", errors="replace")
    start = text.find("<validation")
    if start < 0:
        return None
    return ET.fromstring(text[start:text.rfind("</validation>") + len("</validation>")])


def mustang_result(path: pathlib.Path) -> MustangResult:
    if not path.exists():
        return MustangResult("missing", "-", "-", [], [])
    return summarize_mustang(mustang_report(path), path.with_suffix(".pdf").name)


def summarize_mustang(root, filename: str) -> MustangResult:
    if root is None:
        return MustangResult("no report", "-", "-", [], [])
    if root.get("filename") != filename:
        return MustangResult("wrong file", "-", "-", [], [])

    def status(parent: str = "") -> str:
        # Mustang 2.26.0 can report overall success even when the PDF component is invalid.
        summaries = root.findall(parent + "{*}summary")
        return summaries[0].get("status", "-") if len(summaries) == 1 else "-"

    def messages(kind: str) -> list[str]:
        return [" ".join((e.text or "").split())[:140] for e in root.iter() if local(e.tag) == kind]

    return MustangResult(status(), status("{*}pdf/"), status("{*}xml/"),
                         messages("error") + messages("exception"), messages("warning"))


def main() -> int:
    manifest = pathlib.Path(sys.argv[1])
    verapdf = verapdf_results(pathlib.Path(sys.argv[2]))
    mustang = pathlib.Path(sys.argv[3])

    entries = [(line.split("\t") + ["", ""])[:3] for line in manifest.read_text(encoding="utf-8").splitlines() if line.strip()]
    failures = 0
    print(f"  {'file':48s} {'expected':20s} {'veraPDF':8s} {'Mustang':8s} {'PDF':8s} {'XML':8s} result")
    print(f"  {'':48s} {'':20s} (negative carrier probes require the listed clause or exact rule)")
    for name, expected, clauses in entries:
        pdf_status, rules = verapdf.get(name, ("missing", ["not in the veraPDF report"]))
        result = mustang_result(mustang / (name.removesuffix(".pdf") + ".xml"))
        if pdf_status not in ("pass", "fail") or result.overall not in ("valid", "invalid"):
            ok = False
        elif expected == "valid":
            ok = (pdf_status == "pass" and result.overall == result.pdf == result.xml == "valid"
                  and not result.errors and not result.warnings)
        elif expected == "invalid" and "-" in clauses:
            ok = (pdf_status == "fail" and rules == [clauses]
                  and result.pdf == "invalid" and result.xml == "valid"
                  and not result.errors and not result.warnings)
        elif expected == "invalid" and clauses:
            wanted = [clause.strip() for clause in clauses.split(",") if clause.strip()]
            ok = pdf_status == "fail" and any(rule.startswith(clause + "-") for rule in rules for clause in wanted)
        elif expected == "invalid":
            ok = result.overall == "invalid"
        else:
            ok = False
        failures += not ok
        verdict = "ok" if ok else "FAILED"
        label = f"{expected} {clauses}".strip()
        print(f"  {name:48s} {label:20s} {pdf_status:8s} {result.overall:8s} {result.pdf:8s} {result.xml:8s} {verdict}")
        if not ok or expected == "invalid":
            for rule in rules[:6]:
                print(f"      veraPDF: {rule}")
            for message in result.errors[:4]:
                print(f"      Mustang error: {message}")
        for message in result.warnings[:4]:
            print(f"      Mustang warning: {message}")

    print(f"{len(entries) - failures} of {len(entries)} files as expected")
    if not entries:
        print("the manifest is empty")
        return 1
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
