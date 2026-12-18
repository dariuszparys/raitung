#!/usr/bin/env python3
"""Imports Factur-X 1.10 example invoices from a package the user downloaded.

  factur_x_examples.py import <corpus> <package> [<destination>]   copies every file listed in the corpus's manifest
                                                                   flat into <destination>, each checked against its
                                                                   SHA-256
  factur_x_examples.py manifest <corpus> <package>                 rewrites the manifest from the package

<corpus> is one of:

  ferd   the examples of the ZUGFeRD 2.6 / Factur-X 1.10 package from FeRD (ZUGFeRD_2.6.0_DE.zip or
         ZUGFeRD_2.6.0_EN.zip); manifest eng/factur-x-1.10-examples.sha256, default destination
         .tools/corpora/factur-x-1.10-examples
  fnfe   the French examples from FNFE-MPE ("5. FACTUR-X 1.10 - FR Examples all Profiles"); manifest
         eng/factur-x-1.10-fr-examples.sha256, default destination .tools/corpora/factur-x-1.10-fr-examples

<package> is the downloaded zip file or the folder it was unpacked to. The publishers offer the packages behind a
form or on a page without a stable file address, so no script can fetch them, and the examples must not be
committed. A manifest pins the files, not the archive. Only the invoice XML and the hybrid PDFs are taken, not the
supporting documents in the attachments folders. The default destinations are git-ignored. Standard library only.
"""

import contextlib
import functools
import hashlib
import shutil
import sys
import tempfile
import unicodedata
import zipfile
from pathlib import Path, PurePosixPath
from typing import NamedTuple

HERE = Path(__file__).resolve().parent
CORPORA_DIRECTORY = HERE.parent / ".tools" / "corpora"


class Corpus(NamedTuple):
    manifest: Path
    destination: Path
    folders: tuple  # the examples are below a folder with one of these names; empty: anywhere in the package
    header: str


CORPORA = {
    "ferd": Corpus(
        HERE / "factur-x-1.10-examples.sha256",
        CORPORA_DIRECTORY / "factur-x-1.10-examples",
        ("Examples", "Beispiele"),
        "# SHA-256 and file name of every example invoice (XML and hybrid PDF) in the example folder of the ZUGFeRD 2.6 /\n"
        "# Factur-X 1.10 package. Both editions hold the same examples:\n"
        "#   ZUGFeRD_2.6.0_DE.zip  9d0ef87845a3cf5b710bfb0cbb10406e7412d417e95c05bad3d15cbaf3b8fd9e\n"
        "#   ZUGFeRD_2.6.0_EN.zip  035d540086ba7cfbbda582e9c53c9e68bf7fcb92fa964f3a3ab61dd12890e77a\n"
        "# Written by eng/factur_x_examples.py manifest, checked by eng/factur_x_examples.py import. The examples carry\n"
        "# FeRD's usage terms and are not part of this repository.\n",
    ),
    "fnfe": Corpus(
        HERE / "factur-x-1.10-fr-examples.sha256",
        CORPORA_DIRECTORY / "factur-x-1.10-fr-examples",
        (),
        "# SHA-256 and file name of every example invoice (XML and hybrid PDF) in the French Factur-X 1.10 example\n"
        "# package of FNFE-MPE, \"5. FACTUR-X 1.10 - FR Examples all Profiles\", recorded on 2026-12-18.\n"
        "# Written by eng/factur_x_examples.py manifest, checked by eng/factur_x_examples.py import. The examples carry\n"
        "# FNFE-MPE's usage terms and are not part of this repository.\n",
    ),
}


def sha256(data):
    return hashlib.sha256(data).hexdigest()


@contextlib.contextmanager
def package_files(package):
    """The files of a zip file or an unpacked folder as (path parts, function that reads the bytes)."""
    if package.is_dir():
        yield [(path.relative_to(package).parts, path.read_bytes) for path in sorted(package.rglob("*")) if path.is_file()]
    else:
        with zipfile.ZipFile(package) as archive:
            yield [
                (PurePosixPath(entry.filename).parts, functools.partial(archive.read, entry))
                for entry in archive.infolist()
                if not entry.is_dir()
            ]


def examples(files, folders):
    """The invoice XML and hybrid PDF files among the package's files, by file name, each with its read function."""
    found = {}
    for parts, read in files:
        if "attachments" in parts or "__MACOSX" in parts or (folders and not any(part in folders for part in parts[:-1])):
            continue
        # NFC, so the same package gives the same name on every file system.
        name = unicodedata.normalize("NFC", parts[-1])
        if name.startswith(".") or Path(name).suffix.lower() not in (".xml", ".pdf"):
            continue
        if name.lower() in {other.lower() for other in found}:
            sys.exit(f"duplicate example file name {name}")
        found[name] = read
    return found


def read_manifest(manifest):
    entries = []
    for number, line in enumerate(manifest.read_text(encoding="utf-8").splitlines(), start=1):
        if not line or line.startswith("#"):
            continue
        digest, separator, name = line.partition("  ")
        if not separator or len(digest) != 64 or not name or name != Path(name).name:
            sys.exit(f"{manifest}:{number}: expected '<sha256>  <file name>'")
        entries.append((digest, name))
    if not entries:
        sys.exit(f"{manifest} lists no files")
    return entries


def import_examples(package, destination, manifest, folders):
    entries = read_manifest(manifest)
    destination.parent.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix=".import.", dir=destination.parent))
    try:
        with package_files(package) as files:
            found = examples(files, folders)
            for expected, name in entries:
                if name not in found:
                    sys.exit(f"missing in the package: {name}")
                data = found[name]()
                actual = sha256(data)
                if actual != expected:
                    sys.exit(f"SHA-256 mismatch for {name}: expected {expected}, got {actual}")
                (work / name).write_bytes(data)
        (work / ".sha256").write_text(sha256(manifest.read_bytes()) + "\n", encoding="utf-8")
        if destination.exists():
            shutil.rmtree(destination)
        work.rename(destination)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"Verified and imported {len(entries)} example files into {destination}")


def write_manifest(package, manifest, folders, header):
    with package_files(package) as files:
        found = examples(files, folders)
        if not found:
            sys.exit("no example invoices found in the package")
        lines = [f"{sha256(found[name]())}  {name}\n" for name in sorted(found)]
    with open(manifest, "w", encoding="utf-8", newline="\n") as stream:
        stream.write(header)
        stream.writelines(lines)
    print(f"Wrote {len(lines)} entries to {manifest}")


def main(argv):
    corpus = CORPORA.get(argv[2]) if len(argv) > 3 else None
    if corpus and len(argv) in (4, 5) and argv[1] == "import":
        import_examples(Path(argv[3]), Path(argv[4]) if len(argv) == 5 else corpus.destination, corpus.manifest, corpus.folders)
    elif corpus and len(argv) == 4 and argv[1] == "manifest":
        write_manifest(Path(argv[3]), corpus.manifest, corpus.folders, corpus.header)
    else:
        sys.exit(
            "usage: factur_x_examples.py import <corpus> <package> [<destination>] | manifest <corpus> <package>\n"
            f"<corpus> is one of: {', '.join(CORPORA)}"
        )


if __name__ == "__main__":
    main(sys.argv)
