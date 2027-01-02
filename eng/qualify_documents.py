"""Verify the packed incoming reader using the same fixtures under the JIT and Native AOT."""
import argparse
from collections import Counter
from copy import deepcopy
from dataclasses import dataclass, replace
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zlib

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "eng"))
import hybrid_samples
from oracle import refresh
from qualify_renderer import (configure_feed, select_framework, verify_engine_archive, verify_package_hash,
                              verify_runtime)
from test_packages import EXPECTED_DEPENDENCIES, blattkern_range, expected_versions, tested_engine


def input_paths():
    """Compare the XML inventories and the published PDF hashes before starting a consumer."""
    paths = set()
    private_counts = {"cii-cen-examples": 15, "ubl-cen-examples": 19,
                      "peppol-examples": 10, "peppol-examples-3.1.0": 10}
    for corpus in refresh.CORPORA:
        documents = refresh.list_documents(corpus)
        if corpus.expected == refresh.COMMITTED_EXPECTED:
            expected = ROOT / corpus.expected / f"{corpus.name}.tsv"
            header = expected.read_text(encoding="utf-8").splitlines()[1]
            digest = refresh.corpus_digest(replace(corpus, documents=documents))
            if not documents or header.split()[-1] != digest:
                sys.exit(f"Changed or missing XML inputs for {corpus.name} (see {expected})")
        elif len(documents) != private_counts[corpus.name]:
            sys.exit(f"{corpus.name}: expected {private_counts[corpus.name]} examples, found {len(documents)}")
        paths.update(path.relative_to(ROOT).as_posix() for _, _, path in documents)
    required = {"cii-generated", "ubl-generated", "cii-xr-testsuite", "ubl-xr-testsuite"}
    missing = required - {Path(path).parent.name for path in paths}
    if missing:
        sys.exit(f"Missing required corpora: {sorted(missing)}")
    manifest = hybrid_samples.read_manifest()
    hybrid_samples.check_unique(relative for _, relative in manifest)
    for digest, relative in manifest:
        path = ROOT / ".tools/corpora/hybrid-samples" / Path(relative).name
        if not path.is_file() or hybrid_samples.sha256(path) != digest:
            sys.exit(f"Missing PDF or hash mismatch for {path}")
        paths.add(path.relative_to(ROOT).as_posix())
    return sorted(paths)


def dual_invoice(first, second, *, declare):
    """Two competing files, with optional XMP selecting the compressed, lower-priority one."""
    def stream(header, content):
        return b"<< %s /Length %d >>\nstream\n%s\nendstream" % (header, len(content), content)

    metadata = b" /Metadata 8 0 R" if declare else b""
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R /AF [4 0 R 6 0 R]" + metadata + b" >>",
        b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 841] /Resources << >> >>",
        b"<< /Type /Filespec /F (factur-x.xml) /EF << /F 5 0 R >> >>",
        stream(b"/Type /EmbeddedFile /Subtype /text#2Fxml", first),
        b"<< /Type /Filespec /F (ZUGFeRD-invoice.xml) /EF << /F 7 0 R >> >>",
        stream(b"/Type /EmbeddedFile /Filter /FlateDecode /Params << /Size 5 >>", zlib.compress(second)),
    ]
    if declare:
        objects.append(stream(b"/Type /Metadata /Subtype /XML", b"""
<rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"
         xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">
  <rdf:Description fx:DocumentFileName="ZUGFeRD-invoice.xml"/>
</rdf:RDF>"""))
    data = bytearray(b"%PDF-1.7\n")
    entries = [b"0000000000 65535 f \n"]
    for number, obj in enumerate(objects, 1):
        entries.append(b"%010d 00000 n \n" % len(data))
        data.extend(b"%d 0 obj\n%s\nendobj\n" % (number, obj))
    offset = len(data)
    data.extend(b"xref\n0 %d\n" % len(entries) + b"".join(entries))
    data.extend(b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (len(entries), offset))
    return data


