"""Compare Poppler's rendering of each qualification page with its reviewed raster fixture."""
import argparse
from pathlib import Path
import re
import shutil
import subprocess


EXPECTED = Path(__file__).resolve().parents[1] / "tests/Raitung.Pdf.Rendering.Tests/Expected/Pages"
DOCUMENTS = {
    "rendered-invoice-de": 1,
    "rendered-invoice-de-long": 2,
    "rendered-credit-note-en": 4,
    "rendered-credit-note-en-short": 1,
}


def page_files(folder, stem, suffix):
    """Match only Poppler page numbers, so a shorter stem cannot claim another document's pages."""
    return sorted(path for path in folder.glob(f"{stem}-*.{suffix}")
                  if path.stem.removeprefix(f"{stem}-").isdecimal())


def bitmap(path):
    """Read the rows of a binary Portable Bitmap. A set bit represents ink."""
    data = path.read_bytes()
    header = re.match(rb"P4\s+(\d+)\s+(\d+)\s", data)
    if not header:
        raise ValueError(f"{path}: expected a binary PBM file")
    width, height = map(int, header.groups())
    stride = (width + 7) // 8
    pixels = data[header.end():]
    if len(pixels) != stride * height:
        raise ValueError(f"{path}: truncated raster")
    rows = [int.from_bytes(pixels[i:i + stride], "big") for i in range(0, len(pixels), stride)]
    return width, rows


def compare(actual, expected):
    width, rows = bitmap(actual)
    expected_width, reference = bitmap(expected)
    if (width, len(rows)) != (expected_width, len(reference)):
        raise ValueError(f"{actual}: page dimensions differ from {expected}")
    # Poppler and FreeType releases can place an ink pixel one point apart. Compare in both
    # directions so extra and missing ink are equally visible, including in otherwise blank areas.
    for source, target in ((rows, reference), (reference, rows)):
        padded = [0, *target, 0]
        for start in range(0, len(rows), 16):
            different = ink = 0
            for y in range(start, min(start + 16, len(rows))):
                neighbours = padded[y] | padded[y + 1] | padded[y + 2]
                nearby = neighbours | (neighbours << 1) | (neighbours >> 1)
                different += (source[y] & ~nearby).bit_count()
                ink += source[y].bit_count()
            if different > max(10, ink // 40):
                raise ValueError(f"{actual}: ink differs at y={start}–{start + 15} ({different} pixels)")


def check(folder, reports, update):
    rendered = {pdf.stem for pdf in folder.glob("rendered-*.pdf")}
    if rendered != DOCUMENTS.keys():
        raise ValueError(f"{folder}: expected documents {sorted(DOCUMENTS)}, got {sorted(rendered)}")
    reports.mkdir(parents=True, exist_ok=True)
    for stem, count in DOCUMENTS.items():
        pdf = folder / f"{stem}.pdf"
        # A PBM at one pixel per PDF point is lossless, inspectable and independent of font antialiasing.
        # Keep a PNG of every page in the reports for inspection, including after a failing comparison.
        target = reports / stem
        for suffix in ("pbm", "png"):
            for previous in page_files(reports, stem, suffix):
                previous.unlink()
        subprocess.run(["pdftoppm", "-png", "-r", "100", str(pdf), str(target)], check=True)
        subprocess.run(["pdftoppm", "-mono", "-r", "72", str(pdf), str(target)], check=True)
        actual = page_files(reports, stem, "pbm")
        if len(actual) != count:
            raise ValueError(f"{pdf}: expected {count} pages, got {len(actual)}")
        actual_names = {page.name for page in actual}
        if update:
            EXPECTED.mkdir(parents=True, exist_ok=True)
            for previous in page_files(EXPECTED, stem, "pbm"):
                if previous.name not in actual_names:
                    previous.unlink()
            for page in actual:
                shutil.copyfile(page, EXPECTED / page.name)
        expected_names = {page.name for page in page_files(EXPECTED, stem, "pbm")}
        if actual_names != expected_names:
            raise ValueError(f"{pdf}: expected pages {sorted(expected_names)}, got {[p.name for p in actual]}")
        for page in actual:
            compare(page, EXPECTED / page.name)
        print(f"{pdf.name}: {len(actual)} rendered pages match the fixtures")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pdfs", type=Path)
    parser.add_argument("reports", type=Path)
    parser.add_argument("--update", action="store_true", help="replace reviewed fixtures after an intended layout change")
    args = parser.parse_args()
    check(args.pdfs, args.reports, args.update)
