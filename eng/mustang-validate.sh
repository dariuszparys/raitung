#!/usr/bin/env bash
# Validates the generated sample invoices with Mustang (FeRD schemas and Schematron, Factur-X 1.09.2).
#
# 1. Writes every generated test invoice and the hand-written full fixture to eng/out/mustang/xml.
# 2. Writes the invoice of the AOT sample app, if it has been published (just publish-sample).
# 3. Runs `Mustang-CLI --action validate` in Docker on each file and fails if one is not valid or has a warning.
#
# Needs: .NET SDK 10 and Docker. Mustang runs in eclipse-temurin:21-jre; no local Java is needed.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
tools="$root/eng/.tools"
out="$root/eng/out/mustang"
mustang_version="2.26.0"
mustang_jar="Mustang-CLI-$mustang_version.jar"

rm -rf "$out"
mkdir -p "$out/xml" "$out/reports" "$tools"

echo "== export samples"
RECHNUNGSWERK_EXPORT_DIR="$out/xml" dotnet run --project "$root/tests/Rechnungswerk.Tests" -c Release -- \
  -class Rechnungswerk.Tests.SampleExportTests > "$out/export.log" 2>&1 || { cat "$out/export.log"; exit 1; }
sample="$root/samples/Rechnungswerk.Samples.Aot/bin/publish/Rechnungswerk.Samples.Aot"
if [ -x "$sample" ]; then
  "$sample" "$out/xml/aot-sample.xml"
else
  echo "AOT sample not published (just publish-sample); skipped"
fi
ls "$out/xml"

if [ ! -f "$tools/$mustang_jar" ]; then
  curl -fsSL -o "$tools/$mustang_jar" \
    "https://github.com/ZUGFeRD/mustangproject/releases/download/core-$mustang_version/$mustang_jar"
fi

echo "== Mustang $mustang_version"
for xml in "$out"/xml/*.xml; do
  name="$(basename "$xml" .xml)"
  docker run --rm -v "$out/xml:/data:ro" -v "$tools:/tools:ro" eclipse-temurin:21-jre \
    java -jar "/tools/$mustang_jar" --no-notices --action validate --source "/data/$name.xml" \
    > "$out/reports/$name.xml" 2> "$out/reports/$name.err" || true
done

python3 -I "$root/eng/mustang_summary.py" "$out/reports"
