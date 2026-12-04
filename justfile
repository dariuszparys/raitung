# List the available recipes
default:
    @just --list

# Build the solution (library, tests, samples); warnings are errors
build:
    dotnet build Rechnungswerk.slnx

# Run the tests
test:
    python3 -I eng/test_conformance_summary.py
    dotnet test --solution Rechnungswerk.slnx

# Publish the sample app with Native AOT and run it: writes the XML, a hybrid PDF and an XRechnung in UBL (fails on any
# AOT or trimming warning); with the CEN rules in .tools (just fetch-cen-rules) the XRechnung must be valid
publish-sample:
    dotnet publish samples/Rechnungswerk.Samples.Aot -c Release -o samples/Rechnungswerk.Samples.Aot/bin/publish -p:TreatWarningsAsErrors=true
    RECHNUNGSWERK_CEN_RULES="$([ -d .tools/rules/cen-1.3.16 ] && echo .tools/rules/cen-1.3.16)" ./samples/Rechnungswerk.Samples.Aot/bin/publish/Rechnungswerk.Samples.Aot eng/out/aot-sample.xml eng/out/aot-sample.pdf

# Validate the generated sample invoices with Mustang in Docker (run publish-sample first to include the AOT sample)
mustang:
    ./eng/mustang-validate.sh

# Conformance gate: every hybrid PDF must pass veraPDF (PDF/A-3b) and Mustang, every negative probe must fail (Docker)
conformance:
    ./eng/conformance-gate.sh

# Pack the NuGet packages into artifacts/packages
pack:
    dotnet pack Rechnungswerk.slnx -c Release -o artifacts/packages
    python3 -I eng/test_packages.py artifacts/packages

# Download the CEN EN 16931 rules 1.3.16 (EUPL-1.2) into .tools/rules/cen-1.3.16; they must never be committed
fetch-cen-rules:
    sh eng/fetch-cen-rules.sh

# Download the test inputs that are not checked in (CEN rules, XRechnung test suite) and build the fetched corpora
fetch-test-inputs:
    sh eng/fetch-test-inputs.sh

# Download the oracle tools (KoSIT validator and configuration, Mustang, XRechnung Schematron) into .tools/oracle
fetch-oracles:
    sh eng/oracle/fetch-oracles.sh

# Run the oracles (Saxon in the KoSIT validator, Mustang) in Docker and rewrite the expectations; optional: corpora
oracle-refresh *corpora:
    sh eng/oracle/refresh.sh {{corpora}}

# Rewrite the corpora of written samples (tests/oracle/corpora/*-generated) after a writer change; then refresh their
# expectations with: just oracle-refresh cii-generated ubl-generated
update-generated-corpora:
    RECHNUNGSWERK_UPDATE_CORPORA=1 dotnet run --project tests/Rechnungswerk.Ubl.Tests -- -class Rechnungswerk.Ubl.Tests.GeneratedCorpusTests

# Regenerate the bundled code lists from the Factur-X code list database
codelists:
    python3 -I eng/extract-codelists.py

# PDF feasibility spike: create carriers, embed the invoice XML, validate with veraPDF and Mustang
spike-pdf:
    ./spike/pdf/run.sh

# AOT feasibility check: XSD validation and the PDF spike under Native AOT (run spike-pdf first)
spike-aot:
    ./spike/aot/run.sh
