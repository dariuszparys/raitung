#!/usr/bin/env bash
# Conformance gate for hybrid invoices (PDF/A-3b with embedded CII XML).
#
# 1. Writes the hybrid invoices made from the generated carrier set, plus negative probes, to eng/out/pdf/files
#    (tests/Raitung.Pdf.Tests, ConformanceExportTests), with a manifest of what each file must do.
# 2. Compares text extracted by Poppler before and after each repair, adds the invoices and credit notes from the packed renderer,
#    checks their rendered pages, and includes the AOT sample if published.
# 3. Validates every file with veraPDF (--flavour 3b) and Mustang (--action validate), both in Docker.
# 4. Requires veraPDF and Mustang's PDF, XML and overall checks to pass without Mustang errors or warnings.
#    Negative invoice probes require a Mustang rejection. Carrier probes must fail on an expected veraPDF
#    clause. An exact rule also requires Mustang to reject the PDF and accept the XML without errors or warnings.
#
# Needs: .NET SDK 10, Python, Poppler and Docker. veraPDF runs as verapdf/cli, Mustang in eclipse-temurin:21-jre; no local Java is
# needed. The Mustang jar is downloaded to eng/.tools on the first run.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
tools="$root/eng/.tools"
out="$root/eng/out/pdf"
files="$out/files"
reports="$out/reports"
mustang_version="2.26.0"
mustang_jar="Mustang-CLI-$mustang_version.jar"
verapdf_image="verapdf/cli:latest"

rm -rf "$out"
mkdir -p "$files" "$reports/mustang" "$tools"

echo "== export hybrid invoices and probes"
RAITUNG_PDF_EXPORT_DIR="$files" dotnet run --project "$root/tests/Raitung.Pdf.Tests" -c Release -- \
  -class Raitung.Pdf.Tests.ConformanceExportTests > "$out/export.log" 2>&1 || { cat "$out/export.log"; exit 1; }
if [ ! -s "$files/manifest.tsv" ]; then
  cat "$out/export.log"
  echo "the export wrote no manifest"
  exit 1
fi

echo "== compare page text before and after each repair"
mkdir -p "$reports/text"
for repaired in "$files"/repaired-*.pdf; do
  name="${repaired##*/}"
  original="probe-unchecked-${name#repaired-}"
  pdftotext -layout "$files/$original" "$reports/text/${original%.pdf}.txt"
  pdftotext -layout "$repaired" "$reports/text/${name%.pdf}.txt"
  diff -u "$reports/text/${original%.pdf}.txt" "$reports/text/${name%.pdf}.txt"
done

python3 -I "$root/eng/check_font_embedding.py" "$files" "$reports/font-embedding"

# PDF/A validation can pass even if a repair removes a graphic referenced from the page.
for name in carrier-xobject-names xobject-names; do
  pdftoppm -gray -r 144 "$files/$name.pdf" > "$reports/$name.pgm"
done
cmp "$reports/carrier-xobject-names.pgm" "$reports/xobject-names.pgm"

# CI passes the very same files compared across all three hosts. Local runs exercise a fresh package build.
rendered="${1:-}"
if [ -z "$rendered" ]; then
  rendered="$out/rendered"
  dotnet pack "$root/Raitung.slnx" -c Release -o "$out/packages"
  python3 -I -B "$root/eng/qualify_renderer.py" "$out/packages" "$rendered"
fi
for name in rendered-invoice-de.pdf rendered-invoice-de-long.pdf rendered-credit-note-en.pdf rendered-credit-note-en-short.pdf; do
  cp "$rendered/$name" "$files/$name"
  printf '%s\tvalid\t\n' "$name" >> "$files/manifest.tsv"
done
python3 -I "$root/eng/check_rendered_pages.py" "$files" "$reports/pages"

sample="$root/samples/Raitung.Samples.Aot/bin/publish/Raitung.Samples.Aot"
if [ -x "$sample" ]; then
  "$sample" "$out/aot-sample.xml" "$files/aot-sample.pdf" > /dev/null
  printf 'aot-sample.pdf\tvalid\t\n' >> "$files/manifest.tsv"
else
  echo "AOT sample not published (just publish-sample); skipped"
fi

if [ ! -f "$tools/$mustang_jar" ]; then
  echo "== download $mustang_jar"
  curl -fsSL -o "$tools/$mustang_jar.part" \
    "https://github.com/ZUGFeRD/mustangproject/releases/download/core-$mustang_version/$mustang_jar"
  mv "$tools/$mustang_jar.part" "$tools/$mustang_jar"
fi

echo "== veraPDF (PDF/A-3b)"
pdfs=()
while IFS=$'\t' read -r name _ _; do
  pdfs+=("/data/$name")
done < "$files/manifest.tsv"
docker run --rm -v "$files:/data:ro" "$verapdf_image" --flavour 3b --format xml "${pdfs[@]}" \
  > "$reports/verapdf.xml" 2> "$reports/verapdf.err" || true

echo "== Mustang $mustang_version"
while IFS=$'\t' read -r name _ _; do
  docker run --rm -v "$files:/data:ro" -v "$tools:/tools:ro" eclipse-temurin:21-jre \
    java -jar "/tools/$mustang_jar" --no-notices --action validate --source "/data/$name" \
    > "$reports/mustang/${name%.pdf}.xml" 2> "$reports/mustang/${name%.pdf}.err" < /dev/null || true
done < "$files/manifest.tsv"

python3 -I "$root/eng/conformance_summary.py" "$files/manifest.tsv" "$reports/verapdf.xml" "$reports/mustang"
