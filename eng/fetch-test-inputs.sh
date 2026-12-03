#!/bin/sh
# Downloads the test inputs that are not checked in and builds the fetched oracle corpora, all below the
# git-ignored .tools/ of the repository:
#   .tools/rules/cen-1.3.16/{cii,ubl}/   CEN EN 16931 validation artefacts 1.3.16 (EUPL-1.2), via eng/fetch-cen-rules.sh
#   .tools/oracle/xr-testsuite/          XRechnung test suite 2026-08-31 (Apache-2.0)
#   .tools/corpora/<corpus>/             cii-/ubl-xr-testsuite, cii-/ubl-xr-mutants, cii-/ubl-cen-examples
#                                        (built by eng/oracle/corpora.py fetched)
# Every download is checked against the SHA-256 pinned here or in eng/fetch-cen-rules.sh. Running it again only
# rebuilds the corpora. The oracle tools themselves come from eng/oracle/fetch-oracles.sh.
#
# Usage: eng/fetch-test-inputs.sh
# Needs curl, unzip and python3.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
tools="$root/.tools"
testsuite_url=https://github.com/itplr-kosit/xrechnung-testsuite/releases/download/v2026-08-31/xrechnung-3.0.2-testsuite-2026-08-31.zip
testsuite_sha256=1e81ef7563e0fa04c0e0b0631318a7e0843a3c0beb57d83ef95ac0c4a095e3d7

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

sh "$root/eng/fetch-cen-rules.sh" "$tools/rules/cen-1.3.16"
fetch_zip "XRechnung test suite 2026-08-31" "$testsuite_url" "$testsuite_sha256" "$tools/oracle/xr-testsuite"

echo "Building the fetched corpora in $tools/corpora"
python3 -I "$root/eng/oracle/corpora.py" fetched
