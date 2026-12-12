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

## Reproduce an invoice or a verdict

Pin the Raitung packages you use to the same exact version. Within that version, `CiiWriter`,
`UblWriter` and `HybridPdf` produce the same bytes for the same inputs and options. For hybrid
PDFs, set `HybridPdfOptions.Timestamp` to a fixed value. It defaults to the current time.
Output bytes can change across releases, including patches.

The PDF packages pin an exact version of Blattkern, which has its own release cycle. Even a
minor or patch update of Raitung can change that pin and affect PDF output or diagnostics.
If you also reference Blattkern directly, align your reference with the version in the release notes.

For validation, keep the same scenario, rule release and any rule files you supply.
For example, [the same invoice passes Peppol 3.0.22 and fails 3.1.0](standards-compatibility.md#what-changes-with-peppol-bis-billing-310).
The [standards compatibility table](standards-compatibility.md) lists which rules each release supports.
We add upstream rules on a best-effort basis, with no fixed adoption deadline or retention period
for older rule sets.
