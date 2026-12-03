#!/bin/sh
# Broad comparison over four more file sets. Inputs and results are under out/ (not versioned):
#   cen-examples    the 15 CII examples from the CEN package 1.3.16
#   xr-testsuite    the 41 CII instances of the XRechnung test suite 2026-08-31
#   random          150 random invoices from testdata/random_invoices.py
#   xr-mutants      11 deliberately changed versions of one test suite instance from testdata/mutants.py
# Usage: oracle/corpora.sh    (about ten minutes; the sets run side by side)
set -eu
cd "$(dirname "$0")/.."
E=out/input
rm -rf $E
mkdir -p $E/cen-examples $E/xr-testsuite
cp .tools/cen-1.3.16/examples/*.xml $E/cen-examples/
grep -rl 'CrossIndustryInvoice' .tools/xr-testsuite/instances | while read -r f; do cp "$f" $E/xr-testsuite/; done
python3 testdata/random_invoices.py $E/random 150
python3 testdata/mutants.py $E/xr-testsuite $E/xr-mutants
for set in cen-examples xr-testsuite random xr-mutants; do
  oracle/oracle.sh $set $E/$set > out/oracle-$set.log 2>&1 &
done
wait
dotnet build -v q SchematronSpike > /dev/null
for set in cen-examples xr-testsuite random xr-mutants; do
  dotnet SchematronSpike/bin/Debug/net10.0/schematron-spike.dll compare $set $E/$set > out/compare-$set.log 2>&1 || true
  tail -1 out/compare-$set.log
done
