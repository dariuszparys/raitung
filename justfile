# List the available recipes
default:
    @just --list

# Build the solution (library, tests, samples); warnings are errors
build:
    dotnet build Raitung.slnx

# Run the tests
test:
    python3 -I -B -m unittest discover -s eng
    dotnet test --solution Raitung.slnx

# Measure cold and warm invoice processing and save the raw samples in artifacts/benchmarks
benchmark: fetch-cen-rules
    dotnet build benchmarks -c Release
    python3 -I eng/benchmark.py

# Check deterministic invoice processing and retained managed memory across parallel requests
stress: fetch-cen-rules
    dotnet run --project benchmarks -c Release -- stress

# Publish the sample app with Native AOT and run it: writes the XML, a hybrid PDF and an XRechnung in UBL (fails on any
# AOT or trimming warning); checks XRechnung and Peppol Billing when their rules are present in .tools
publish-sample $RAITUNG_PEPPOL_RELEASE="3.0.22":
    dotnet publish samples/Raitung.Samples.Aot -c Release -o samples/Raitung.Samples.Aot/bin/publish -p:TreatWarningsAsErrors=true
    RAITUNG_CEN_RULES="$([ -d .tools/rules/cen-1.3.16 ] && echo .tools/rules/cen-1.3.16)" RAITUNG_PEPPOL_RULES="$([ -d ".tools/rules/peppol-$RAITUNG_PEPPOL_RELEASE" ] && echo ".tools/rules/peppol-$RAITUNG_PEPPOL_RELEASE")" ./samples/Raitung.Samples.Aot/bin/publish/Raitung.Samples.Aot eng/out/aot-sample.xml eng/out/aot-sample.pdf

# Validate the generated sample invoices with Mustang in Docker (run publish-sample first to include the AOT sample)
mustang:
    ./eng/mustang-validate.sh

# Conformance gate: every hybrid PDF must pass veraPDF (PDF/A-3b) and Mustang, every negative probe must fail (Docker)
conformance:
    ./eng/conformance-gate.sh

# Pack the NuGet packages into artifacts/packages
pack:
    dotnet pack Raitung.slnx -c Release -o artifacts/packages
    python3 -I eng/test_packages.py artifacts/packages

# Pack and compare incoming invoices under JIT and offline Native AOT (Linux with Docker or macOS)
qualify-documents: fetch-test-inputs pack
    python3 -I -B eng/qualify_documents.py artifacts/packages --isolated

# Test packed hybrids under offline JIT and Native AOT with both Mustang releases, veraPDF and Poppler
qualify-hybrids: pack
    python3 -I -B eng/qualify_hybrids.py artifacts/packages

# Download the CEN EN 16931 rules 1.3.16 (EUPL-1.2) into .tools/rules/cen-1.3.16; they must never be committed
fetch-cen-rules:
    sh eng/fetch-cen-rules.sh

# Download the two pinned UBL Schematron files for Peppol BIS Billing (3.0.22 or 3.1.0)
fetch-peppol-rules release="3.0.22":
    sh eng/fetch-peppol-rules.sh --release {{quote(release)}}

# Download the test inputs that are not checked in (CEN rules, Factur-X 1.10 rules, XRechnung test suite, hybrid PDF samples) and build the fetched corpora
fetch-test-inputs:
    sh eng/fetch-test-inputs.sh

# Rewrite tests/Raitung.Pdf.Tests/Expected/hybrid-samples.tsv after an intended change of the PDF consistency check
# (needs the hybrid samples from just fetch-test-inputs)
update-hybrid-samples:
    RAITUNG_UPDATE_HYBRID_SAMPLES=1 dotnet run --project tests/Raitung.Pdf.Tests -- -class Raitung.Pdf.Tests.HybridSampleCorpusTests

# Import the official ZUGFeRD 2.6 / Factur-X 1.10 example invoices from the package downloaded from FeRD
# (ZUGFeRD_2.6.0_DE.zip or ZUGFeRD_2.6.0_EN.zip) into .tools/corpora/factur-x-1.10-examples; they must never be committed
import-factur-x-examples package:
    python3 -I eng/factur_x_examples.py import ferd {{quote(package)}}

# Import the French Factur-X 1.10 example invoices from the package downloaded from FNFE-MPE (the zip file or the
# unpacked folder "5. FACTUR-X 1.10 - FR Examples all Profiles") into .tools/corpora/factur-x-1.10-fr-examples; they
# must never be committed
import-factur-x-fr-examples package:
    python3 -I eng/factur_x_examples.py import fnfe {{quote(package)}}

# Rewrite tests/Raitung.Documents.Tests/Expected/factur-x-1.10-examples.tsv and factur-x-1.10-fr-examples.tsv after an
# intended change of a reader or validator (needs just fetch-test-inputs; rewrites the table of each imported corpus)
update-factur-x-examples:
    RAITUNG_UPDATE_FACTUR_X_EXAMPLES=1 dotnet run --project tests/Raitung.Documents.Tests -- -class Raitung.Documents.Tests.FacturX110ExampleCorpusTests

# Download the oracle tools and rules (KoSIT, Mustang, XRechnung and Peppol) into .tools/
fetch-oracles:
    sh eng/oracle/fetch-oracles.sh

# Run the oracles (Saxon in the KoSIT validator, Mustang) in Docker and rewrite the expectations; optional: corpora
oracle-refresh *corpora:
    sh eng/oracle/refresh.sh {{corpora}}

# Rewrite the corpora of written samples (tests/oracle/corpora/*-generated) after a writer change; then refresh their
# expectations with: just oracle-refresh cii-generated cii-generated-facturx-1.10 ubl-generated cii-facturx-1.10-pricing
update-generated-corpora:
    RAITUNG_UPDATE_CORPORA=1 dotnet run --project tests/Raitung.Ubl.Tests -- -class Raitung.Ubl.Tests.GeneratedCorpusTests

# The totals model covers BR-CO-10 to BR-CO-17. A seed repeats a run.
# Prove the Dafny model of the invoice totals and compare the calculator with new cases from it
totals-reference seed="" count="20000":
    sh eng/totals-reference.sh compare {{quote(seed)}} {{quote(count)}}

# Rewrite tests/reference/invoice-totals.txt after a change of the Dafny model
update-totals-reference:
    sh eng/totals-reference.sh update

# Regenerate the bundled code lists from the Factur-X code list database
codelists:
    python3 -I eng/extract-codelists.py

# PDF feasibility spike: create carriers, embed the invoice XML, validate with veraPDF and Mustang
spike-pdf:
    ./spike/pdf/run.sh

# AOT feasibility check: XSD validation and the PDF spike under Native AOT (run spike-pdf first)
spike-aot:
    ./spike/aot/run.sh
