"""Compare Raitung HEAD on the published Blattkern and a local package from a specific Blattkern commit."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "eng"))
from qualify_renderer import verify_engine_archive
from test_packages import blattkern_range, tested_engine


def isolate_environment():
    # A Git hook can export an absolute GIT_INDEX_FILE or GIT_COMMON_DIR into every child checkout.
    local = subprocess.check_output(["git", "rev-parse", "--local-env-vars"], cwd=ROOT, text=True).splitlines()
    # MSBuild properties are case-insensitive. Keep all output inside the disposable checkouts.
    outputs = {"BASEINTERMEDIATEOUTPUTPATH", "INTERMEDIATEOUTPUTPATH", "MSBUILDPROJECTEXTENSIONSPATH",
               "PROJECTASSETSFILE", "BASEOUTPUTPATH", "OUTPUTPATH", "OUTDIR", "ARTIFACTSPATH",
               "PACKAGEOUTPUTPATH", "PUBLISHDIR", "PUBLISHURL", "TESTRESULTSDIRECTORY"}
    for key in list(os.environ):
        name = key.upper()
        if name in local or name in outputs or name.startswith(("RAITUNG_", "NUGET_", "RESTORE", "JUST_")):
            del os.environ[key]
    os.environ["GIT_NO_REPLACE_OBJECTS"] = "1"


def run(root, *command):
    print(f"[{root.name}]", *command, flush=True)
    subprocess.run(command, cwd=root, check=True)


def head(root):
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()


def checkout(source, sha, dest):
    # Local object copies also work for detached or unpublished commits. No edits to either source checkout.
    run(dest.parent, "git", "clone", "--no-checkout", "--no-hardlinks", source, dest)
    run(dest, "git", "checkout", "--detach", sha)
    if head(dest) != sha:
        sys.exit(f"Wrong checkout for {sha}")
    os.environ["NUGET_PACKAGES"] = str(dest.parent / (dest.name + "-cache"))


def configure_sources(root, feed=None):
    config = ET.Element("configuration")
    ET.SubElement(ET.SubElement(config, "fallbackPackageFolders"), "clear")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    mapping = ET.SubElement(config, "packageSourceMapping")
    ET.SubElement(mapping, "clear")
    feeds = [("nuget.org", "https://api.nuget.org/v3/index.json", "*")]
    if feed:
        feeds.append(("engine", str(feed), "Blattkern"))
    for name, location, pattern in feeds:
        ET.SubElement(sources, "add", key=name, value=location)
        # Blattkern's compatibility check uses --source to restrict its own restore to the signed baseline.
        if feed:
            ET.SubElement(ET.SubElement(mapping, "packageSource", key=name), "package", pattern=pattern)
    ET.ElementTree(config).write(root / "NuGet.Config", encoding="utf-8")


def engine_version(archive, sha):
    with ZipFile(archive) as package:
        metadata = ET.fromstring(package.read("Blattkern.nuspec")).find("{*}metadata")
    repo = metadata.find("{*}repository")
    if (metadata.findtext("{*}id") != "Blattkern" or repo is None or repo.get("commit") != sha
            or repo.get("url", "").removesuffix(".git") != "https://github.com/dariuszparys/blattkern"):
        sys.exit(f"Unexpected package identity or repository commit in {archive}")
    return metadata.findtext("{*}version")


def pack_engine(source, sha, work):
    root, feed = work / "blattkern", work / "feed"
    checkout(source, sha, root)
    configure_sources(root)
    run(root, "dotnet", "build", "Blattkern.slnx", "-c", "Release")
    for project, fixtures in (("ReaderChecks", "fixtures"), ("WriterChecks", "fixtures"),
                              ("CorpusChecks", "fixtures/corpus")):
        run(root, "dotnet", "run", "--project", "tests/" + project, "-c", "Release", "--no-build", "--", fixtures)
    run(root, "dotnet", "pack", "src/Blattkern", "-c", "Release", "--no-build", "-o", feed)
    archive, = feed.glob("*.nupkg")
    version = engine_version(archive, sha)
    print(f"Blattkern {version} {sha} SHA-256 {hashlib.sha256(archive.read_bytes()).hexdigest()}", flush=True)
    run(root, sys.executable, "tests/compatibility.py", feed, work / "compatibility")
    return archive, version


def select_engine(root, version):
    props = root / "Directory.Packages.props"
    packages = ET.parse(props)
    pin, = packages.findall(".//PackageVersion[@Include='Blattkern']")
    pin.set("Version", f"[{version}]")
    packages.write(props, encoding="utf-8")
    if "-" in version:
        # Keep the existing NuGet rule against stable packages with prerelease dependencies.
        path = root / "Directory.Build.props"
        build = ET.parse(path)
        build.find(".//PdfVersionSuffix").text = "integration"
        build.write(path, encoding="utf-8")


def verify_source(root, engine, *projects):
    for project in projects:
        assets = json.loads((root / project / "obj/project.assets.json").read_bytes())
        print(project, flush=True)
        verify_engine_archive(assets, engine)


def save_reports(work, destination):
    """Keep validator diagnostics and hashes without retaining clones, inputs, feeds or overrides."""
    work = work.resolve()
    for folder in ("candidate/eng/out/hybrids", "candidate/eng/out/pdf/reports", "rendered", "reference"):
        for path in (work / folder).rglob("*"):
            if path.name != "SHA256SUMS" and path.suffix not in (".xml", ".err"):
                continue
            if path.is_file() and not path.is_symlink() and path.resolve().is_relative_to(work):
                target = destination / path.relative_to(work)
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(path, target)


def compare(work, source, sha, quick):
    revision = head(ROOT)
    print(f"Raitung {revision}, Blattkern {sha}", flush=True)
    print(f"Integration script SHA-256 {hashlib.sha256(Path(__file__).read_bytes()).hexdigest()}", flush=True)
    engine, version = pack_engine(source, sha, work)
    baseline, candidate = work / "baseline", work / "candidate"
    checkout(ROOT, revision, baseline)
    configure_sources(baseline)
    print(f"Published {tested_engine(blattkern_range(baseline))} vs local {version}", flush=True)
    run(baseline, "just", "pack")
    renderer = [sys.executable, "-I", "-B", "eng/qualify_renderer.py", "artifacts/packages"]
    run(baseline, *renderer, work / "reference")

    checkout(ROOT, revision, candidate)
    # Allow testing changes to the qualification harness before committing them. Product sources stay at HEAD.
    for script in ("test_packages.py", "qualify_renderer.py", "qualify_documents.py", "qualify_hybrids.py",
                   "renderer-browser/RendererConsumer.csproj", "renderer-browser/BrowserFiles.cs",
                   "renderer-browser/wwwroot/main.mjs", "renderer-browser/wwwroot/package.json"):
        current = ROOT / "eng" / script
        dest = candidate / "eng" / script
        if current.read_bytes() != dest.read_bytes():
            print(f"Using working copy of {script}, SHA-256 {hashlib.sha256(current.read_bytes()).hexdigest()}", flush=True)
            shutil.copyfile(current, dest)
    configure_sources(candidate, engine.parent)
    select_engine(candidate, version)
    run(candidate, "just", "fetch-test-inputs")
    run(candidate, "dotnet", "build", "Raitung.slnx", "-c", "Release")
    verify_source(candidate, engine, "src/Raitung.Pdf", "src/Raitung.Pdf.Rendering",
                  "tests/Raitung.Pdf.Tests", "tests/Raitung.Documents.Tests", "tests/Raitung.Pdf.Rendering.Tests",
                  "tests/Raitung.Validation.Pdf.Tests")
    # A changed diagnostic must fail the comparison, but we can still collect independent PDF/A evidence.
    failed_tests = False
    try:
        run(candidate, "dotnet", "test", "--solution", "Raitung.slnx", "-c", "Release", "--no-build")
    except subprocess.CalledProcessError:
        failed_tests = True
        print("Candidate tests failed. Continuing independent package checks.", flush=True)
    run(candidate, "just", "pack")
    rendered = work / "rendered"
    run(candidate, *renderer, rendered, "--compare-with", work / "reference", "--blattkern", engine,
        *([] if quick else ["--aot"]))
    if quick:
        print("JIT comparison only. Native AOT, WebAssembly, packed documents, hybrids and conformance skipped.")
        if failed_tests:
            sys.exit("Local package comparison failed the candidate test suite.")
        return
    run(candidate, "just", "publish-sample")
    verify_source(candidate, engine, "samples/Raitung.Samples.Aot")
    for script, flags in (("qualify_documents", ["--isolated"]), ("qualify_hybrids", [])):
        run(candidate, sys.executable, "-I", "-B", f"eng/{script}.py", "artifacts/packages",
            "--blattkern", engine, *flags)
    # qualify_hybrids verified the JARs with fetch-oracles.sh --mustang-only.
    (candidate / "eng/.tools").mkdir(exist_ok=True)
    shutil.copyfile(candidate / ".tools/oracle/mustang/Mustang-CLI-2.26.0.jar",
                    candidate / "eng/.tools/Mustang-CLI-2.26.0.jar")
    run(candidate, "bash", "eng/conformance-gate.sh", rendered)
    # Last, so that a failure in WebAssembly leaves the results above.
    run(candidate, *renderer, work / "rendered-browser", "--blattkern", engine, "--browser")
    if failed_tests:
        sys.exit("Local package comparison failed the candidate test suite.")
    print("Local package comparison passed. The published dependency is unchanged.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("blattkern", type=Path, help="trusted local Blattkern repository")
    parser.add_argument("commit", help="full Blattkern commit SHA available in that checkout")
    parser.add_argument("--quick", action="store_true", help="stop after the packed JIT renderer comparison")
    args = parser.parse_args()
    if not re.fullmatch("[0-9a-f]{40}", args.commit):
        parser.error("Pass a full lowercase commit SHA, not a branch or tag.")
    if not args.quick and not shutil.which("node"):
        sys.exit("Install Node.js for the WebAssembly check, or use --quick.")
    isolate_environment()
    with tempfile.TemporaryDirectory(prefix="raitung-integration-") as directory:
        work = Path(directory).resolve()
        try:
            compare(work, args.blattkern.resolve(strict=True), args.commit, args.quick)
        finally:
            if (work / "candidate/eng/out").is_dir():
                artifacts = ROOT / "artifacts/integration"
                artifacts.mkdir(parents=True, exist_ok=True)
                reports = Path(tempfile.mkdtemp(prefix=args.commit[:12] + "-", dir=artifacts))
                save_reports(work, reports)
                print(f"Local validator reports and hashes: {reports}", flush=True)