def prepare_probes(folder):
    generated = ROOT / "tests/oracle/corpora/cii-generated"
    simple = (generated / "simple.xml").read_bytes()
    full = (generated / "full.xml").read_bytes()
    incomplete = ET.fromstring(full)
    header = incomplete.find("{*}ExchangedDocument")
    header.remove(header.find("{*}ID"))
    attachment = incomplete.find(".//{*}AttachmentBinaryObject")
    attachment.set("filename", "../delivery.pdf")
    agreement = incomplete.find(".//{*}ApplicableHeaderTradeAgreement")
    reference = agreement.find("{*}AdditionalReferencedDocument")
    duplicate = deepcopy(reference)
    duplicate.find("{*}IssuerAssignedID").text = "OTHER"
    duplicate.find("{*}AttachmentBinaryObject").text = "AQID"
    agreement.insert(list(agreement).index(reference), duplicate)
    missing_number = ET.tostring(incomplete, encoding="utf-8")
    duplicate.find("{*}AttachmentBinaryObject").text = "Zg="
    (folder / "bad-base64.xml").write_bytes(ET.tostring(incomplete, encoding="utf-8"))
    (folder / "missing-number.xml").write_bytes(missing_number)
    (folder / "selected.pdf").write_bytes(dual_invoice(simple, full, declare=True))
    (folder / "incomplete.pdf").write_bytes(dual_invoice(simple, missing_number, declare=True))
    (folder / "ambiguous.pdf").write_bytes(dual_invoice(simple, full, declare=False))
    shutil.copyfile(ROOT / "samples/Raitung.Samples.Aot/carrier.pdf", folder / "missing.pdf")


def verify_restore(project, packages, versions, accepted, *, renderer=False, engine=None):
    """Verify every target against the local archives even when the version already exists on NuGet."""
    assets = json.loads((project / "obj/project.assets.json").read_bytes())
    if engine is not None:
        verify_engine_archive(assets, engine)
    if not assets.get("targets"):
        sys.exit("The consumer restore contains no targets.")
    required = {name: version for name, version in versions.items() if renderer or name != "Raitung.Pdf.Rendering"}
    required["Blattkern"] = tested_engine(accepted)
    expected = {f"{name}/{version}" for name, version in required.items()}
    for target, libraries in assets["targets"].items():
        resolved = {key for key in libraries if key.startswith(("Raitung", "Blattkern/"))}
        if resolved != expected:
            sys.exit(f"{target}: missing or unexpected library {sorted(expected ^ resolved)}")
        for key in sorted(resolved):
            name, _ = key.split("/")
            if libraries[key]["type"] != "package":
                sys.exit(f"{target}: {key} must come from NuGet")
            if name == "Blattkern":
                continue
            dependencies = libraries[key].get("dependencies", {})
            if set(dependencies) != EXPECTED_DEPENDENCIES[name]:
                sys.exit(f"{target}: unexpected dependencies for {key}: {dependencies}")
            if "Blattkern" in dependencies and dependencies["Blattkern"] != accepted:
                sys.exit(f"{target}: wrong PDF engine range in {key}")
            archive = packages / (key.replace("/", ".") + ".nupkg")
            verify_package_hash(assets, target, key, archive)


@dataclass(frozen=True)
class Outcome:
    container: str
    syntax: str
    type_code: str
    status: str
    references: int
    files: int
    links: int


def run(command, fixtures):
    with tempfile.TemporaryDirectory(prefix="reader-output-") as directory:
        # Keep both a supplied relative filename and a sanitized basename inside this private area.
        inbox = Path(directory) / "inbox"
        inbox.mkdir()
        result = subprocess.run(command, check=True, cwd=inbox, stdout=subprocess.PIPE, encoding="utf-8")
        unexpected = [p for p in Path(directory).rglob("*") if p != inbox]
        if unexpected:
            sys.exit(f"The reader wrote files while opening inputs: {unexpected}")
    rows = {}
    for line in result.stdout.splitlines():
        fixture, *fields = line.split("\t")
        if fixture in rows or len(fields) != 7 or not all(n.isdigit() for n in fields[4:]):
            sys.exit(f"Unexpected or duplicate consumer result: {line}")
        rows[fixture] = Outcome(*fields[:4], *map(int, fields[4:]))
    missing = set(fixtures) ^ rows.keys()
    if missing:
        sys.exit(f"Missing or unexpected fixture results: {sorted(missing)}")
    if not {"381", "rejected"}.issubset({row.type_code for row in rows.values()}):
        sys.exit("The reader did not exercise both credit notes and model rejections.")
    return rows


def supporting_coverage(rows):
    for name in ("Cii", "UblInvoice", "UblCreditNote", "Pdf"):
        group = [r for r in rows.values() if ("Pdf" if r.container == "Pdf" else r.syntax) == name]
        references = sum(row.references for row in group)
        embedded = sum(row.files for row in group)
        links = sum(row.links for row in group)
        if not (references and embedded and links):
            sys.exit(f"{name}: no coverage for supporting documents, attachments or links")
        yield f"{name}: {len(group)} inputs, {references} BG-24 references, {embedded} attachments, {links} links"


