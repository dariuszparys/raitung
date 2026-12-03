#!/bin/sh
# Downloads the oracles and the rule files to .tools/ (listed in .gitignore, never checked in).
# The CEN rules are licensed under EUPL-1.2 and therefore stay outside the repository.
# Versions are pinned: the KoSIT bundle 2026-08-31 runs CEN 1.3.16, not 1.3.17.
set -eu
cd "$(dirname "$0")/.."
T=.tools
mkdir -p $T/kosit/config $T/cen-1.3.16 $T/mustang/res $T/xr-schematron $T/xr-testsuite
G=https://github.com
curl -sSL -o $T/kosit/validator-1.6.3-standalone.jar $G/itplr-kosit/validator/releases/download/v1.6.3/validator-1.6.3-standalone.jar
curl -sSL -o $T/kosit/config.zip $G/itplr-kosit/validator-configuration-xrechnung/releases/download/v2026-08-31/xrechnung-3.0.2-validator-configuration-2026-08-31.zip
curl -sSL -o $T/cen-1.3.16/cii.zip $G/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.16/en16931-cii-1.3.16.zip
curl -sSL -o $T/mustang/Mustang-CLI-2.26.0.jar $G/ZUGFeRD/mustangproject/releases/download/core-2.26.0/Mustang-CLI-2.26.0.jar
curl -sSL -o $T/xr-schematron/xr.zip $G/itplr-kosit/xrechnung-schematron/releases/download/v2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip
curl -sSL -o $T/xr-testsuite/ts.zip $G/itplr-kosit/xrechnung-testsuite/releases/download/v2026-08-31/xrechnung-3.0.2-testsuite-2026-08-31.zip
(cd $T/xr-testsuite && unzip -q -o ts.zip)
(cd $T/kosit/config && unzip -q -o ../config.zip)
(cd $T/cen-1.3.16 && unzip -q -o cii.zip)
(cd $T/xr-schematron && unzip -q -o xr.zip)
# FeRD profile rules 1.09.2 exactly as Mustang 2.26.0 runs them (the state on master differs).
(cd $T/mustang/res && unzip -q -o ../Mustang-CLI-2.26.0.jar 'schematron/ZF_250/*' 'xslt/ZF_250/*' 'xslt/en16931schematron/*' 'schema/ZF_250/*')
docker pull -q eclipse-temurin:21-jre
echo "Tools are in $T/"
