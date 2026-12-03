#!/usr/bin/env bash
# PDF feasibility spike (milestone M0).
#
# 1. Creates the same invoice as a plain PDF with four different tools (the "carriers").
# 2. Embeds the invoice XML into each carrier, once with the PdfPig-based spike and once
#    with Balsoft.Hive.EInvoice.Pdf as the baseline.
# 3. Checks every result with veraPDF (PDF/A-3b) and Mustang (hybrid invoice as a whole).
#
# Needs: .NET SDK 10, Docker and Google Chrome. macOS paths are assumed.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
out="$here/out"
tools="$here/.tools"
xml="$here/samples/factur-x.xml"
html="$here/samples/invoice.html"
icc="$here/assets/sRGB-v2-micro.icc"
mustang_version="2.26.0"
mustang_jar="$tools/Mustang-CLI-$mustang_version.jar"

rm -rf "$out"
mkdir -p "$out/carriers" "$out/pdfpig" "$out/balsoft" "$out/reports" "$tools"

echo "== build"
dotnet build "$here/PdfSpike/PdfSpike.csproj" -c Release -v q --nologo | tail -3
dotnet build "$here/Tools/Tools.csproj" -c Release -v q --nologo | tail -3
spike=(dotnet "$here/PdfSpike/bin/Release/net10.0/PdfSpike.dll")
helper=(dotnet "$here/Tools/bin/Release/net10.0/Tools.dll")

echo "== carriers"
"/Applications/Google Chrome.app/Contents/MacOS/Google Chrome" --headless --disable-gpu --no-pdf-header-footer \
  --print-to-pdf="$out/carriers/chrome.pdf" "file://$html" >/dev/null 2>&1 || echo "chrome: failed"
docker build -q -t rechnungswerk-spike-weasyprint "$here/weasyprint" >/dev/null
weasyprint=(docker run --rm -v "$here/samples:/samples:ro" -v "$out/carriers:/out" rechnungswerk-spike-weasyprint)
"${weasyprint[@]}" /samples/invoice.html /out/weasyprint.pdf || echo "weasyprint: failed"
# The same page written as PDF/A-3b by WeasyPrint itself: a carrier that already has XMP and an output intent.
"${weasyprint[@]}" --pdf-variant pdf/a-3b /samples/invoice.html /out/weasyprint-pdfa3b.pdf || echo "weasyprint-pdfa3b: failed"
"${helper[@]}" questpdf "$out/carriers/questpdf.pdf" || echo "questpdf: failed"
"${helper[@]}" migradoc "$out/carriers/migradoc.pdf" || echo "migradoc: failed"
ls -la "$out/carriers"

echo "== embed"
for carrier in "$out"/carriers/*.pdf; do
  name="$(basename "$carrier")"
  "${spike[@]}" embed "$carrier" "$xml" "$icc" "$out/pdfpig/$name" || echo "pdfpig/$name: FAILED"
  "${helper[@]}" balsoft "$carrier" "$xml" "$out/balsoft/$name" || echo "balsoft/$name: FAILED"
done

echo "== determinism (PdfPig spike, second run must give the same bytes)"
for carrier in "$out"/carriers/*.pdf; do
  name="$(basename "$carrier")"
  [ -f "$out/pdfpig/$name" ] || continue
  "${spike[@]}" embed "$carrier" "$xml" "$icc" "$out/reports/second-$name" >/dev/null
  if cmp -s "$out/pdfpig/$name" "$out/reports/second-$name"; then echo "$name: identical"; else echo "$name: DIFFERENT"; fi
  rm -f "$out/reports/second-$name"
done

echo "== veraPDF (PDF/A-3b)"
for set in carriers pdfpig balsoft; do
  docker run --rm -v "$out/$set:/data:ro" verapdf/cli --flavour 3b --format xml /data \
    > "$out/reports/verapdf-$set.xml" 2> "$out/reports/verapdf-$set.err" || true
done

echo "== Mustang (hybrid invoice)"
if [ ! -f "$mustang_jar" ]; then
  curl -fsSL -o "$mustang_jar" \
    "https://github.com/ZUGFeRD/mustangproject/releases/download/core-$mustang_version/Mustang-CLI-$mustang_version.jar"
fi
for set in pdfpig balsoft; do
  for pdf in "$out/$set"/*.pdf; do
    name="$(basename "$pdf" .pdf)"
    docker run --rm -v "$out/$set:/data:ro" -v "$tools:/tools:ro" eclipse-temurin:21-jre \
      java -jar "/tools/Mustang-CLI-$mustang_version.jar" --no-notices --action validate --source "/data/$name.pdf" \
      > "$out/reports/mustang-$set-$name.xml" 2> "$out/reports/mustang-$set-$name.err" || true
  done
done

echo "== summary"
python3 -I "$here/summarize.py" "$out/reports"
