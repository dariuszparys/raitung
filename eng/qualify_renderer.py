"""Build a consumer against the packed renderer and compare PDFs from fresh processes."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[1]
PDFS = ("rendered-invoice-de.pdf", "rendered-invoice-de-long.pdf",
        "rendered-credit-note-en.pdf", "rendered-credit-note-en-short.pdf")


def configure_feed(project, packages, engine=None):
    """Use only the supplied feed for Raitung, even when a released copy is cached."""
    cache_line = subprocess.check_output(
        ["dotnet", "nuget", "locals", "global-packages", "--list", "--force-english-output"], text=True
    ).strip()
    cache = Path(cache_line.split("global-packages: ")[-1])
    config = ET.Element("configuration")
    # NuGet can resolve a fallback package before it consults the mapped sources.
    ET.SubElement(ET.SubElement(config, "fallbackPackageFolders"), "clear")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    mapping = ET.SubElement(config, "packageSourceMapping")
    ET.SubElement(mapping, "clear")
    feeds = {"candidate": (packages, ["Raitung", "Raitung.*"])}
    if engine is not None:
        feeds["engine"] = (engine.resolve(strict=True).parent, ["Blattkern"])
    if cache.is_dir():
        feeds["cached-dependencies"] = (cache, ["*"])
    feeds["nuget.org"] = ("https://api.nuget.org/v3/index.json", ["*"])
    for key, (location, patterns) in feeds.items():
        ET.SubElement(sources, "add", key=key, value=str(location))
        source = ET.SubElement(mapping, "packageSource", key=key)
        for pattern in patterns:
            ET.SubElement(source, "package", pattern=pattern)
    ET.ElementTree(config).write(project / "NuGet.Config", encoding="utf-8", xml_declaration=True)


def renderer_requirements(packages):
    """Use the supplied package as the reference, including when comparing a past release."""
    archives = list(packages.glob("Raitung.Pdf.Rendering.*.nupkg"))
    if len(archives) != 1:
        sys.exit(f"Expected one packed renderer in {packages}, found {len(archives)}.")
    with ZipFile(archives[0]) as archive:
        metadata = ET.fromstring(archive.read("Raitung.Pdf.Rendering.nuspec"))
    pins = [d.get("version") for d in metadata.findall(".//{*}dependency") if d.get("id") == "Blattkern"]
    if len(pins) != 1 or not pins[0]:
        sys.exit(f"Expected one Blattkern dependency in {archives[0]}, found {pins}")
    return metadata.findtext("{*}metadata/{*}version"), pins[0]


def verify_package_hash(assets, target, key, archive):
    """An exact version alone cannot distinguish a local build from the published release."""
    digest = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
    metadata = assets.get("libraries", {}).get(key, {})
    if metadata.get("sha512") == digest:
        return digest
    # Historical comparisons also consume signed releases. NuGet records their content hash,
    # which excludes the repository signature. Check both the restore metadata and the full file.
    if ".signature.p7s" in metadata.get("files", []) and metadata.get("path") == key.lower():
        for folder in assets["packageFolders"]:
            directory = Path(folder) / metadata["path"]
            info = directory / ".nupkg.metadata"
            if not info.is_file():
                continue
            restored = directory / (key.lower().replace("/", ".") + ".nupkg")
            if (metadata.get("sha512") and json.loads(info.read_bytes())["contentHash"] == metadata["sha512"]
                    and restored.read_bytes() == archive.read_bytes()):
                return digest
            break
    sys.exit(f"{target}: restored {key} differs from {archive}")


def verify_engine_archive(assets, engine):
    if not assets.get("targets"):
        sys.exit("No restore targets for the candidate engine.")
    for target, libraries in assets["targets"].items():
        keys = [key for key in libraries if key.startswith("Blattkern/")]
        if len(keys) != 1 or libraries[keys[0]].get("type") != "package":
            sys.exit(f"{target}: expected exactly one Blattkern package, got {keys}")
        digest = verify_package_hash(assets, target, keys[0], engine)
        print(f"{target}: verified {keys[0]} SHA-512 {digest}", flush=True)


def verify_pdf_engine(project, packages, version, expected_pin, engine_package=None):
    """Check every JIT and Native AOT target against a single, independently read package pin."""
    assets = json.loads((project / "obj/project.assets.json").read_bytes())
    if engine_package is not None:
        verify_engine_archive(assets, engine_package)
    if not assets.get("targets"):
        sys.exit("The renderer restore contains no targets.")
    for target, libraries in assets["targets"].items():
        resolved = [key for key in libraries if key.startswith("Blattkern/")]
        if len(resolved) != 1 or libraries[resolved[0]].get("type") != "package":
            sys.exit(f"{target}: expected one Blattkern package, found {resolved}")
        engine = resolved[0].split("/")[1]
        if f"[{engine}]" != expected_pin:
            sys.exit(f"{target}: packed renderer declares Blattkern {expected_pin}, resolved {engine}")
        for package in ("Raitung.Pdf", "Raitung.Pdf.Rendering"):
            library = libraries.get(f"{package}/{version}", {})
            if library.get("type") != "package":
                sys.exit(f"{target}: expected the packed {package} {version}")
            pin = library.get("dependencies", {}).get("Blattkern")
            if pin != expected_pin:
                sys.exit(f"{target}: {package} declares Blattkern {pin}, expected {expected_pin}")
        for key, library in libraries.items():
            if key.startswith(("Raitung/", "Raitung.")):
                if library["type"] != "package":
                    sys.exit(f"{target}: {key} must come from NuGet")
                verify_package_hash(assets, target, key, packages / (key.replace("/", ".") + ".nupkg"))


def compare_outputs(first, candidate):
    for name in PDFS:
        if (first / name).read_bytes() != (candidate / name).read_bytes():
            sys.exit(f"{name} differs between {first} and {candidate}")


def compare_releases(baseline, candidate, work):
    """Different PDF encodings must preserve the attached CII, extracted words, layout and every rendered pixel."""
    for name in PDFS:
        old, new = baseline / name, candidate / name
        for pdf, target in ((old, work / "old.xml"), (new, work / "new.xml")):
            subprocess.run(["pdfdetach", "-savefile", "factur-x.xml", "-o", target, pdf], check=True)
        if (work / "old.xml").read_bytes() != (work / "new.xml").read_bytes():
            sys.exit(f"{name}: embedded CII differs from {baseline}")

        # Without an output prefix pdftoppm writes all pages, including their dimensions, to stdout.
        for command in (["pdftotext", "-layout"], ["pdftotext", "-bbox-layout"], ["pdftoppm", "-r", "144"]):
            output = ["-"] if command[0] == "pdftotext" else []
            before, after = (subprocess.check_output([*command, pdf, *output]) for pdf in (old, new))
            if not before or before != after:
                sys.exit(f"{name}: {' '.join(command)} output is empty or differs from {baseline}")
        print(f"{name}: {old.stat().st_size} -> {new.stat().st_size} bytes, identical CII, text, layout and pixels")


def fontless_run(binary, output):
    """Run the Linux native executable without networking, writable root or host fonts."""
    output.mkdir()
    subprocess.run([
        "docker", "run", "--rm", "--network", "none", "--read-only", "--tmpfs", "/tmp",
        "--user", f"{os.getuid()}:{os.getgid()}", "--env", "HOME=/tmp",
        "--volume", f"{binary}:/consumer:ro", "--volume", f"{output}:/result",
        "mcr.microsoft.com/dotnet/runtime-deps:10.0-noble", "/bin/sh", "-ec",
        r"""fonts=$(find / -xdev -type f \( -iname '*.ttf' -o -iname '*.otf' -o -iname '*.ttc' -o -iname '*.pfa' -o -iname '*.pfb' \) -print 2>/dev/null || true)
           if [ -n "$fonts" ]; then echo "Runtime image contains system fonts: $fonts" >&2; exit 1; fi
           exec /consumer/RendererConsumer /result""",
    ], check=True)


def qualify(packages, output, aot, fontless, baseline, engine=None):
    with tempfile.TemporaryDirectory(prefix="raitung-renderer-") as directory:
        work = Path(directory)
        project = work / "consumer"
        shutil.copytree(ROOT / "eng/renderer-consumer", project)
        shutil.copy2(ROOT / "global.json", project)
        shutil.copy2(ROOT / "tests/Raitung.Pdf.Rendering.Tests/RendererFixtures.cs", project)
        configure_feed(project, packages, engine)
        env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"))
        version, engine_pin = renderer_requirements(packages)
        common = ["-c", "Release", "--disable-build-servers",
                  f"-p:RendererVersion={version}", "-p:NuGetAudit=false"]

        jit = work / "jit"
        subprocess.run(["dotnet", "build", *common, "-o", str(jit)], check=True, cwd=project, env=env)
        verify_pdf_engine(project, packages, version, engine_pin, engine)
        jit_command = ["dotnet", str(jit / "RendererConsumer.dll")]
        first = work / "jit-first"
        second = work / "jit-second"
        for target in (first, second):
            subprocess.run([*jit_command, str(target)], check=True, env=env)
        compare_outputs(first, second)
        if baseline:
            compare_releases(baseline, first, work)
        if aot:
            native = work / "native"
            subprocess.run(["dotnet", "publish", *common, "-p:PublishAot=true", "-p:PublishTrimmed=true",
                            "-o", str(native)], cwd=project, env=env, check=True)
            verify_pdf_engine(project, packages, version, engine_pin, engine)
            suffix = ".exe" if os.name == "nt" else ""
            for attempt in ("native-first", "native-second"):
                result = work / attempt
                if fontless:
                    fontless_run(native, result)
                else:
                    subprocess.run([str(native / f"RendererConsumer{suffix}"), str(result)], check=True, env=env)
                compare_outputs(first, result)
        output.mkdir(parents=True, exist_ok=True)
        hashes = []
        for name in PDFS:
            shutil.copyfile(first / name, output / name)
            hashes.append(f"{hashlib.sha256((first / name).read_bytes()).hexdigest()}  {name}\n")
        # A binary write keeps the report identical on Windows and Unix.
        (output / "SHA256SUMS").write_bytes("".join(hashes).encode("ascii"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("packages", type=Path, help="directory containing the local Raitung NuGet packages")
    parser.add_argument("output", type=Path, help="directory for single- and multipage invoices, credit notes and SHA256SUMS")
    parser.add_argument("--aot", action="store_true", help="also publish and run the trimmed Native AOT consumer")
    parser.add_argument("--blattkern", type=Path, help="restore and verify this exact local engine archive")
    parser.add_argument("--compare-with", type=Path, help="compare against a previous output directory using Poppler")
    parser.add_argument("--fontless", action="store_true", help="run Native AOT in a Linux Docker container without fonts")
    args = parser.parse_args()
    if args.fontless and (not args.aot or not sys.platform.startswith("linux")):
        parser.error("--fontless requires --aot on Linux")
    qualify(args.packages.resolve(), args.output.resolve(), args.aot, args.fontless, args.compare_with, args.blattkern)
