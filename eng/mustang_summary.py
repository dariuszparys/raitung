"""Prints one line per Mustang report and exits with 1 if any report is not valid or has a warning."""
import pathlib
import sys
import xml.etree.ElementTree as ET


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def check(path: pathlib.Path) -> bool:
    text = path.read_text(encoding="utf-8", errors="replace")
    start = text.find("<validation")
    if start < 0:
        print(f"  {path.stem:28s} NO REPORT")
        return False
    root = ET.fromstring(text[start:text.rfind("</validation>") + len("</validation>")])
    summaries = [e for e in root.iter() if local(e.tag) == "summary"]
    status = summaries[-1].get("status") if summaries else "?"
    warnings = [e for e in root.iter() if local(e.tag) == "warning"]
    print(f"  {path.stem:28s} {str(status).upper()}{' WITH WARNINGS' if warnings else ''}")
    for message in (e for e in root.iter() if local(e.tag) in ("error", "warning", "notice")):
        print(f"      {local(message.tag)}: {' '.join((message.text or '').split())[:160]}")
    return status == "valid" and not warnings


def main() -> int:
    reports = sorted(pathlib.Path(sys.argv[1]).glob("*.xml"))
    if not reports:
        print("no reports")
        return 1
    results = [check(report) for report in reports]
    print(f"{sum(results)} of {len(results)} valid without warnings")
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
