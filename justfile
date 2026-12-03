# List the available recipes
default:
    @just --list

# PDF feasibility spike: create carriers, embed the invoice XML, validate with veraPDF and Mustang
spike-pdf:
    ./spike/pdf/run.sh

# AOT feasibility check: XSD validation and the PDF spike under Native AOT (run spike-pdf first)
spike-aot:
    ./spike/aot/run.sh
