# Instructions for coding agents

This file tells coding agents (and people) how to work in this repository. `CLAUDE.md` imports it, so keep the
content here. [CONTRIBUTING.md](CONTRIBUTING.md) is the guide for contributors; this file adds the rules an agent
would otherwise get wrong.

## Project

Raitung is a C# library for German and EU e-invoices following EN 16931: it writes and reads CII and UBL, embeds the
XML into PDF/A-3 (ZUGFeRD / Factur-X hybrid invoices), and validates invoices with its own Schematron engine.

| Path | Contents |
| --- | --- |
| `src/Raitung` | Model, calculation, code lists, CII reader and writer, XSD validation |
| `src/Raitung.Ubl` | UBL reader and writer |
| `src/Raitung.Documents` | Open incoming XML or PDF, retain the original XML and assess conversion fidelity without a validation dependency |
| `src/Raitung.Pdf` | Hybrid PDF: turns an existing PDF into PDF/A-3b with the invoice XML, and extracts it |
| `src/Raitung.Pdf.Rendering` | A4 invoice and credit note layout, with embedded font and German or English labels |
| `src/Raitung.Schematron` | Schematron and XPath 2.0 engine |
| `src/Raitung.Validation` | Validation with the CEN, FeRD and XRechnung rules |
| `src/Raitung.Validation.Pdf` | Validation of the invoice embedded in a hybrid PDF; the only link between validation and PDF |
| `tests/Raitung*.Tests` | One test project per package |
| `tests/oracle` | Corpora and the reference validators' expected verdicts |
| `tests/reference` | Dafny model of the invoice totals, the results that the calculator is compared with, and what each check says about 14 VAT examples |
| `samples/Raitung.Samples.Aot` | Sample app published with Native AOT |
| `eng/` | Scripts for downloads, the oracle, the conformance gate and package checks |
| `spike/` | Throwaway feasibility spikes; not part of the solution, don't change them |
| `docs/decisions.md` | Design decisions with their reasons |

## Working agreements

- Start from an outcome, constraints and measurable acceptance criteria. Check local edits and nested
  instructions. Use a goal or persistent task for multi-step work where available. Delegate independent
  analysis, test investigation and review. Keep parallel writes in separate worktrees. The lead integrates,
  resolves routine failures and reruns affected checks. Escalate missing access, conflicting requirements,
  consequential design or scope changes and irreversible actions.
- Follow [the engineering guide](docs/engineering-workspace.md) for cloud setup and review. Use this
  root's [verify](.agents/skills/verify/SKILL.md), [benchmark](.agents/skills/benchmark/SKILL.md),
  [review](.agents/skills/review/SKILL.md) and [release-readiness](.agents/skills/release-readiness/SKILL.md).
  Read the file directly if the session resolves a different skill. Report the exact SHA, local changes,
  commands, results and gaps. Add a synthetic regression for observable failures. Measure before optimizing.
- The skills live in `.agents/skills/`. `.claude/skills/` holds one symbolic link per skill, so that Claude Code finds
  them too. When you add a skill, add its link.
- Preserve [original XML and financial semantics](docs/invoice-fidelity.md). No silent rounding, repair,
  normalization or loss outside the documented contract. Keep schema, rule, conversion, consistency and
  PDF/A results distinct. Verify [supported scenarios](docs/standards-compatibility.md) against the
  [pinned sources](docs/validation-rule-sources.md) before changing any claim.

## PDF engine and releases

- Raitung and Blattkern ship independently. A new Blattkern version alone is no reason to recommend an
  upgrade, change the version range, run cross-repository tests or schedule a Raitung release.
- Start with the tested version, the lowest one in `Directory.Packages.props`. Reproduce the problem with a
  synthetic input. Raitung owns invoice selection, profile and XMP decisions, layout and consistency
  verdicts. If the PDF operation itself fails, isolate it without invoice logic before attributing the defect to
  Blattkern. Keep changes in the requested repository.
