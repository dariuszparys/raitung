# Versioning and support

Only the latest published version receives bug and security fixes. Support for an older
version ends as soon as the next release ships, even for a patch.

## What can change when you upgrade?

Stable Raitung packages use `major.minor.patch` versions.

| Release | What can change |
| --- | --- |
| Patch | Bug and security fixes, including corrections to generated files and validation results. |
| Minor | Everything a patch can include, plus compatible additions such as new APIs, problem kinds and selectable rule sets. |
| Major | Breaking changes such as removing a public member, renaming a parameter or changing the meaning of an existing problem kind. |

Within a major version, existing public signatures and the documented meaning of results stay
compatible. Allow for new problem kinds when handling diagnostics. A fix can change which
problem Raitung reports or whether the same invoice passes the same rules.

Read the [release notes](https://github.com/dariuszparys/raitung/releases) before upgrading.
For releases after 1.5.0, **Changes for existing callers** lists changes that can affect your
results or states that there are none.

## How often does Raitung release?

- **Patch:** whenever a bug or security fix is ready. A patch contains no new features.
- **Minor:** at most about once a month. Finished features wait on `main` and ship together.
- **Major:** only when the maintainer explicitly decides on one. Until then, new APIs are added next to the old
  ones, which are marked `[Obsolete]` and keep working. Changes that can't be made this way wait for the next major version.

This means that a new feature can take a few weeks to reach NuGet.

## Reproduce an invoice or a verdict

Pin the Raitung packages you use to the same exact version. Within that version, `CiiWriter`
and `UblWriter` produce the same bytes for the same inputs and options. `HybridPdf` and
`InvoicePdfRenderer` do so too with the same version of Blattkern. For hybrid
PDFs, set `HybridPdfOptions.Timestamp` to a fixed value. It defaults to the current time.
Output bytes can change across releases, including patches.

### Choose the Blattkern version

The PDF packages use Blattkern, which has its own release cycle. Each Raitung release is tested with
one Blattkern version and accepts that one and its later patches, for example `[0.12.2, 0.13.0)`.
NuGet restores the tested version unless you ask for another:

| Your direct reference to Blattkern | Result |
| --- | --- |
| None | The tested version, unless another package needs a later patch. `Blattkern.TrustedLists` needs at least its own version of Blattkern, so choose one from the accepted range. |
| A later patch | That patch, without a warning. Raitung's checks have not run with it, and PDF bytes or diagnostics can differ. |
| The next minor version or later | That version with warning NU1608, or without a warning if it is a preview of the next minor version. This combination is not supported. |
| A version before the tested one | The restore fails with NU1605. |

Reference a later patch when you need a fix before the next Raitung release. To keep the tested
version in every restore, use a [lock file](https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files#locking-dependencies).
Even a patch update of Raitung can move the tested version. The release notes name it.
Raitung 2.1.0 and earlier accept only one exact version.

For validation, keep the same scenario, rule release and any rule files you supply.
For example, [the same invoice passes Peppol 3.0.22 and fails 3.1.0](standards-compatibility.md#what-changes-with-peppol-bis-billing-310).
The [standards compatibility table](standards-compatibility.md) lists which rules each release supports.
The default release can move to a newer one in a major version, so select the release explicitly to keep it.
We add upstream rules on a best-effort basis, with no fixed adoption deadline or retention period
for older rule sets. The wording of schema messages comes from .NET and can differ between .NET 10 and .NET 11,
so compare the status, rule and location of a finding instead of its text.

## PDF engine upgrades

Blattkern releases do not trigger Raitung releases. We can skip upstream versions, and callers who
need a later patch can [reference it directly](#choose-the-blattkern-version). Consider
an upgrade when a supported invoice is affected, a security fix applies, a feature needs it
or a maintainer requests an evaluation.

The [weekly NuGet job](../.github/dependabot.yml) skips routine Blattkern updates. Its explicit
[`target-branch`](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference#target-branch)
keeps the filter scoped to version updates. Vulnerability alerts and automatic security fixes
have separate repository settings. Qualify a security fix before changing the version.

1. Record the affected case and the result with the current version. Use a synthetic document
   or a redistributable fixture. For security reports follow [SECURITY.md](../SECURITY.md).
2. In an isolated checkout, change the central version range for both PDF packages together. It starts
   at the version you test and ends before the next minor version. Verify the resolved version in the
   packed consumer and compare the same inputs against the baseline.
   Running a released Raitung on a PDF produced by another engine tests file compatibility only.
3. Before adopting the change, run the [package and conformance checks](../AGENTS.md#commands),
   including pack, Native AOT and the hybrid gate. Check exact XML recovery, repeatable output,
   consistency verdicts and rendered pages. Review veraPDF and Mustang results separately.
   [The 1.5.2 qualification](blattkern-0.6.4.md) shows one comparison.

An experiment leaves the released dependency unchanged. Adopt the new version in a dedicated
Raitung change and describe the effects for existing callers in the release notes.

For a reproducible local evaluation, follow [the package comparison](../.agents/skills/verify-integration/SKILL.md).
The command builds committed sources in disposable checkouts and verifies the candidate archive
hash in the restore results. Qualify the actual published package separately before adopting it.
