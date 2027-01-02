---
name: release-readiness
description: Check a Raitung release candidate, version groups, package contents, API baselines and CI evidence without publishing.
---

Read CONTRIBUTING.md, docs/versioning.md and .github/workflows/release.yml. Record the exact SHA,
dirty state and proposed tag. Verify the evaluated core Version, both suffixes, the previous stable tag
in the same major and src/Directory.Build.props. Review changes for existing callers and required notices.
In a fresh checkout with test inputs run the source checks in .agents/skills/verify/SKILL.md once,
then the CI Release build and test commands. Use the same checkout and the tested Blattkern version for the following checks.

```bash
(
    set -eu
    for name in "${!JUST_@}"; do unset "$name"; done
    just stress
    just pack
    python3 -I -B eng/qualify_documents.py artifacts/packages --isolated
    python3 -I -B eng/qualify_hybrids.py artifacts/packages
    python3 -I -B eng/qualify_renderer.py artifacts/packages artifacts/rendered --aot --browser
    just publish-sample
    test -x samples/Raitung.Samples.Aot/bin/publish/Raitung.Samples.Aot
    mkdir -p eng/.tools
    jar=Mustang-CLI-2.26.0.jar
    if [[ ! -e "eng/.tools/$jar" && ! -L "eng/.tools/$jar" ]]; then
        cp ".tools/oracle/mustang/$jar" "eng/.tools/$jar"
    fi
    cmp ".tools/oracle/mustang/$jar" "eng/.tools/$jar"
    bash eng/conformance-gate.sh artifacts/rendered
)
```

Then repeat the packed consumers on .NET 11. This needs the .NET 10 and .NET 11 SDKs in one directory. Without them,
report the gap and rely on CI.

```bash
python3 -I -B eng/qualify_documents.py artifacts/packages --isolated --framework net11.0 &&
    python3 -I -B eng/qualify_renderer.py artifacts/packages artifacts/rendered-net11.0 --aot --framework net11.0 &&
    cmp artifacts/rendered/SHA256SUMS artifacts/rendered-net11.0/SHA256SUMS
```

The hybrid check verifies both Mustang JARs before the copy. If the destination already exists,
compare it with the verified JAR and stop on a mismatch. Check symbols, archive digests and repository
commits for all eight packages alongside eng/test_packages.py.
Inspect the actual tag CI, Linux packages, Windows and Linux test jobs with their .NET 11 runs, offline document and
hybrid consumers, three renderer hosts, the byte comparison across hosts and .NET versions, and conformance including
the sample. The document and renderer consumers run on .NET 10 and .NET 11.
Compare the version, file counts and validator versions under "Checked against the reference validators"
in README.md with tests/oracle/expected/ and the conformance output of the candidate, and report differences.
Distinguish local evidence from hosted and published-package evidence. Record skips, unknown rules,
pending approvals or missing jobs. Do not tag, dispatch, merge, approve, push or publish.
