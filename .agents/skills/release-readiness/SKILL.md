---
name: release-readiness
description: Check a Raitung release candidate, version groups, package contents, API baselines and CI evidence without publishing.
---

Read CONTRIBUTING.md, docs/versioning.md and .github/workflows/release.yml. Record the exact SHA,
dirty state and proposed tag. Verify the evaluated core Version, both suffixes, the previous stable tag
in the same major and src/Directory.Build.props. Review changes for existing callers and required notices.
In a fresh checkout with test inputs run the source checks in .agents/skills/verify/SKILL.md once,
then the CI Release build and test commands. Use the same checkout and normal pin for the following checks.

```bash
(
    set -eu
    for name in "${!JUST_@}"; do unset "$name"; done
    just stress
    just pack
    python3 -I -B eng/qualify_documents.py artifacts/packages --isolated
    python3 -I -B eng/qualify_hybrids.py artifacts/packages
    python3 -I -B eng/qualify_renderer.py artifacts/packages artifacts/rendered --aot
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

The hybrid check verifies both Mustang JARs before the copy. If the destination already exists,
compare it with the verified JAR and stop on a mismatch. Check symbols, archive digests and repository
commits for all eight packages alongside eng/test_packages.py.
Inspect the actual tag CI, Linux packages, Windows and Linux test jobs, offline document and hybrid
consumers, three renderer hosts, cross-host byte comparison and conformance including the sample.
Compare the version, file counts and validator versions under "Checked against the reference validators"
in README.md with tests/oracle/expected/ and the conformance output of the candidate, and report differences.
Distinguish local evidence from hosted and published-package evidence. Record skips, unknown rules,
pending approvals or missing jobs. Do not tag, dispatch, merge, approve, push or publish.
