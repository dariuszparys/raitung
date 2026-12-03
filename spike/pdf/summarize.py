"""Prints one line per checked PDF from the veraPDF and Mustang reports of the PDF spike."""
import pathlib
import re
import sys
import xml.etree.ElementTree as ET


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def verapdf(path: pathlib.Path) -> None:
    try:
        root = ET.parse(path).getroot()
    except ET.ParseError as error:
        print(f"  {path.name}: unreadable report ({error})")
        return
    for job in (e for e in root.iter() if local(e.tag) == "job"):
        name = next((e.text for e in job.iter() if local(e.tag) == "name"), "?")
        report = next((e for e in job.iter() if local(e.tag) == "validationReport"), None)
        if report is None:
            problem = next((e for e in job.iter() if local(e.tag) in ("taskException", "exceptionMessage")), None)
            detail = " ".join("".join(problem.itertext()).split())[:200] if problem is not None else "no report"
            print(f"  {pathlib.Path(name).name:18s} NO RESULT  {detail}")
            continue
        compliant = report.get("isCompliant") == "true"
        failed = []
        for rule in (e for e in report.iter() if local(e.tag) == "rule" and e.get("status") == "failed"):
            description = next((e.text for e in rule if local(e.tag) == "description"), "") or ""
            failed.append(f"{rule.get('clause')}-{rule.get('testNumber')} x{rule.get('failedChecks')}: {' '.join(description.split())[:110]}")
        print(f"  {pathlib.Path(name).name:18s} {'PASS' if compliant else 'FAIL'}")
        for line in failed:
            print(f"      {line}")


def mustang(path: pathlib.Path) -> None:
    text = path.read_text(encoding="utf-8", errors="replace")
    start = text.find("<validation")
    if start < 0:
        error = path.with_suffix(".err")
        detail = " ".join(error.read_text(errors="replace").split())[-300:] if error.exists() else ""
        print(f"  {path.stem:28s} NO RESULT  {detail}")
        return
    try:
        root = ET.fromstring(text[start:text.rfind("</validation>") + len("</validation>")])
    except ET.ParseError as error:
        print(f"  {path.stem:28s} unreadable report ({error})")
        return
    summaries = [e for e in root.iter() if local(e.tag) == "summary"]
    overall = summaries[-1].get("status") if summaries else "?"
    parts = []
    for section in ("pdf", "xml"):
        node = next((e for e in root if local(e.tag) == section), None)
        if node is not None:
            summary = next((e for e in node.iter() if local(e.tag) == "summary"), None)
            parts.append(f"{section}={summary.get('status') if summary is not None else '?'}")
    print(f"  {path.stem:28s} {str(overall).upper():8s} {' '.join(parts)}")
    seen = set()
    for message in (e for e in root.iter() if local(e.tag) in ("error", "warning")):
        line = f"{local(message.tag)} {message.get('type', '')}: {' '.join(''.join(message.itertext()).split())[:150]}"
        key = re.sub(r"\d+", "#", line)
        if key not in seen:
            seen.add(key)
            print(f"      {line}")


def main() -> None:
    reports = pathlib.Path(sys.argv[1])
    for report in sorted(reports.glob("verapdf-*.xml")):
        print(f"veraPDF 3b, {report.stem.removeprefix('verapdf-')}:")
        verapdf(report)
    print("Mustang:")
    for report in sorted(reports.glob("mustang-*.xml")):
        mustang(report)


if __name__ == "__main__":
    main()
