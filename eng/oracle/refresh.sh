#!/bin/sh
# Runs the oracles in Docker over the test corpora and writes one expectation file per corpus:
#   tests/oracle/expected/<corpus>.tsv    committed corpora and the Apache-2.0 fetched ones (*-xr-testsuite, *-xr-mutants)
#   .tools/oracle/expected/<corpus>.tsv   *-cen-examples and peppol-examples* (upstream inputs)
# A refresh with unchanged inputs and tools leaves the files byte-identical (the date line is kept then).
#
# Usage: eng/oracle/refresh.sh [--jobs N] [--no-mustang] [corpus...]
#   corpus: cii-testdata cii-random ubl-testdata ubl-random cii-generated ubl-generated cii-xr-testsuite
#           ubl-xr-testsuite cii-xr-mutants ubl-xr-mutants cii-cen-examples ubl-cen-examples peppol-billing peppol-examples
#           peppol-billing-3.1.0 peppol-examples-3.1.0 cii-facturx-1.10 cii-facturx-1.10-receipt
#           cii-testdata-facturx-1.10 cii-random-facturx-1.10 cii-generated-facturx-1.10
#           (default: all whose inputs exist)
#   --no-mustang skips the cross-check. Corpora requiring Mustang verdicts are skipped by default
#   and rejected if named explicitly.
#
# Before: eng/oracle/fetch-oracles.sh (oracle tools) and eng/fetch-test-inputs.sh (fetched corpora).
# The committed corpora are regenerated with: python3 -I eng/oracle/corpora.py committed
# (cii-generated and ubl-generated: RAITUNG_UPDATE_CORPORA=1 dotnet test, see GeneratedCorpusTests).
# Prints a summary per corpus, including the Mustang cross-check of the rule sets ferd-* (Mustang 2.26.0) and
# ferd-1.10-* (Mustang 2.27.0); exits non-zero on an infrastructure failure. Raw oracle output stays in .tools/oracle/work/. Needs Docker and python3.
set -eu
exec python3 -I "$(dirname "$0")/refresh.py" "$@"
