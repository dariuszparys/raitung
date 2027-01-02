"""Qualify packed Factur-X 1.09.2 and 1.10 hybrid invoices offline under the JIT and Native AOT."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "eng"))
from conformance_summary import mustang_report, summarize_mustang, verapdf_results
from hybrid_pages import PRICING, RENDERED, check_page, supplied_text
from qualify_documents import dual_invoice, verify_restore
from qualify_renderer import configure_feed
from test_packages import blattkern_range, expected_versions


PROFILES = ("minimum", "basic-wl", "basic", "en16931", "extended")
SUPPLIED = (*PROFILES, *PRICING, "duplicate")
CURRENT = (*SUPPLIED, *RENDERED)
PREVIOUS = (*(name + "-1092" for name in PROFILES), *RENDERED)
DOCUMENTS = sorted(set(CURRENT) | set(PREVIOUS))


def prepare(inputs):
    inputs.mkdir()
    fixtures = ROOT / "tests/Raitung.Documents.Tests/Fixtures/factur-x-1.10"
    corpora = ROOT / "tests/oracle/corpora"
    sources = {name: fixtures / (name + "-without-delivery.xml") for name in PROFILES}
    sources.update({name + "-1092": fixtures / (name + "-with-delivery.xml") for name in PROFILES})
    sources.update({name: corpora / "cii-facturx-1.10-pricing" / (name + ".xml") for name in PRICING})
    sources["duplicate"] = corpora / "cii-facturx-1.10/extended-two-applied-net-prices.xml"
    for name, source in sources.items():
        shutil.copyfile(source, inputs / (name + ".xml"))
        (inputs / (name + ".txt")).write_text(supplied_text(name, source), encoding="utf-8")
    for name, declare in (("declared", True), ("ambiguous", False)):
        (inputs / (name + ".pdf")).write_bytes(dual_invoice(
            sources["duplicate"].read_bytes(), sources["price-adjustments"].read_bytes(), declare=declare))
    shutil.copy(ROOT / "src/Raitung.Pdf.Rendering/Resources/Lato-Regular.ttf", inputs)
    shutil.copy(ROOT / "src/Raitung.Pdf/Resources/sRGB-v2-micro.icc", inputs)


def offline(binary, inputs, output, native):
    output.mkdir()
    if sys.platform == "darwin":
        command = [binary / "HybridConsumer"] if native else ["dotnet", binary / "HybridConsumer.dll"]
        subprocess.run(["sandbox-exec", "-p", "(version 1) (allow default) (deny network*)",
                        *command, inputs, output], check=True, env=dict(os.environ, DOTNET_EnableDiagnostics="0"))
        return
    if not sys.platform.startswith("linux"):
        sys.exit("The offline processes require Linux with Docker or macOS.")
    image = "runtime-deps" if native else "runtime"
    command = ["/consumer/HybridConsumer"] if native else ["dotnet", "/consumer/HybridConsumer.dll"]
    subprocess.run([
        "docker", "run", "--rm", "--network", "none", "--read-only", "--tmpfs", "/tmp",
        "--user", f"{os.getuid()}:{os.getgid()}", "--env", "HOME=/tmp", "--env", "DOTNET_EnableDiagnostics=0",
        "--volume", f"{binary}:/consumer:ro", "--volume", f"{inputs}:/inputs:ro", "--volume", f"{output}:/result",
        f"mcr.microsoft.com/dotnet/{image}:10.0-noble", *command, "/inputs", "/result",
    ], check=True)


def consume(packages, work, inputs, engine=None):
    project = work / "consumer"
    shutil.copytree(ROOT / "eng/hybrid-consumer", project, ignore=shutil.ignore_patterns("bin", "obj"))
    shutil.copy(ROOT / "global.json", project)
    shutil.copy(ROOT / "tests/Raitung.Pdf.Rendering.Tests/RendererFixtures.cs", project)
    versions = expected_versions(ET.parse(ROOT / "Directory.Build.props"))
    accepted = blattkern_range(ROOT)
    configure_feed(project, packages, engine)
    env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"))
    for mode in ("jit", "native"):
        binary = work / mode
        command = ["publish", "-p:PublishAot=true", "-p:PublishTrimmed=true"] if mode == "native" else ["build"]
        subprocess.run(["dotnet", *command, "-c", "Release", "--disable-build-servers", "-warnaserror",
                        "-p:PdfVersion=" + versions["Raitung.Pdf"], "-o", binary], cwd=project, check=True, env=env)
        verify_restore(project, packages, versions, accepted, renderer=True, engine=engine)
        offline(binary, inputs, work / (mode + "-files"), mode == "native")
    return work / "jit-files", work / "native-files"


def compare_outputs(jit, native):
    expected = {name + suffix for name in DOCUMENTS for suffix in (".xml", ".pdf")}
    expected.update(name + ".carrier.pdf" for name in DOCUMENTS if name not in RENDERED)
    for folder in (jit, native):
        found = {path.name for path in folder.iterdir()}
        if expected != found:
            raise ValueError(f"{folder}: missing or extra files {sorted(expected ^ found)}")
    hashes = []
    for name in sorted(expected):
        content = (jit / name).read_bytes()
        if not content or content != (native / name).read_bytes():
            raise ValueError(f"{name}: empty or different JIT and Native AOT output")
        hashes.append(f"{hashlib.sha256(content).hexdigest()}  {name}\n")
    return "".join(hashes)


# §7.6.3.3 allows residual VAT of 1.60. Mustang's separate type 10 calculation uses
# 19% of the rounded net (1.59). Pin this diagnostic for the standalone XML and PDF.
ROUNDING = ("Arithmetical issue:Payable total in XML is 9.99, but calculated total is 9.98 "
            "with tax basis 8.39 and with positions 8.39 = 8.39")


def check_mustang(path, source, version, profile):
    root = mustang_report(path)
    if root is None:
        raise ValueError(f"{path}: missing Mustang report")
    result = summarize_mustang(root, source.name)
    duplicate = source.stem == "duplicate"
    # xml/info/version is just "2" across both releases. Check the actual CLI and BT-24.
    info, = root.findall("{*}xml/{*}info")
    validator, = info.findall("{*}validator")
    declared, = info.findall("{*}profile")
    if validator.get("version") != version or declared.text != profile:
        raise ValueError(f"{path}: expected Mustang {version} and profile {profile}")
    fired, = info.findall("{*}rules/{*}fired")
    failed, = info.findall("{*}rules/{*}failed")
    if int(fired.text) < 1 or failed.text != ("1" if duplicate else "0"):
        raise ValueError(f"{path}: unexpected rule counts {fired.text}, {failed.text}")
    warnings = [(w.get("type"), w.text) for w in root.findall("{*}xml/{*}messages/{*}warning")]
    expected = [("10", ROUNDING)] if source.stem == "price-rounding" and version == "2.27.0" else []
    if duplicate:
        errors = root.findall("{*}xml/{*}messages/{*}error")
        ok = (result.overall == result.xml == "invalid" and len(result.errors) == 1
              and len(errors) == 1 and errors[0].get("type") == "4" and result.errors[0].startswith("[BR-FXEXT-14]"))
    else:
        ok = result.overall == result.xml == "valid" and not result.errors
    if (not ok or result.pdf != ("valid" if source.suffix == ".pdf" else "-")
            or warnings != expected or len(result.warnings) != len(expected)):
        raise ValueError(f"{path}: unexpected Mustang {version} result: {result}")
    for kind, warning in warnings:
        print(f"{source.name}: Mustang warning {kind}: {warning}")


def check_references(files, reports):
    subprocess.run(["sh", ROOT / "eng/oracle/fetch-oracles.sh", "--mustang-only"], check=True)
    docker = ["docker", "run", "--rm", "--network", "none", "-v", f"{files}:/data:ro"]
    names = [name + ".pdf" for name in DOCUMENTS]
    report = reports / "verapdf.xml"
    with report.open("wb") as stream:
        subprocess.run([*docker, "verapdf/cli:latest", "--flavour", "3b", "--format", "xml",
                        *("/data/" + name for name in names)], stdout=stream, check=True)
    results = verapdf_results(report)
    if results != {name: ("pass", []) for name in names}:
        raise ValueError(f"Expected PDF/A-3b for all {len(names)} hybrids, got {results}")
    print(f"veraPDF: {len(names)} PDF/A-3b files, including the negative XML control")
    tools = ROOT / ".tools/oracle/mustang"
    for version, cases in (("2.26.0", PREVIOUS), ("2.27.0", CURRENT)):
        folder = reports / version
        folder.mkdir(exist_ok=True)
        sources = [files / (name + ".pdf") for name in cases]
        if version == "2.27.0":
            sources.append(files / "price-rounding.xml")
        for source in sources:
            path = folder / (source.name + ".xml")
            root = ET.parse(source.with_suffix(".xml"))
            profile = root.findtext(".//{*}GuidelineSpecifiedDocumentContextParameter/{*}ID")
            if not profile:
                raise ValueError(f"{source.name}: missing BT-24")
            with path.open("wb") as stream, path.with_suffix(".err").open("wb") as errors:
                process = subprocess.run([
                    *docker, "-v", f"{tools}:/tools:ro", "eclipse-temurin:21-jre",
                    "java", "-jar", f"/tools/Mustang-CLI-{version}.jar", "--no-notices",
                    "--action", "validate", "--source", "/data/" + source.name,
                ], stdout=stream, stderr=errors, stdin=subprocess.DEVNULL)
            # The pinned 2.27 CLI returns -1 (255) for rejected XML.
            if process.returncode != (255 if source.stem == "duplicate" else 0):
                raise ValueError(f"{path}: Mustang exited {process.returncode}, see {path.with_suffix('.err')}")
            check_mustang(path, source, version, profile)
            verdict = "BR-FXEXT-14" if source.stem == "duplicate" else "valid"
            print(f"Mustang {version} {source.name}: {verdict}", flush=True)


def detach_invoice(pdf, target):
    # Poppler 24.02 can list a Unicode filename yet rejects -savefile for that name.
    # Match the complete inventory, then use Poppler's one-based attachment number.
    listing = subprocess.check_output(["pdfdetach", "-list", "-enc", "UTF-8", pdf], encoding="utf-8").splitlines()
    expected = ["factur-x.xml"]
    if pdf.stem in ("en16931", "en16931-1092"):
        expected.append("activity.xml")
    names = [entry.partition(": ")[2] for entry in listing[1:]]
    if (sorted(names) != sorted(expected)
            or listing[1:] != [f"{i}: {name}" for i, name in enumerate(names, 1)]):
        raise ValueError(f"{pdf}: unexpected attachments {listing}")
    number = names.index("factur-x.xml") + 1
    subprocess.run(["pdfdetach", "-save", str(number), "-o", target, pdf], check=True)


def qualify(packages, engine=None):
    reports = ROOT / "eng/out/hybrids"
    reports.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="raitung-hybrids-") as directory:
        work = Path(directory)
        inputs = work / "inputs"
        prepare(inputs)
        jit, native = consume(packages, work, inputs, engine)
        (reports / "SHA256SUMS").write_text(compare_outputs(jit, native), encoding="ascii")
        for name in DOCUMENTS:
            pdf = jit / (name + ".pdf")
            xml = jit / (name + ".xml")
            detached = work / (name + ".xml")
            detach_invoice(pdf, detached)
            if detached.read_bytes() != xml.read_bytes():
                raise ValueError(f"{name}: Poppler recovered different XML")
            if name in SUPPLIED and xml.read_bytes() != (inputs / xml.name).read_bytes():
                raise ValueError(f"{name}: different input XML")
            check_page(pdf, detached, reports)
        print(f"{len(DOCUMENTS)} hybrids: identical JIT and Native AOT, verified XML, text and pixels", flush=True)
        check_references(jit, reports)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("packages", type=Path, help="directory containing the local Raitung NuGet packages")
    parser.add_argument("--blattkern", type=Path, help="restore and verify this exact local engine archive")
    args = parser.parse_args()
    qualify(args.packages.resolve(), args.blattkern)
