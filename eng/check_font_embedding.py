"""Verify that embedding the supplied font preserves every page at 144 dpi."""
import os
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET


def check(original, repaired, reports, fonts):
    reports.mkdir(parents=True, exist_ok=True)
    # Give Poppler the exact supplied faces to render the unembedded baseline on any host.
    config = ET.Element("fontconfig")
    for font in fonts.values():
        ET.SubElement(config, "dir").text = str(font.parent)
    ET.SubElement(config, "cachedir").text = str(reports / "font-cache")
    alias = ET.SubElement(config, "alias")
    ET.SubElement(alias, "family").text = "Lato-Regular"
    ET.SubElement(ET.SubElement(alias, "prefer"), "family").text = "Lato"
    config_file = reports / "fonts.conf"
    ET.ElementTree(config).write(config_file, encoding="utf-8")
    env = dict(os.environ, FONTCONFIG_FILE=str(config_file))

    for pdf, label in ((original, "carrier"), (repaired, "hybrid")):
        substitutions = subprocess.check_output(["pdffonts", "-subst", pdf], env=env, text=True)
        rows = [row for row in substitutions.splitlines()[2:] if row.strip()]
        if pdf == original:
            for name, font in fonts.items():
                if not any(row.split(maxsplit=1)[0] == name and row.endswith(str(font)) for row in rows):
                    raise ValueError(f"{pdf}: {name} did not resolve to {font}\n{substitutions}")
        elif rows:
            raise ValueError(f"{pdf}: the renderer still substitutes fonts\n{substitutions}")
        # With no output prefix pdftoppm writes every page, including its dimensions, to stdout.
        with (reports / f"{label}.pgm").open("wb") as out:
            subprocess.run(["pdftoppm", "-gray", "-r", "144", pdf], env=env, stdout=out, check=True)
    baseline = (reports / "carrier.pgm").read_bytes()
    # Each fixture paints black text. The alias pair has a blank first page, so matching
    # only that page would let a truncated comparison pass.
    if not baseline.startswith(b"P5") or b"\x00" not in baseline:
        raise ValueError(f"{original.name}: expected a grayscale rendering containing black pixels")
    if baseline != (reports / "hybrid.pgm").read_bytes():
        raise ValueError(f"{original.name}: font embedding changed the rendered pages at 144 dpi (zero pixel tolerance)")
    print(f"{original.name} and {repaired.name} have identical 144 dpi grayscale rasters")


if __name__ == "__main__":
    files, reports = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
    regular = Path(__file__).resolve().parents[1] / "src/Raitung.Pdf.Rendering/Resources/Lato-Regular.ttf"
    check(files / "carrier-truetype-font.pdf", files / "repaired-truetype-font.pdf", reports, {"Lato-Regular": regular})
    check(files / "carrier-scan-tiling-pattern.pdf", files / "embedded-scan-tiling-pattern.pdf", reports / "pattern",
          {"Lato-Regular": regular})
    check(files / "carrier-truetype-aliases.pdf", files / "embedded-truetype-aliases.pdf", reports / "aliases",
          {"Lato": regular, "Lato,Bold": files / "Lato-Bold.ttf"})
