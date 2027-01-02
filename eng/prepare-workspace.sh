#!/usr/bin/env bash
# Explicit two-checkout smoke test. Each repository builds with its own normal dependencies.
set -euo pipefail

if [[ $# != 1 || ! -f "$1/Blattkern.slnx" ]]; then
    echo "Usage: bash eng/prepare-workspace.sh <Blattkern checkout>" >&2
    exit 2
fi
blattkern=$(cd "$1" && pwd -P)
raitung=$(cd "$(dirname "$0")/.." && pwd -P)
for tool in git dotnet just python3 curl unzip qpdf pdfdetach pdftoppm pdftotext pdffonts fc-match clang node; do
    command -v "$tool" >/dev/null || { echo "Missing tool: $tool" >&2; exit 1; }
done
# Run the checkout's actual recipes. MSBuild treats environment property names case-insensitively.
shopt -s nocasematch
while IFS= read -r name; do
    case "$name" in
        JUST_*|RAITUNG_*|BaseIntermediateOutputPath|IntermediateOutputPath|MSBuildProjectExtensionsPath|\
        ProjectAssetsFile|BaseOutputPath|OutputPath|OutDir|ArtifactsPath|PackageOutputPath|PublishDir|\
        PublishUrl|TestResultsDirectory) unset "$name" ;;
    esac
done < <(compgen -e)
shopt -u nocasematch
sdk=$(sed -n "s/^  DOTNET_VERSION: '\([^']*\)'$/\1/p" "$blattkern/.github/workflows/ci.yml")
for root in "$blattkern" "$raitung"; do
    (
        cd "$root"
        git status --short --branch
        git rev-parse HEAD
        actual=$(dotnet --version)
        echo "SDK $actual"
        [[ "$actual" == "$sdk" ]] || { echo "Expected the Blattkern CI SDK ($sdk) in both roots" >&2; exit 1; }
    )
done
(
    cd "$blattkern"
    dotnet restore Blattkern.slnx
    dotnet build Blattkern.slnx -c Release --no-restore
    dotnet run --project tests/ReaderChecks -c Release --no-build -- fixtures
    dotnet run --project tests/WriterChecks -c Release --no-build -- fixtures
    dotnet run --project tests/CorpusChecks -c Release --no-build -- fixtures/corpus
)
cd "$raitung"
just fetch-test-inputs
sh eng/oracle/fetch-oracles.sh --mustang-only
# The standalone conformance and Mustang gates use a different ignored cache.
jar=Mustang-CLI-2.26.0.jar
mkdir -p eng/.tools
if [[ ! -e "eng/.tools/$jar" && ! -L "eng/.tools/$jar" ]]; then
    cp ".tools/oracle/mustang/$jar" "eng/.tools/$jar"
fi
cmp ".tools/oracle/mustang/$jar" "eng/.tools/$jar"
dotnet restore Raitung.slnx
just build
just test
if ! docker info --format '{{.ServerVersion}}'; then
    echo "Docker unavailable. External conformance still needs a Docker worker." >&2
fi
echo "Source smoke checks completed. Packed consumers, AOT and conformance are separate checks."
