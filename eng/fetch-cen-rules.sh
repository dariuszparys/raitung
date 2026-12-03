#!/bin/sh
# Downloads the CEN EN 16931 validation artefacts 1.3.16 for CII and UBL and unpacks them to
#   <target-dir>/cii/{schematron,xslt,examples}/
#   <target-dir>/ubl/{schematron,xslt,examples}/
# Both archives are checked against the SHA-256 pinned below before anything is unpacked.
# Running it again does nothing while <target-dir>/<syntax>/.sha256 matches the pinned hash.
#
# Usage: eng/fetch-cen-rules.sh [target-dir]        default: .tools/rules/cen-1.3.16 in the repository
#
# The CEN rules are licensed under EUPL-1.2: keep them out of the repository (.tools/ is git-ignored).
# Needs curl and unzip.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
target=${1:-"$root/.tools/rules/cen-1.3.16"}
release=https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.16
cii_sha256=1cd53cb8a84d38aedc82c0caede217da983a7934dd663f793a092fd66443c561
ubl_sha256=bafada015efbc5248bf5e05ad2191e1d9833ef96e9dd5f4bce420a747342da85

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

fetch_zip "CEN 1.3.16 CII" "$release/en16931-cii-1.3.16.zip" "$cii_sha256" "$target/cii"
fetch_zip "CEN 1.3.16 UBL" "$release/en16931-ubl-1.3.16.zip" "$ubl_sha256" "$target/ubl"
