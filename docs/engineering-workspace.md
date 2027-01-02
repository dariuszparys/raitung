# Working with Raitung and Blattkern

## Choose the owner

Raitung serves .NET applications that receive, create, convert or validate electronic invoices.
Start from [the package map](../AGENTS.md#project) and [design decisions](decisions.md).
Use [the fidelity guide](invoice-fidelity.md) before writing a conversion. Opening a document,
recovering the original XML, representing its meaning, checking schemas and business rules,
and proving PDF/A conformance are separate outcomes. A model round trip can lose information.
Keep the original bytes and report the unsupported part.

Only Raitung.Pdf and Raitung.Pdf.Rendering reference Blattkern directly. The first owns invoice
selection, XMP policy and repair permissions. The second owns layout. Raitung.Documents opens
inputs without the validation engine. Raitung.Validation.Pdf connects PDF extraction to validation.
[Package tests](../eng/test_packages.py) enforce these edges. Keep invoice concepts out of the
[standalone PDF API](https://github.com/dariuszparys/blattkern/blob/main/docs/TECHNICAL-SPEC.md).
Use [supported scenarios](standards-compatibility.md) and [upstream artifacts](validation-rule-sources.md)
to distinguish the release a caller requested from the defaults. Never infer a Factur-X release
from a shared identifier.

## Prepare a reusable worker

Use two separate checkouts. In Codex Cloud settings create a private environment, select
`dariuszparys/raitung` and `dariuszparys/blattkern` on their default branches, and give them
distinct mounts. For an explicit revision, check out that commit in an isolated task first.
In a new joint chat start with this instruction.

> Locate the roots containing Raitung.slnx and Blattkern.slnx. Read both AGENTS.md files and any
> nearer instructions before editing. Record both SHAs and working changes. Follow each root's
> skills for its files. Run an engine comparison only for a stated dependency need.

Use an Ubuntu 24.04 x64 worker with Bash, Git, Python 3.10+, just (tested with 1.57.0), curl, unzip, SHA-256 tools,
clang, zlib1g-dev, qpdf, poppler-utils, fontconfig (for Blattkern's `fc-match` check),
Node.js (for the WebAssembly checks, tested with 22) and a working Docker daemon. Use trusted OS packages.
Install the SDK pinned by Blattkern's CI (10.0.403 at this writing) using a verified
[Microsoft distribution](https://learn.microsoft.com/dotnet/core/install/linux-scripted-manual).
Make that SDK active in both checkouts. Raitung's [global.json](../global.json) selects the
latest compatible .NET 10 feature band and Microsoft.Testing.Platform. No global .NET tools
or additional package feeds are required. Preserve the host's certificate verification.

Check that the setup files are present in the selected revisions before saving an environment.
Local changes in a desktop worktree do not follow a GitHub checkout. In the setup chat, run
from Raitung with `BLATTKERN_ROOT` set to the other checkout.
The script verifies the SDK in both roots, restores each solution, exercises the PDF APIs and
corpus, verifies invoice fixtures and Mustang JARs, and runs the normal Raitung build and tests.
Setup and integration ignore inherited `JUST_*` settings and MSBuild output path overrides so the
recipes run in the intended checkout.
It seeds the standalone validators' ignored cache from the verified Mustang download and stops
if an existing copy differs.
It reports Docker availability separately. Inspect all skips.

```bash
bash eng/prepare-workspace.sh "$BLATTKERN_ROOT"
```

- Allow read access to these two repositories and HTTPS to `api.nuget.org` for restore.
  The pinned fixture scripts also use `github.com`, `release-assets.githubusercontent.com`,
  `raw.githubusercontent.com` and `codeload.github.com` for public release assets and archives.
  If repository restrictions block them, provision approved inputs in setup or run the connected
  gates on a suitable worker. Never bypass the policy with a personal token.
- For Docker checks prefetch the exact veraPDF digest in Blattkern's `tests/handoff_conformance.py`,
  plus `verapdf/cli:latest`, `eclipse-temurin:21-jre`, `mcr.microsoft.com/dotnet/runtime:10.0-noble`
  and `mcr.microsoft.com/dotnet/runtime-deps:10.0-noble` from the configured registries.
  Record resolved digests, including floating tags. Confirm offline containers and read-only mounts
  work. Leave unavailable host or sandbox checks to their existing CI jobs and report the gap.
- For optional local CEN oracle results run `just fetch-oracles` and
  `just oracle-refresh cii-cen-examples ubl-cen-examples`. Follow [contribution rules](../CONTRIBUTING.md#what-must-not-be-committed)
  for downloaded data. Use a private worker, synthetic or redistributable fixtures and no production
  secrets. Keep restricted examples out of shared snapshots and Git.
- Review settings and files. In the setup editor apply changes to the setup chat, run the checks,
  then choose **Save for future chats**. After publication, start a fresh chat using that environment.
  Recheck both revisions, selected SDK, Docker availability and the same smoke command. A saved
  configuration alone does not establish a working restore.

## Compare a specific engine

Follow the [upgrade criteria](versioning.md#pdf-engine-upgrades). For dependent work check the PDF
operation first. Use the [integration skill](../.agents/skills/verify-integration/SKILL.md) with
a full trusted Blattkern commit and Raitung HEAD. The command needs the fixture and NuGet endpoints
**during the run** because it creates fresh caches and checkouts. It uses a separate package source
for the exact engine. It clears inherited NuGet fallback folders and checks the restored local
package hashes, including transitive Raitung dependencies. It leaves validator reports and hashes under ignored
`artifacts/integration/` when available. Capture the console log as well. Temporary pins, packages,
clones and caches are discarded. Do not copy their configuration into either repository.

Use ordinary verification with the central version range to check the published dependency. For an adoption
decision, requalify the published artifact in a clean environment with only the intended NuGet source,
record the downloaded archive digest and verify the resolved version. A source build or rebuilt tag
cannot attest to the bytes published by NuGet.

## Review and merge evidence

1. Record the base and head SHAs, relevant acceptance cases and local edits. Use the owning root's
   verify skill and request an independent review of the diff. Follow [SECURITY.md](../SECURITY.md).
2. Inspect the PR's current head and checks. With read access, use `gh pr view NUMBER --json headRefOid,baseRefName,statusCheckRollup,reviewDecision`
   and `gh pr checks NUMBER --required`. Query both `gh api repos/OWNER/REPO/rules/branches/BASE`
   and `gh api repos/OWNER/REPO/branches/BASE/protection`. A 404 on classic protection does not rule
   out a ruleset. Mark inaccessible or ambiguous requirements unknown. Distinguish skipped jobs,
   PR merge simulations and checks on the actual head.
3. Reproduce substantive findings, fix them and rerun affected checks. Refresh the review and CI evidence
   after every new head. Automated Codex review supplements required approvals and tests. Confirm
   the current head again before any authorized merge. Keep publication a separate decision.

[Optional maintenance prompts](maintenance.md) describe bounded checks without enabling schedules.
