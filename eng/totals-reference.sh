#!/bin/sh
# Proves the Dafny model of the invoice totals, tests/reference/InvoiceTotals.dfy, and runs it.
#
# Usage: eng/totals-reference.sh compare [seed] [count]   compare InvoiceCalculator with new cases (default: a seed from
#                                                         the clock, 20000 cases)
#        eng/totals-reference.sh update                   rewrite tests/reference/invoice-totals.txt, which the tests read
#
# Downloads Dafny 4.11.0 with its solver (65 MB, MIT licence) into .tools/dafny-4.11.0, checked against the SHA-256
# below. Only this script needs it: neither the packages nor the tests do. Needs curl, unzip and the .NET SDK.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
mode=${1:-compare}
case $mode in
  compare) seed=${2:-$(date +%s)} count=${3:-20000} ;;
  update) seed=20261226 count=500 ;;
  *) echo "Usage: $0 compare [seed] [count] | update" >&2; exit 2 ;;
esac

sha256_of() {
  if command -v sha256sum > /dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

case "$(uname -s) $(uname -m)" in
  "Linux x86_64") asset=x64-ubuntu-22.04 sha256=a46a9ff7cdd720f7955854c78e95df13f4cfe6b80691b05f8654fe19e8267179 ;;
  "Darwin arm64") asset=arm64-macos-13 sha256=c90c75e7d5db9c6ccbb7127840dfe43f0ac938b039a7ebed146d8ead383a572f ;;
  "Darwin x86_64") asset=x64-macos-13 sha256=5fc0de946c5b2fad33f16bd22a5b06f4fd0dfa7f6d770284237e3f1f3ca9f73d ;;
  *) echo "No pinned Dafny release for $(uname -s) $(uname -m)" >&2; exit 1 ;;
esac

tools=$root/.tools/dafny-4.11.0
work=$(mktemp -d)
trap 'rm -rf "$work" "$tools.new"' EXIT
trap 'exit 130' INT TERM
if [ ! -x "$tools/dafny/dafny" ]; then
  echo "Downloading Dafny 4.11.0"
  curl -fsSL --retry 3 -o "$work/dafny.zip" \
    "https://github.com/dafny-lang/dafny/releases/download/v4.11.0/dafny-4.11.0-$asset.zip"
  actual=$(sha256_of "$work/dafny.zip")
  if [ "$actual" != "$sha256" ]; then
    echo "Dafny: SHA-256 mismatch: expected $sha256, got $actual" >&2
    exit 1
  fi
  # Rename last, so that an interrupted run leaves nothing that looks complete.
  rm -rf "$tools" "$tools.new"
  mkdir -p "$tools.new"
  unzip -q "$work/dafny.zip" -d "$tools.new"
  mv "$tools.new" "$tools"
fi

# Dafny writes a project next to the model, which must not pick up the settings of this repository.
model=$root/tests/reference/InvoiceTotals.dfy
cp "$model" "$work/InvoiceTotals.dfy"
cd "$work"
"$tools/dafny/dafny" verify InvoiceTotals.dfy
"$tools/dafny/dafny" build --no-verify InvoiceTotals.dfy > build.log 2>&1 || { cat build.log >&2; exit 1; }
# A failed check of the model prints its reason to standard output.
dotnet InvoiceTotals.dll "$seed" "$count" > output.txt || { cat output.txt >&2; exit 1; }
sed 1d output.txt > lines.txt
{
  echo "# Written by eng/totals-reference.sh. Amounts are in cents, rates in units of 0.0001 %, and - means absent."
  echo "# SHA-256 of InvoiceTotals.dfy: $(sha256_of "$model")"
  echo "# SHA-256 of the cases: $(sha256_of lines.txt)"
  cat output.txt
} > cases.txt

cd "$root"
if [ "$mode" = update ]; then
  cp "$work/cases.txt" tests/reference/invoice-totals.txt
  echo "Wrote tests/reference/invoice-totals.txt"
else
  echo "Comparing with $count cases from seed $seed"
  RAITUNG_TOTALS_REFERENCE="$work/cases.txt" \
    dotnet run --project tests/Raitung.Tests -- \
    -method Raitung.Tests.TotalsReferenceTests.The_calculator_agrees_with_the_reference_to_the_cent \
    -method Raitung.Tests.TotalsReferenceTests.The_trace_derives_every_reference_amount_from_the_right_operands
fi
