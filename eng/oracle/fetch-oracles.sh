#!/bin/sh
# Downloads the oracle tools for eng/oracle/refresh.sh into the git-ignored .tools/oracle/ of the repository:
#   kosit/validator-1.6.3-standalone.jar   KoSIT validator 1.6.3 (contains Saxon-HE 12.8)
#   kosit/config/                          KoSIT configuration XRechnung 3.0.2, 2026-08-31 (CEN 1.3.16 + XRechnung XSLT)
#   mustang/Mustang-CLI-2.26.0.jar         Mustang-CLI 2.26.0
#   mustang/res/                           the FeRD rules (Factur-X 1.09.2) exactly as Mustang 2.26.0 runs them
#   mustang/Mustang-CLI-2.27.0.jar         Mustang-CLI 2.27.0
#   mustang/res-2.27.0/                    the FeRD rules (Factur-X 1.10) exactly as Mustang 2.27.0 runs them
#   xr-schematron/                         XRechnung Schematron 2.6.0 (the sources of the XRechnung XSLT)
# It also fetches the paired Peppol UBL rules into .tools/rules/ and pulls the Docker image eclipse-temurin:21-jre.
# The downloaded tools and rules are checked against their pinned SHA-256 digests.
# Running it again skips what is already present and verified.
#
# Usage: eng/oracle/fetch-oracles.sh [--mustang-only]
# --mustang-only verifies just the two JARs needed by the packed hybrid consumer.
# Needs curl, unzip and Docker.
set -eu

root=$(cd "$(dirname "$0")/../.." && pwd)
oracle="$root/.tools/oracle"
gh=https://github.com
kosit_jar_url=$gh/itplr-kosit/validator/releases/download/v1.6.3/validator-1.6.3-standalone.jar
kosit_jar_sha256=799e64befca97d4080e03608c80b85dd5a5ecc5f4ae4f35d1116ec2855b9a7c9
kosit_config_url=$gh/itplr-kosit/validator-configuration-xrechnung/releases/download/v2026-08-31/xrechnung-3.0.2-validator-configuration-2026-08-31.zip
kosit_config_sha256=2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8
mustang_url=$gh/ZUGFeRD/mustangproject/releases/download/core-2.26.0/Mustang-CLI-2.26.0.jar
mustang_sha256=42d7868cb68264874a7b8cab4c3587b03b23ccc7cd72373da917f66758bb9736
mustang_110_url=$gh/ZUGFeRD/mustangproject/releases/download/core-2.27.0/Mustang-CLI-2.27.0.jar
mustang_110_sha256=731ec37f62048202ca28b0d05c4e66ec96363acd547ae0c39fec1d979a83bb70
xr_schematron_url=$gh/itplr-kosit/xrechnung-schematron/releases/download/v2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip
xr_schematron_sha256=ca5e07afd04e72cd283d581590ffff3a15f4aac9d2f40c993345d78e67ea22b4
image=eclipse-temurin:21-jre

sha256_of() {
  if command -v sha256sum > /dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

# download <label> <url> <sha256> <file>: downloads to a temporary name, verifies, then moves into place.
download() {
  label=$1 url=$2 expected=$3 file=$4
  if [ -f "$file" ] && [ "$(sha256_of "$file")" = "$expected" ]; then
    echo "$label: present in $file (sha256 $expected)"
    return 0
  fi
  mkdir -p "$(dirname "$file")"
  echo "$label: downloading $url"
  if ! curl -fsSL --retry 3 -o "$file.part" "$url"; then
    rm -f "$file.part"
    echo "$label: download failed" >&2
    exit 1
  fi
  actual=$(sha256_of "$file.part")
  if [ "$actual" != "$expected" ]; then
    rm -f "$file.part"
    echo "$label: SHA-256 mismatch: expected $expected, got $actual" >&2
    exit 1
  fi
  mv "$file.part" "$file"
  echo "$label: verified (sha256 $expected)"
}

# unpack <label> <archive> <sha256 of the archive> <destination directory> [paths in the archive...]
unpack() {
  label=$1 archive=$2 expected=$3 dest=$4
  shift 4
  if [ -f "$dest/.sha256" ] && [ "$(cat "$dest/.sha256")" = "$expected" ]; then
    echo "$label: unpacked in $dest"
    return 0
  fi
  parent=$(dirname "$dest")
  mkdir -p "$parent"
  work=$(mktemp -d "$parent/.unpack.XXXXXX")
  unzip -q "$archive" "$@" -d "$work"
  echo "$expected" > "$work/.sha256"
  rm -rf "$dest"
  mv "$work" "$dest"
  echo "$label: unpacked to $dest"
}

download "Mustang-CLI 2.26.0" "$mustang_url" "$mustang_sha256" "$oracle/mustang/Mustang-CLI-2.26.0.jar"
download "Mustang-CLI 2.27.0" "$mustang_110_url" "$mustang_110_sha256" "$oracle/mustang/Mustang-CLI-2.27.0.jar"
if [ "${1:-}" = "--mustang-only" ]; then
  exit 0
fi

download "KoSIT validator 1.6.3" "$kosit_jar_url" "$kosit_jar_sha256" "$oracle/kosit/validator-1.6.3-standalone.jar"
download "KoSIT configuration 2026-08-31" "$kosit_config_url" "$kosit_config_sha256" "$oracle/downloads/kosit-config.zip"
unpack "KoSIT configuration 2026-08-31" "$oracle/downloads/kosit-config.zip" "$kosit_config_sha256" "$oracle/kosit/config"
# FeRD profile rules 1.09.2 exactly as Mustang 2.26.0 runs them (the state on the Mustang master branch differs).
unpack "Mustang-CLI 2.26.0 resources" "$oracle/mustang/Mustang-CLI-2.26.0.jar" "$mustang_sha256" "$oracle/mustang/res" \
  'schematron/ZF_250/*' 'xslt/ZF_250/*' 'xslt/en16931schematron/*' 'schema/ZF_250/*'
# Mustang 2.27.0 holds the Factur-X 1.10 rules only, so 2.26.0 stays the reference for 1.09.2.
unpack "Mustang-CLI 2.27.0 resources" "$oracle/mustang/Mustang-CLI-2.27.0.jar" "$mustang_110_sha256" "$oracle/mustang/res-2.27.0" \
  'schematron/ZF_260/*' 'xslt/ZF_260/*' 'schema/ZF_260/*'
download "XRechnung Schematron 2.6.0" "$xr_schematron_url" "$xr_schematron_sha256" "$oracle/downloads/xr-schematron.zip"
unpack "XRechnung Schematron 2.6.0" "$oracle/downloads/xr-schematron.zip" "$xr_schematron_sha256" "$oracle/xr-schematron"
sh "$root/eng/fetch-peppol-rules.sh" --release 3.0.22
sh "$root/eng/fetch-peppol-rules.sh" --release 3.1.0

echo "Docker image $image"
docker pull -q "$image"
echo "Oracle tools are in $oracle"
