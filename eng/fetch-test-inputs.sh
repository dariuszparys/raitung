#!/bin/sh
# Downloads the test inputs that are not checked in and builds the fetched oracle corpora, all below the
# git-ignored .tools/ of the repository:
#   .tools/rules/cen-1.3.16/{cii,ubl}/   CEN EN 16931 validation artefacts 1.3.16 (EUPL-1.2), via eng/fetch-cen-rules.sh
#   .tools/oracle/xr-testsuite/          XRechnung test suite 2026-08-31 (Apache-2.0)
#   .tools/rules/peppol-<release>/       pinned CEN and OpenPeppol UBL rules for 3.0.22 and 3.1.0
#   .tools/oracle/peppol-<release>/      upstream UBL examples and scoped unit tests (examples/, unit-UBL-*/)
#   .tools/corpora/peppol-examples/      complete UBL documents from the Peppol examples directory
#   .tools/corpora/<corpus>/             cii-/ubl-xr-testsuite, cii-/ubl-xr-mutants, cii-/ubl-cen-examples
#                                        (built by eng/oracle/corpora.py fetched)
#   .tools/rules/factur-x-1.10/          Factur-X 1.10 / ZUGFeRD 2.6 XSDs and Schematron (Apache-2.0), folders
#                                        schema/ZF_260 and schematron/ZF_260 of Mustang-CLI 2.27.0; the tests use them
#                                        to check the fixtures, the packages still embed Factur-X 1.09.2
#   .tools/corpora/hybrid-samples/       ZUGFeRD/corpus at 02d4b5684738cb2d9faac2cec6599dc0e86c16d5: the PDFs listed in
#                                        eng/hybrid-samples.sha256, from XML-Rechnung/FX/ and ZUGFeRDv2/correct/
#                                        (repository licence Apache-2.0; the FeRD samples carry FeRD's usage terms)
# Downloads are SHA-256 pinned. For GitHub commit archives, the checks cover the selected Peppol XML and hybrid
# PDFs, so recompression by GitHub preserves the pin. The oracle tools themselves come from eng/oracle/fetch-oracles.sh.
#
# Usage: eng/fetch-test-inputs.sh
# Needs curl, unzip and python3.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
tools="$root/.tools"
testsuite_url=https://github.com/itplr-kosit/xrechnung-testsuite/releases/download/v2026-08-31/xrechnung-3.0.2-testsuite-2026-08-31.zip
testsuite_sha256=1e81ef7563e0fa04c0e0b0631318a7e0843a3c0beb57d83ef95ac0c4a095e3d7
mustang_url=https://github.com/ZUGFeRD/mustangproject/releases/download/core-2.27.0/Mustang-CLI-2.27.0.jar
mustang_sha256=731ec37f62048202ca28b0d05c4e66ec96363acd547ae0c39fec1d979a83bb70
hybrid_samples_commit=02d4b5684738cb2d9faac2cec6599dc0e86c16d5
hybrid_samples_url="https://github.com/ZUGFeRD/corpus/archive/$hybrid_samples_commit.zip"
hybrid_samples_manifest="$root/eng/hybrid-samples.sha256"

