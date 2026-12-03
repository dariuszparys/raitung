#!/bin/sh
# Sends invoices through the oracles and stores their raw output under out/<set>/:
#   kosit/      validation report of the KoSIT validator 1.6.3 (schema + CEN rules, scenario from oracle/)
#   svrl-cen/   SVRL of the CEN rules: the same XSL from the KoSIT bundle, run directly with Saxon (gives flag and location)
#   mustang/    result of Mustang-CLI 2.26.0, --action validate
#   svrl-ferd/  SVRL of the FeRD profile rules EN16931: the XSLT from the Mustang JAR, run directly with Saxon
#   svrl-xr/    SVRL of the XRechnung rules (CII): the XSL from the KoSIT bundle, run directly with Saxon
#   kosit-xr/   validation report of the KoSIT validator with the official configuration (schema + CEN + XRechnung);
#               only applies to files with an XRechnung identifier, all others it rejects without running rules
# Usage: oracle/oracle.sh <set> <directory-with-xml>     e.g. oracle/oracle.sh testdata testdata
# Needs Docker and the tools from oracle/fetch.sh.
set -eu
cd "$(dirname "$0")/.."
SET="$1"
SOURCE="$2"
docker run --rm -e SET="$SET" -e SOURCE="$SOURCE" -v "$PWD":/w -w /w eclipse-temurin:21-jre sh -c '
  set -u
  K=.tools/kosit
  M=.tools/mustang
  O=out/$SET
  rm -rf "$O"
  mkdir -p "$O/kosit" "$O/kosit-xr" "$O/svrl-cen" "$O/svrl-ferd" "$O/svrl-xr" "$O/mustang"
  java -jar $K/validator-1.6.3-standalone.jar -s oracle/scenarios-en16931-cii.xml -r $K/config -o "$O/kosit" "$SOURCE"/*.xml > "$O/kosit/log.txt" 2>&1
  echo "KoSIT validator: exit code $?" >> "$O/kosit/log.txt"
  java -jar $K/validator-1.6.3-standalone.jar -s $K/config/scenarios.xml -r $K/config -o "$O/kosit-xr" "$SOURCE"/*.xml > "$O/kosit-xr/log.txt" 2>&1
  echo "KoSIT validator: exit code $?" >> "$O/kosit-xr/log.txt"
  for f in "$SOURCE"/*.xml; do
    n=$(basename "$f" .xml)
    java -cp $K/validator-1.6.3-standalone.jar net.sf.saxon.Transform -s:"$f" \
      -xsl:$K/config/resources/cii/16b/xsl/EN16931-CII-validation.xsl -o:"$O/svrl-cen/$n.svrl.xml" 2> "$O/svrl-cen/$n.errors.txt"
    java -cp $K/validator-1.6.3-standalone.jar net.sf.saxon.Transform -s:"$f" \
      -xsl:$M/res/xslt/ZF_250/FACTUR-X_EN16931.xslt -o:"$O/svrl-ferd/$n.svrl.xml" 2> "$O/svrl-ferd/$n.errors.txt"
    java -cp $K/validator-1.6.3-standalone.jar net.sf.saxon.Transform -s:"$f" \
      -xsl:$K/config/resources/xrechnung/3.0.2/xsl/XRechnung-CII-validation.xsl -o:"$O/svrl-xr/$n.svrl.xml" 2> "$O/svrl-xr/$n.errors.txt"
    java -jar $M/Mustang-CLI-2.26.0.jar --action validate --no-notices --source "$f" > "$O/mustang/$n.xml" 2> "$O/mustang/$n.errors.txt"
    echo "$n"
  done
  find "$O" -name "*.errors.txt" -size 0 -delete
'
