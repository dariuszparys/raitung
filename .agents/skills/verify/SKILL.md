---
name: verify
description: Verify changes from the Raitung.slnx root on its existing NuGet pins, including xUnit, script tests, warnings and affected invoice contracts.
---

Read AGENTS.md and CONTRIBUTING.md. Record HEAD and local changes. Use `just fetch-test-inputs` for a new
checkout or changed inputs. Run `just build` and `just test` even for tooling. The build enforces analyzers
and code style. Inspect skips and report missing corpora separately. For src/ changes also follow this
checkout's .claude/skills/verify/SKILL.md. Exercise a synthetic caller scenario and add regression coverage.

Use the extra commands under AGENTS.md "Commands" for package, Native AOT and hybrid changes.
Run `just publish-sample` before `just conformance` to include the sample. For either standalone
Mustang gate, first run `sh eng/oracle/fetch-oracles.sh --mustang-only`. Use the verified
`.tools/oracle/mustang/Mustang-CLI-2.26.0.jar` in `eng/.tools/`. Compare any existing copy and stop
on mismatch. Use the packed consumers
under .agents/skills/release-readiness/SKILL.md for affected paths. Report XML recovery, model fidelity,
schema and business rules, page evidence and PDF/A independently. Preserve fixed bytes and oracle files.
Do not override Blattkern in ordinary verification.
