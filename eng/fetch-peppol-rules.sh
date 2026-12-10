#!/bin/sh
# Fetches the paired UBL Schematron inputs of a Peppol BIS Billing release, verifying even cached files.
# Usage: sh eng/fetch-peppol-rules.sh [--release 3.0.22|3.1.0] [directory]
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
release=3.0.22
if [ "${1:-}" = "--release" ]; then
  release=${2:?Expected a Peppol BIS Billing release after --release}
  shift 2
fi
if [ "$#" -gt 1 ]; then
  echo "Usage: $0 [--release 3.0.22|3.1.0] [directory]" >&2
  exit 2
fi
case "$release" in
  3.0.22)
    commit=38d693d71d28d813781323a6ca97324edcc4d239
    cen_sha=268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3
    peppol_sha=f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148
    ;;
  3.1.0)
    commit=35f81dfd97a01043af84e4c546686fd6ff824877
    cen_sha=a292cf3f33688432e37aa66da1d03aaacb4eaecbdd8ad6040f30e6310d4634d5
    peppol_sha=6436303f7a2c1a4bf5eddd5c89fb0c60e2d563cd725f2ab12b2fd5ad98680ad6
    ;;
  *)
    echo "Unsupported Peppol BIS Billing release: $release" >&2
    exit 2
    ;;
esac
target=${1:-"$root/.tools/rules/peppol-$release"}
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
}
fetch CEN-EN16931-UBL.sch "$cen_sha"
fetch PEPPOL-EN16931-UBL.sch "$peppol_sha"
for name in CEN-EN16931-UBL.sch PEPPOL-EN16931-UBL.sch; do
  if [ -f "$work/$name" ]; then
    mv "$work/$name" "$target/$name"
  fi
done
echo "Peppol BIS Billing $release: verified UBL rules in $target"