def offline_command(native, manifest):
    if sys.platform == "darwin":
        return ["sandbox-exec", "-p", "(version 1) (allow default) (deny network*) (deny file-write*)",
                str(native / "DocumentConsumer"), str(ROOT), str(manifest)]
    if not sys.platform.startswith("linux"):
        sys.exit("The isolated run requires Linux with Docker or macOS.")
    command = ["docker", "run", "--rm", "--network", "none", "--read-only", "--workdir", "/probes",
               "--user", f"{os.getuid()}:{os.getgid()}", "--env", "HOME=/tmp",
               "--volume", f"{native}:/consumer:ro", "--volume", f"{manifest.parent}:/probes:ro"]
    for folder in ("tests/oracle/corpora", "tests/Raitung.Documents.Tests/Fixtures/factur-x-1.10", ".tools/corpora",
                   ".tools/rules"):
        command.extend(["--volume", f"{ROOT / folder}:/inputs/{folder}:ro"])
    return [*command, "mcr.microsoft.com/dotnet/runtime-deps:10.0-noble",
            "/consumer/DocumentConsumer", "/inputs", "/probes/fixtures.txt"]


def qualify(packages, isolated, engine=None, framework="net10.0"):
    fixtures = input_paths()
    versions = expected_versions(ET.parse(ROOT / "Directory.Build.props"))
    accepted = blattkern_range(ROOT)
    with tempfile.TemporaryDirectory(prefix="raitung-documents-") as directory:
        work = Path(directory)
        probes = work / "probes"
        probes.mkdir()
        prepare_probes(probes)
        manifest = probes / "fixtures.txt"
        manifest.write_text("\n".join(fixtures) + "\n", encoding="utf-8")
        project = work / "consumer"
        shutil.copytree(ROOT / "eng/document-consumer", project, ignore=shutil.ignore_patterns("bin", "obj"))
        select_framework(project, framework)
        configure_feed(project, packages, engine)
        env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"))
        common = ["-c", "Release", "--disable-build-servers", "-warnaserror",
                  f"-p:DocumentsVersion={versions['Raitung.Documents']}"]
        jit = work / "jit"
        subprocess.run(["dotnet", "build", *common, "-o", str(jit)], check=True, cwd=project, env=env)
        verify_restore(project, packages, versions, accepted, engine=engine)
        verify_runtime(jit, "DocumentConsumer", framework)
        baseline = run(["dotnet", str(jit / "DocumentConsumer.dll"), str(ROOT), str(manifest)], fixtures)
        native = work / "native"
        subprocess.run(["dotnet", "publish", *common, "-p:PublishAot=true", "-p:PublishTrimmed=true",
                        "-o", str(native)], check=True, cwd=project, env=env)
        verify_restore(project, packages, versions, accepted, engine=engine)
        suffix = ".exe" if os.name == "nt" else ""
        command = [str(native / f"DocumentConsumer{suffix}"), str(ROOT), str(manifest)]
        rows = run(offline_command(native, manifest) if isolated else command, fixtures)
        differences = [name for name in fixtures if baseline[name] != rows[name]]
        if differences:
            sys.exit(f"JIT and Native AOT disagree on {differences}")
        for folder, count in sorted(Counter(Path(f).parent.name for f in fixtures).items()):
            print(f"{folder}: {count} matched")
        rejected = [name for name, row in rows.items() if row.type_code == "rejected"]
        credits = sum(row.type_code == "381" for row in rows.values())
        print(f"{len(rows) - len(rejected)} models matched, including {credits} credit notes (381)")
        print(f"Matching model rejections: {rejected}")
        for summary in supporting_coverage(rows):
            print(summary)
        print(f"JIT and Native AOT verified {len(rows)} inputs on {framework}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("packages", type=Path)
    parser.add_argument("--blattkern", type=Path, help="restore and verify this exact local engine archive")
    parser.add_argument("--isolated", action="store_true", help="Deny networking and file writes to the native consumer.")
    parser.add_argument("--framework", choices=("net10.0", "net11.0"), default="net10.0",
                        help="target framework of the consumer; its SDK must be installed next to the .NET 10 SDK")
    options = parser.parse_args()
    qualify(options.packages.resolve(), options.isolated, options.blattkern, options.framework)
