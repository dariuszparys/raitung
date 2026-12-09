#!/bin/sh
# Fetches the paired UBL Schematron inputs of Peppol BIS Billing 3.0.22, verifying even cached files.
# Usage: sh eng/fetch-peppol-rules.sh [directory]
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
target=${1:-"$root/.tools/rules/peppol-3.0.22"}
commit=38d693d71d28d813781323a6ca97324edcc4d239
source="https://raw.githubusercontent.com/OpenPEPPOL/peppol-bis-invoice-3/$commit/rules/sch"
mkdir -p "$target"
work=$(mktemp -d "$target/.fetch.XXXXXX")
trap 'rm -rf "$work"' EXIT
trap 'exit 130' INT TERM

sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

fetch() {
  name=$1 expected=$2
  if [ -f "$target/$name" ] && [ "$(sha256_of "$target/$name")" = "$expected" ]; then
    return
  fi
  curl -fsSL --retry 3 "$source/$name" -o "$work/$name"
  if [ "$(sha256_of "$work/$name")" != "$expected" ]; then
    echo "$name: SHA-256 mismatch (expected $expected)" >&2
    exit 1
  fi
  mv "$work/$name" "$target/$name"
}
fetch CEN-EN16931-UBL.sch 268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3
fetch PEPPOL-EN16931-UBL.sch f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148
echo "Peppol BIS Billing 3.0.22: verified UBL rules in $target"
