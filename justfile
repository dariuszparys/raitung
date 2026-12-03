# List the available recipes
default:
    @just --list

# Build the solution (library, tests, samples); warnings are errors
build:
    dotnet build Rechnungswerk.slnx

# Run the tests
test:
    dotnet test --solution Rechnungswerk.slnx

# Publish the sample app with Native AOT and run it (fails on any AOT or trimming warning)
publish-sample:
    dotnet publish samples/Rechnungswerk.Samples.Aot -c Release -o samples/Rechnungswerk.Samples.Aot/bin/publish -p:TreatWarningsAsErrors=true
    ./samples/Rechnungswerk.Samples.Aot/bin/publish/Rechnungswerk.Samples.Aot eng/out/aot-sample.xml

# Validate the generated sample invoices with Mustang in Docker (run publish-sample first to include the AOT sample)
mustang:
    ./eng/mustang-validate.sh

# Regenerate the bundled code lists from the Factur-X code list database
codelists:
    python3 -I eng/extract-codelists.py

# PDF feasibility spike: create carriers, embed the invoice XML, validate with veraPDF and Mustang
spike-pdf:
    ./spike/pdf/run.sh

# AOT feasibility check: XSD validation and the PDF spike under Native AOT (run spike-pdf first)
spike-aot:
    ./spike/aot/run.sh
