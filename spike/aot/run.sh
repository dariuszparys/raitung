#!/usr/bin/env bash
# AOT feasibility check (milestone M0).
#
# 1. Publishes a small XSD validator with Native AOT and runs it on a valid and an invalid invoice.
# 2. Publishes the PDF spike with Native AOT and runs it, to see whether PdfPig survives trimming.
#
# Needs: .NET SDK 10 and the platform's native toolchain (Xcode command line tools on macOS).
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
pdf="$here/../pdf"
tools="$here/.tools"
out="$here/out"
schemas="$tools/schema-en16931"
base="https://raw.githubusercontent.com/ZUGFeRD/mustangproject/master/validator/src/main/resources/schema/ZF_250/EN16931"

rm -rf "$out"
mkdir -p "$out" "$schemas"

# The Factur-X EN 16931 schema files (Apache-2.0), taken from the Mustang repository.
for file in \
  FACTUR-X_EN16931.xsd \
  FACTUR-X_EN16931_urn_un_unece_uncefact_data_standard_QualifiedDataType_100.xsd \
  FACTUR-X_EN16931_urn_un_unece_uncefact_data_standard_ReusableAggregateBusinessInformationEntity_100.xsd \
  FACTUR-X_EN16931_urn_un_unece_uncefact_data_standard_UnqualifiedDataType_100.xsd; do
  [ -f "$schemas/$file" ] || curl -fsSL -o "$schemas/$file" "$base/$file"
done

echo "== publish XSD validator with Native AOT"
dotnet publish "$here/XsdAot/XsdAot.csproj" -c Release -o "$out/xsd" --nologo 2>&1 | tee "$out/publish-xsd.log" | grep -E 'warning|error' | sort -u || true
echo "warnings: $(grep -c -E 'warning (IL|NETSDK)' "$out/publish-xsd.log" || true)"

echo "== run it"
"$out/xsd/XsdAot" "$schemas" FACTUR-X_EN16931.xsd "$pdf/samples/factur-x.xml" || true
python3 -I -c 'import sys; s=open(sys.argv[1],encoding="utf-8").read().replace("<ram:TypeCode>380</ram:TypeCode>","<ram:TypeCode>380</ram:TypeCode><ram:Unknown>x</ram:Unknown>"); open(sys.argv[2],"w",encoding="utf-8").write(s)' \
  "$pdf/samples/factur-x.xml" "$out/invalid.xml"
"$out/xsd/XsdAot" "$schemas" FACTUR-X_EN16931.xsd "$out/invalid.xml" || true

echo "== publish PDF spike with Native AOT"
dotnet publish "$pdf/PdfSpike/PdfSpike.csproj" -c Release -p:PublishAot=true -p:InvariantGlobalization=true -o "$out/pdf" --nologo 2>&1 \
  | tee "$out/publish-pdf.log" | grep -E 'warning|error' | sed -E 's/ \[.*$//' | sort -u | head -20 || true
echo "warnings: $(grep -c -E 'warning (IL|NETSDK)' "$out/publish-pdf.log" || true)"

echo "== run it on a carrier from the PDF spike (run spike/pdf/run.sh first)"
carrier="$pdf/out/carriers/chrome.pdf"
if [ -f "$carrier" ]; then
  "$out/pdf/PdfSpike" embed "$carrier" "$pdf/samples/factur-x.xml" "$pdf/assets/sRGB-v2-micro.icc" "$out/chrome-aot.pdf" || true
  if cmp -s "$out/chrome-aot.pdf" "$pdf/out/pdfpig/chrome.pdf"; then echo "AOT output identical to the normal build"; else echo "AOT output DIFFERS from the normal build"; fi
  "$out/pdf/PdfSpike" extract "$out/chrome-aot.pdf" || true
else
  echo "no carrier found, skipped"
fi
