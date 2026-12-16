"""Build a consumer against the packed renderer and compare PDFs from fresh processes."""
import argparse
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


def configure_feed(project, packages):
    """Use only the supplied feed for Raitung, even when a released copy is cached."""
    cache_line = subprocess.check_output(
        ["dotnet", "nuget", "locals", "global-packages", "--list", "--force-english-output"], text=True
    ).strip()
    cache = Path(cache_line.split("global-packages: ")[-1])
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    mapping = ET.SubElement(config, "packageSourceMapping")
    ET.SubElement(mapping, "clear")
    feeds = {"candidate": (packages, ["Raitung", "Raitung.*"])}
    if cache.is_dir():
        feeds["cached-dependencies"] = (cache, ["*"])
    feeds["nuget.org"] = ("https://api.nuget.org/v3/index.json", ["*"])
    for key, (location, patterns) in feeds.items():
        ET.SubElement(sources, "add", key=key, value=str(location))
        source = ET.SubElement(mapping, "packageSource", key=key)
        for pattern in patterns:
            ET.SubElement(source, "package", pattern=pattern)
    ET.ElementTree(config).write(project / "NuGet.Config", encoding="utf-8", xml_declaration=True)


def renderer_version(packages):
    archives = list(packages.glob("Raitung.Pdf.Rendering.*.nupkg"))
    if len(archives) != 1:
        sys.exit(f"Expected one packed renderer in {packages}, found {len(archives)}.")
    with ZipFile(archives[0]) as archive:
        metadata = ET.fromstring(archive.read("Raitung.Pdf.Rendering.nuspec"))
    return metadata.findtext("{*}metadata/{*}version")


def verify_pdf_engine(project, version):
    """Check the consumer's actual restore against both package pins, including for past releases."""
    assets = json.loads((project / "obj/project.assets.json").read_bytes())
    for target, libraries in assets["targets"].items():
        resolved = [key.split("/")[1] for key in libraries if key.startswith("Blattkern/")]
        if len(resolved) != 1:
            sys.exit(f"{target}: expected one Blattkern version, found {resolved}")
        for package in ("Raitung.Pdf", "Raitung.Pdf.Rendering"):
            pin = libraries[f"{package}/{version}"]["dependencies"].get("Blattkern")
            if pin != f"[{resolved[0]}]":
                sys.exit(f"{target}: {package} declares Blattkern {pin}, resolved {resolved[0]}")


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


def qualify(packages, output, aot, fontless, baseline):
    with tempfile.TemporaryDirectory(prefix="raitung-renderer-") as directory:
        work = Path(directory)
        project = work / "consumer"
        shutil.copytree(ROOT / "eng/renderer-consumer", project)
        shutil.copy2(ROOT / "global.json", project)
        shutil.copy2(ROOT / "tests/Raitung.Pdf.Rendering.Tests/RendererFixtures.cs", project)
        configure_feed(project, packages)
        env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"))
        version = renderer_version(packages)
        common = ["-c", "Release", "--disable-build-servers",
                  f"-p:RendererVersion={version}", "-p:NuGetAudit=false"]

        jit = work / "jit"
        subprocess.run(["dotnet", "build", *common, "-o", str(jit)], check=True, cwd=project, env=env)
        verify_pdf_engine(project, version)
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
            verify_pdf_engine(project, version)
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
    parser.add_argument("--compare-with", type=Path, help="compare against a previous output directory using Poppler")
    parser.add_argument("--fontless", action="store_true", help="run Native AOT in a Linux Docker container without fonts")
    args = parser.parse_args()
    if args.fontless and (not args.aot or not sys.platform.startswith("linux")):
        parser.error("--fontless requires --aot on Linux")
    qualify(args.packages.resolve(), args.output.resolve(), args.aot, args.fontless, args.compare_with)
