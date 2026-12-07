#!/usr/bin/env python3
"""Selects and verifies the hybrid PDF samples of ZUGFeRD/corpus for eng/fetch-test-inputs.sh.

  hybrid_samples.py extract <corpus folder> <destination>   copies every PDF listed in eng/hybrid-samples.sha256
                                                            flat into <destination>, each checked against its SHA-256
  hybrid_samples.py manifest <corpus folder>                rewrites eng/hybrid-samples.sha256 from the PDFs below
                                                            XML-Rechnung/FX/ and ZUGFeRDv2/correct/

The manifest pins the files, not the archive: GitHub keeps the file contents of a commit archive, but not its bytes.
To move the pin, set hybrid_samples_commit in eng/fetch-test-inputs.sh, unpack that commit's archive, run
"manifest" on its folder, fetch again and update the expectations (just update-hybrid-samples). Standard library only.
"""

import hashlib
import shutil
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
MANIFEST = HERE / "hybrid-samples.sha256"
SELECTED = ("XML-Rechnung/FX", "ZUGFeRDv2/correct")
HEADER = (
    "# SHA-256 and path of every hybrid PDF sample taken from ZUGFeRD/corpus at the commit pinned in\n"
    "# eng/fetch-test-inputs.sh; written by eng/hybrid_samples.py manifest, checked by eng/hybrid_samples.py extract.\n"
)


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def check_unique(relatives):
    """The files are copied flat, so their names must differ, also on case-insensitive file systems (macOS, Windows)."""
    seen = {}
    for relative in relatives:
        name = Path(relative).name
        if name.lower() in seen:
            sys.exit(f"duplicate file name {name}: {seen[name.lower()]} and {relative}")
        seen[name.lower()] = relative


def read_manifest():
    entries = []
    for number, line in enumerate(MANIFEST.read_text(encoding="utf-8").splitlines(), start=1):
        if not line or line.startswith("#"):
            continue
        digest, separator, relative = line.partition("  ")
        if not separator or len(digest) != 64 or not relative:
            sys.exit(f"{MANIFEST}:{number}: expected '<sha256>  <path>'")
        entries.append((digest, relative))
    if not entries:
        sys.exit(f"{MANIFEST} lists no files")
    return entries


def extract(corpus, destination):
    entries = read_manifest()
    check_unique(relative for _, relative in entries)
    for expected, relative in entries:
        source = corpus / relative
        if not source.is_file():
            sys.exit(f"missing in the archive: {relative}")
        actual = sha256(source)
        if actual != expected:
            sys.exit(f"SHA-256 mismatch for {relative}: expected {expected}, got {actual}")
        shutil.copyfile(source, destination / source.name)
    print(f"Verified and extracted {len(entries)} PDFs into {destination}")


def manifest(corpus):
    missing = [name for name in SELECTED if not (corpus / name).is_dir()]
    if missing:
        sys.exit("missing expected directories: " + ", ".join(missing))
    relatives = sorted(
        path.relative_to(corpus).as_posix()
        for name in SELECTED
        for path in (corpus / name).rglob("*")
        if path.is_file() and path.suffix.lower() == ".pdf"
    )
    if not relatives:
        sys.exit("no PDF files found in the selected directories")
    check_unique(relatives)
    lines = [f"{sha256(corpus / relative)}  {relative}\n" for relative in relatives]
    with open(MANIFEST, "w", encoding="utf-8", newline="\n") as stream:
        stream.write(HEADER)
        stream.writelines(lines)
    print(f"Wrote {len(lines)} entries to {MANIFEST}")


def main(argv):
    if len(argv) == 4 and argv[1] == "extract":
        extract(Path(argv[2]), Path(argv[3]))
    elif len(argv) == 3 and argv[1] == "manifest":
        manifest(Path(argv[2]))
    else:
        sys.exit("usage: hybrid_samples.py extract <corpus folder> <destination> | manifest <corpus folder>")


if __name__ == "__main__":
    main(sys.argv)
