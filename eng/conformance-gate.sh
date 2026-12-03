#!/usr/bin/env bash
# Conformance gate for hybrid invoices (PDF/A-3b with embedded CII XML).
#
# 1. Writes the hybrid invoices made from the generated carrier set, plus negative probes, to eng/out/pdf/files
#    (tests/Rechnungswerk.Pdf.Tests, ConformanceExportTests), with a manifest of what each file must do.
# 2. Adds the hybrid invoice of the AOT sample app, if it has been published (just publish-sample).
# 3. Validates every file with veraPDF (--flavour 3b) and Mustang (--action validate), both in Docker.
# 4. Fails unless every "valid" file passes both validators without a Mustang warning and every "invalid" file
#    (a negative probe) fails at least one of them; a probe made from a carrier the pre-flight check rejects must
#    fail veraPDF on the clause the check names.
#
# Needs: .NET SDK 10 and Docker. veraPDF runs as verapdf/cli, Mustang in eclipse-temurin:21-jre; no local Java is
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
RECHNUNGSWERK_PDF_EXPORT_DIR="$files" dotnet run --project "$root/tests/Rechnungswerk.Pdf.Tests" -c Release -- \
  -class Rechnungswerk.Pdf.Tests.ConformanceExportTests > "$out/export.log" 2>&1 || { cat "$out/export.log"; exit 1; }
if [ ! -s "$files/manifest.tsv" ]; then
  cat "$out/export.log"
  echo "the export wrote no manifest"
  exit 1
fi

sample="$root/samples/Rechnungswerk.Samples.Aot/bin/publish/Rechnungswerk.Samples.Aot"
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