sha256_of() {
  if command -v sha256sum > /dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

# fetch_zip <label> <url> <sha256> <destination directory>
fetch_zip() {
  label=$1 url=$2 expected=$3 dest=$4
  if [ -f "$dest/.sha256" ] && [ "$(cat "$dest/.sha256")" = "$expected" ]; then
    echo "$label: present in $dest (sha256 $expected)"
    return 0
  fi
  parent=$(dirname "$dest")
  mkdir -p "$parent"
  work=$(mktemp -d "$parent/.fetch.XXXXXX")
  echo "$label: downloading $url"
  if ! curl -fsSL --retry 3 -o "$work/archive.zip" "$url"; then
    rm -rf "$work"
    echo "$label: download failed" >&2
    exit 1
  fi
  actual=$(sha256_of "$work/archive.zip")
  if [ "$actual" != "$expected" ]; then
    rm -rf "$work"
    echo "$label: SHA-256 mismatch: expected $expected, got $actual" >&2
    exit 1
  fi
  mkdir "$work/unpacked"
  unzip -q "$work/archive.zip" -d "$work/unpacked"
  echo "$expected" > "$work/unpacked/.sha256"
  rm -rf "$dest"
  mv "$work/unpacked" "$dest"
  rm -rf "$work"
  echo "$label: verified (sha256 $expected) and unpacked to $dest"
}

# fetch_hybrid_samples <label> <url> <destination directory>
# GitHub keeps the file contents of a commit archive but not its bytes, so the archive itself is not pinned: every
# PDF taken from it is checked against eng/hybrid-samples.sha256, and the folder counts as current while it records
# that manifest's SHA-256 (so a changed selection is fetched again).
fetch_hybrid_samples() {
  label=$1 url=$2 dest=$3
  expected=$(sha256_of "$hybrid_samples_manifest")
  if [ -f "$dest/.sha256" ] && [ "$(cat "$dest/.sha256")" = "$expected" ]; then
    echo "$label: present in $dest (manifest sha256 $expected)"
    return 0
  fi
  parent=$(dirname "$dest")
  mkdir -p "$parent"
  work=$(mktemp -d "$parent/.fetch.XXXXXX")
  trap 'rm -rf "$work"' EXIT
  trap 'exit 130' INT TERM
  echo "$label: downloading $url"
  if ! curl -fsSL --retry 3 -o "$work/archive.zip" "$url"; then
    echo "$label: download failed" >&2
    exit 1
  fi
  mkdir "$work/unpacked" "$work/out"
  if ! unzip -q "$work/archive.zip" -d "$work/unpacked"; then
    echo "$label: unpacking failed" >&2
    exit 1
  fi
  # The archive holds one folder, named after the repository and the commit; it is looked up, not assumed.
  set -- "$work/unpacked"/*/
  if [ $# -ne 1 ] || [ ! -d "$1" ]; then
    echo "$label: expected exactly one folder in the archive" >&2
    exit 1
  fi
  if ! python3 -I "$root/eng/hybrid_samples.py" extract "$1" "$work/out"; then
    echo "$label: the PDFs failed the check against $hybrid_samples_manifest" >&2
    exit 1
  fi
  echo "$expected" > "$work/out/.sha256"
  rm -rf "$dest"
  mv "$work/out" "$dest"
  rm -rf "$work"
  trap - EXIT INT TERM
  echo "$label: verified against $hybrid_samples_manifest and unpacked to $dest"
}

# fetch_facturx_rules <label> <url> <sha256> <jar> <destination directory>
# The jar is kept where eng/oracle/fetch-oracles.sh keeps the reference validators, so it is downloaded once.
fetch_facturx_rules() {
  label=$1 url=$2 expected=$3 jar=$4 dest=$5
  if [ -f "$dest/.sha256" ] && [ "$(cat "$dest/.sha256")" = "$expected" ]; then
    echo "$label: present in $dest (jar sha256 $expected)"
    return 0
  fi
  if [ ! -f "$jar" ] || [ "$(sha256_of "$jar")" != "$expected" ]; then
    mkdir -p "$(dirname "$jar")"
    echo "$label: downloading $url"
    if ! curl -fsSL --retry 3 -o "$jar.part" "$url"; then
      rm -f "$jar.part"
      echo "$label: download failed" >&2
      exit 1
    fi
    actual=$(sha256_of "$jar.part")
    if [ "$actual" != "$expected" ]; then
      rm -f "$jar.part"
      echo "$label: SHA-256 mismatch: expected $expected, got $actual" >&2
      exit 1
    fi
    mv "$jar.part" "$jar"
  fi
  parent=$(dirname "$dest")
  mkdir -p "$parent"
  work=$(mktemp -d "$parent/.fetch.XXXXXX")
  if ! unzip -q "$jar" 'schema/ZF_260/*' 'schematron/ZF_260/*' -d "$work"; then
    rm -rf "$work"
    echo "$label: unpacking failed" >&2
    exit 1
  fi
  mkdir "$work/out"
  mv "$work/schema/ZF_260" "$work/out/schema"
  mv "$work/schematron/ZF_260" "$work/out/schematron"
  echo "$expected" > "$work/out/.sha256"
  rm -rf "$dest"
  mv "$work/out" "$dest"
  rm -rf "$work"
  echo "$label: verified (jar sha256 $expected) and unpacked to $dest"
}

sh "$root/eng/fetch-cen-rules.sh" "$tools/rules/cen-1.3.16"
fetch_facturx_rules "Factur-X 1.10 schemas and rules (Mustang-CLI 2.27.0)" "$mustang_url" "$mustang_sha256" \
  "$tools/oracle/mustang/Mustang-CLI-2.27.0.jar" "$tools/rules/factur-x-1.10"
fetch_peppol() {
  sh "$root/eng/fetch-peppol-rules.sh" --release "$1"
  python3 -I "$root/eng/peppol_fixtures.py" "$2" "$3" "$tools/oracle/peppol-$1"
}
fetch_peppol 3.0.22 38d693d71d28d813781323a6ca97324edcc4d239 35336172c2be716078c9de1378f431ad9beb2c446d77ca726345446a4bd11047
fetch_peppol 3.1.0 35f81dfd97a01043af84e4c546686fd6ff824877 7bf439a651d2dced3c6a6b2af35dae001c71572af73c8b7f4f668657bb64bcb5
fetch_zip "XRechnung test suite 2026-08-31" "$testsuite_url" "$testsuite_sha256" "$tools/oracle/xr-testsuite"

echo "Building the fetched corpora in $tools/corpora"
python3 -I "$root/eng/oracle/corpora.py" fetched

# Last, because the oracle corpora above do not need it.
fetch_hybrid_samples "ZUGFeRD/corpus hybrid samples ($hybrid_samples_commit)" "$hybrid_samples_url" "$tools/corpora/hybrid-samples"
