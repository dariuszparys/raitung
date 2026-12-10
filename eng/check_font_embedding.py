"""Verify that embedding the supplied font preserves every page at 144 dpi."""
import os
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET


def check(files, reports):
    font = Path(__file__).resolve().parents[1] / "src/Raitung.Pdf.Rendering/Resources/Lato-Regular.ttf"
    reports.mkdir(parents=True, exist_ok=True)
    # Give Poppler the exact supplied font to render the unembedded baseline on any host.
    config = ET.Element("fontconfig")
    ET.SubElement(config, "dir").text = str(font.parent)
    ET.SubElement(config, "cachedir").text = str(reports / "font-cache")
    alias = ET.SubElement(config, "alias")
    ET.SubElement(alias, "family").text = "Lato-Regular"
    ET.SubElement(ET.SubElement(alias, "prefer"), "family").text = "Lato"
    config_file = reports / "fonts.conf"
    ET.ElementTree(config).write(config_file, encoding="utf-8")
    env = dict(os.environ, FONTCONFIG_FILE=str(config_file))

    original = files / "carrier-truetype-font.pdf"
    repaired = files / "repaired-truetype-font.pdf"
    for pdf, label in ((original, "carrier"), (repaired, "hybrid")):
        substitutions = subprocess.check_output(["pdffonts", "-subst", pdf], env=env, text=True)
        if pdf == original and not any("Lato-Regular" in row and str(font) in row for row in substitutions.splitlines()):
            raise ValueError(f"{pdf}: the unembedded font did not resolve to {font}\n{substitutions}")
        if pdf == repaired and "Lato-Regular" in substitutions:
            raise ValueError(f"{pdf}: the renderer still substitutes the repaired font")
        # With no output prefix pdftoppm writes every page, including its dimensions, to stdout.
        with (reports / f"{label}.pgm").open("wb") as out:
            subprocess.run(["pdftoppm", "-gray", "-r", "144", pdf], env=env, stdout=out, check=True)
    baseline = (reports / "carrier.pgm").read_bytes()
    if not baseline.startswith(b"P5") or baseline != (reports / "hybrid.pgm").read_bytes():
        raise ValueError("Font embedding changed the rendered pages at 144 dpi (zero pixel tolerance)")
    print("TrueType carrier and hybrid have identical 144 dpi grayscale rasters")


if __name__ == "__main__":
    check(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