- Consider a different engine version for a demonstrated impact on supported invoices, a security fix,
  a required capability or an explicit request. Explain the impact and follow the
  [upgrade checks](docs/versioning.md#pdf-engine-upgrades). Keep ordinary Raitung checks on the tested version.
- For authorized joint work read both roots' AGENTS.md files. Each governs its own tree. Verify Blattkern
  first, then use [verify-integration](.agents/skills/verify-integration/SKILL.md) from Raitung. Keep
  review, merge and release decisions separate.

## Commands

Run the recipes in `justfile`; it lists the exact commands if `just` isn't installed.

```bash
just fetch-test-inputs   # once: CEN rules, XRechnung test suite, hybrid PDF samples into .tools/ (without them some tests skip)
just build               # warnings are errors
just test
```

Run the tests of one class:

```bash
dotnet run --project tests/Raitung.Tests -- -class Raitung.Tests.ReadmeExampleTests
```

Run before you finish:

- `just build` and `just test` for every change.
- `just pack` if you changed a `.csproj`, `Directory.Build.props`, `Directory.Packages.props` or a package's files.
- `just publish-sample` if you changed code that the AOT sample uses; it fails on any trimming or AOT warning.
- `just conformance` (Docker) if you changed the hybrid PDF code.
- The verify skill in [.agents/skills/verify/SKILL.md](.agents/skills/verify/SKILL.md) before you commit a change to
  `src/`. Read that file directly if the skill named `verify` in your session belongs to another repository.

The tests use xUnit v3 on Microsoft.Testing.Platform. Don't add `Microsoft.NET.Test.Sdk` or a VSTest adapter.

## Rules

- Fix warnings; don't suppress them. The build treats warnings as errors and enforces the code style and the
  recommended analyzers. A suppression needs a reason in a comment and, if it is a design choice, an entry in
  `docs/decisions.md`.
- Output is deterministic: the same input gives the same bytes. Don't add timestamps, random IDs or
  culture-dependent formatting. Use `CultureInfo.InvariantCulture`.
- The packages are trimming- and Native AOT-compatible. Don't add reflection, `dynamic` or reflection-based
  serialization.
- Package versions live in `Directory.Packages.props` (central package management). Ask before adding a
  dependency.
- The model follows the EN 16931 semantic model, not the XML tree. Each property documents its BT or BG number.
  Use records with `init` properties, `ValueList<T>` for collections, strings with named constants for codes,
  `decimal` for amounts and `DateOnly` for dates. Nullability follows the XSD, not the business rules.
- Write code, comments, commit messages and documentation in English.
- Record a design decision with a one-line reason in `docs/decisions.md`.
- Public types and members need XML documentation comments (the build fails without them), and public API
  changes need tests.
- Links in `README.md` are absolute GitHub URLs, because the README is shipped inside the packages.

## Tests and expectations

- Don't edit the files in `tests/oracle/expected/` by hand. They record what the reference validators (Saxon in the
  KoSIT validator, and Mustang) say, and they carry a digest of their inputs. Regenerate them with
  `just fetch-oracles` and `just oracle-refresh` (Docker); if you can't run Docker, say so in the pull request.
- Don't change the corpora under `tests/oracle/corpora/` to make a test pass. After a deliberate change to a writer,
  rewrite the generated corpora with `just update-generated-corpora`, then run
  `just oracle-refresh cii-generated cii-generated-facturx-1.10 ubl-generated cii-facturx-1.10-pricing`.
- Don't edit `tests/reference/invoice-totals.txt` by hand. After a change to the Dafny model next to it, run
  `just update-totals-reference`. If the calculator differs from the model, find out which one is wrong before you
  change either.
- Don't change fixed test bytes or expected strings to make a test pass unless the change in output is intended.
  Explain the intended change in the pull request.

## Files you must not change or commit

