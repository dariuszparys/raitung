# List the available recipes
default:
    @just --list

# Build the solution (library, tests, samples); warnings are errors
build:
    dotnet build Rechnungswerk.slnx

# Run the tests
test:
    dotnet test --solution Rechnungswerk.slnx

# Publish the sample app with Native AOT and run it: writes the XML and a hybrid PDF (fails on any AOT or trimming warning)
publish-sample:
    dotnet publish samples/Rechnungswerk.Samples.Aot -c Release -o samples/Rechnungswerk.Samples.Aot/bin/publish -p:TreatWarningsAsErrors=true
    ./samples/Rechnungswerk.Samples.Aot/bin/publish/Rechnungswerk.Samples.Aot eng/out/aot-sample.xml eng/out/aot-sample.pdf

# Validate the generated sample invoices with Mustang in Docker (run publish-sample first to include the AOT sample)
mustang:
    ./eng/mustang-validate.sh

# Conformance gate: every hybrid PDF must pass veraPDF (PDF/A-3b) and Mustang, every negative probe must fail (Docker)
conformance:
    ./eng/conformance-gate.sh

# Pack the NuGet packages into artifacts/packages
pack:
    dotnet pack Rechnungswerk.slnx -c Release -o artifacts/packages

# Regenerate the bundled code lists from the Factur-X code list database
codelists:
    python3 -I eng/extract-codelists.py

# PDF feasibility spike: create carriers, embed the invoice XML, validate with veraPDF and Mustang
spike-pdf:
    ./spike/pdf/run.sh

# AOT feasibility check: XSD validation and the PDF spike under Native AOT (run spike-pdf first)
spike-aot:
    ./spike/aot/run.sh
