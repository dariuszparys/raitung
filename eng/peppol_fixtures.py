#!/usr/bin/env python3
"""Fetch only the pinned whole UBL examples and scoped UBL unit tests from an OpenPeppol release."""

import hashlib
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

SELECTED = re.compile(r"(?:examples|unit-UBL-[^/]+)/[^/]+\.xml")


def digest(fixtures):
    """SHA-256 of sorted UTF-8 paths relative to rules/, each followed by NUL and the binary SHA-256 of its bytes."""
    aggregate = hashlib.sha256()
    for name in sorted(fixtures):
        aggregate.update(name.encode("utf-8") + b"\0" + hashlib.sha256(fixtures[name]).digest())
    return aggregate.hexdigest()


def cache_matches(directory, expected):
    if not (directory / "examples").is_dir():
        return False
    names = [p.relative_to(directory).as_posix() for p in directory.rglob("*") if p.is_file()]
    if any(not SELECTED.fullmatch(name) for name in names):
        return False
    return digest({name: (directory / name).read_bytes() for name in names}) == expected


def fetch(commit, expected, destination):
    if cache_matches(destination, expected):
        print(f"OpenPeppol fixtures: verified cached XML in {destination} (sha256 {expected})")
        return
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".fetch.", dir=destination.parent) as temp:
        work = Path(temp)
        archive = work / "archive.zip"
        url = f"https://codeload.github.com/OpenPEPPOL/peppol-bis-invoice-3/zip/{commit}"
        print(f"OpenPeppol fixtures: downloading {url}", flush=True)
        subprocess.run(["curl", "-fsSL", "--retry", "3", "-o", str(archive), url], check=True)
        prefix = f"peppol-bis-invoice-3-{commit}/rules/"
        fixtures = {}
        with zipfile.ZipFile(archive) as source:
            for entry in source.infolist():
                if not entry.filename.startswith(prefix):
                    continue
                name = entry.filename[len(prefix):]
                if SELECTED.fullmatch(name):
                    if name in fixtures:
                        sys.exit(f"OpenPeppol fixtures: duplicate archive member {name}")
                    fixtures[name] = source.read(entry)
        actual = digest(fixtures)
        if actual != expected:
            sys.exit(f"OpenPeppol fixtures: SHA-256 mismatch: expected {expected}, got {actual}")
        unpacked = work / "out"
        for name, contents in fixtures.items():
            path = unpacked / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(contents)
        if destination.exists():
            destination.rename(work / "old")
        unpacked.rename(destination)
        print(f"OpenPeppol fixtures: verified {len(fixtures)} XML files in {destination} (sha256 {actual})")


if __name__ == "__main__":
    fetch(sys.argv[1], sys.argv[2], Path(sys.argv[3]))