- Third-party rules and schemas under `src/Raitung/Schemas/`, `src/Raitung.Validation/Schemas/` and
  `src/Raitung.Validation/Rules/` are kept byte for byte as published. Update them only to a new upstream version,
  and record the version in `THIRD-PARTY-NOTICES`.
- Never commit the CEN EN 16931 rules or examples (EUPL-1.2), anything under `.tools/`, or official specification
  packages (`specs/`).
- Never commit real invoices or personal data. Test documents use invented names, addresses, tax and bank
  identifiers.

## Roadmap

- Keep [ROADMAP.md](ROADMAP.md) focused on what users should be able to do and why it matters. Update it
  when priorities change, a major goal is reached or a standards transition changes the project's direction.
- Don't update the roadmap just because you open, close or reschedule an issue, merge a pull request
  or ship a release.
- Track individual tasks in GitHub issues, significant capabilities and standards transitions in milestones,
  and shipped changes in release notes. Leave standalone work in the backlog until it serves an active milestone.
- Name milestones for the outcome and describe how to tell when it is complete. Set a due date only for a
  confirmed deadline. A milestone can span releases, and a release can include work from several milestones.
  Assign package versions when preparing a release.
- In the roadmap, link to the milestones and releases pages. Omit individual issue links, version-by-version
  plans and summaries of past releases.

## Release pace

The maintainer wants version numbers to grow slowly. Follow these rules when you plan, propose or prepare a release:

- **Major:** never propose or prepare one unless the maintainer has explicitly decided on it. Add the new API next to
  the old one and mark the old one `[Obsolete]`. If a change can't be made compatibly, record it in an issue for the next
  major version and keep it off `main`.
- **Minor:** at most about once a month. A finished feature waits on `main` for the next one and is no reason to release.
- **Patch:** only for bug and security fixes, whenever they are needed. If `main` already holds unreleased features,
  branch from the latest stable tag and release only the fix.

[Versioning and support](docs/versioning.md#how-often-does-raitung-release) tells users the same.

## Issues

- Attach a working document for an issue (a gap list, a plan, research notes) as an issue artifact, not as a long
  comment. Issue artifacts are versioned Markdown documents, HTML documents or links on an issue ("Add artifact" on
  the issue page); they are not GitHub Actions artifacts.

  ```bash
  gh issue artifact create 49 'gap-list.md#XRechnung 4.0.0 preview gap list'   # file, then the artifact's name
  gh issue artifact list 49
  gh issue artifact edit 49 1 --body-file gap-list.md                          # saves a new version of artifact 1
  ```

  The command is a preview in recent `gh` versions (it is in 2.103.3); run `gh issue artifact --help` for the
  current syntax. After creating an artifact, add a short comment on the issue that links to it.

## Pull requests

- Push directly to `main` only when the maintainer asks for it, and only for changes that don't affect the build,
  the tests or the packages, such as `.gitignore`. Use a pull request for everything else.
- One topic per pull request, with tests for the change.
- Before you open a pull request that changes code in `src/`, `tests/`, `eng/`, `benchmarks/`, `samples/` or
  `.github/workflows/`, review it: commit the change, run `git fetch origin main`, then
  `/code-review medium --include-nits origin/main...HEAD` in this repository. Without the flag, broken rules from
  this file can be left out. If you don't have that command, follow the
  [review skill](.agents/skills/review/SKILL.md) on the same diff.
- Skip the review if the pull request only changes documentation, the roadmap, agent instructions, images, version
  numbers, release notes or the API baseline.
- Fix each confirmed finding and rerun the checks it affects. Review again after later commits that change
  behaviour. Under "How it was tested", say what the review found, what you fixed and why you left anything open.
  If a required review didn't run, say so. Approving and merging stay with the maintainer.
- Keep a vulnerability in a published version out of pull requests, commit messages and issues. Tell the maintainer
  privately and follow [SECURITY.md](SECURITY.md).
- Fill in the pull request template. Under AI assistance, list only the harness name and model ID, one pair
  per row. Write "None" if no AI was used.
