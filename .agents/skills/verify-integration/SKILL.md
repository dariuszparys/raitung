---
name: verify-integration
description: Evaluate a specific trusted Blattkern commit as Raitung's engine for an explicit comparison, supported failure, security fix or required feature. Exclude routine dependency checks.
---

Read both checkouts' AGENTS.md and docs/versioning.md in Raitung. From the Raitung root verify the
ordinary published version first and record the affected synthetic case. Identify both commits with
`git rev-parse HEAD`. Require the selected full Blattkern SHA to be available locally. Review changes to
the verification scripts before executing them. Use a disposable machine without credentials for untrusted code.

```sh
python3 -I -B eng/verify_integration.py "$BLATTKERN_ROOT" "$BLATTKERN_SHA"
```

Use the connected worker described in docs/engineering-workspace.md. Capture stdout, stderr and the exit
code outside the temporary checkouts. Look for validator reports under ignored artifacts/integration/.
The command tests committed product sources. It uses Raitung HEAD plus the current
qualification scripts, logging any overlay. It ignores uncommitted product edits. It builds and checks
Blattkern first, then compares a packed renderer using the published version with one using the exact candidate.
It verifies NuGet hashes, runs Release tests, trimmed AOT, packed documents and hybrids, the external gate
and the renderer in WebAssembly, which needs Node.js.
`--quick` stops after the JIT comparison and cannot establish full compatibility.

Check the logged commits, archive SHA-256, SHA-512 restore evidence, skips and all verdicts. A test failure
can be followed by successful independent checks and still fails the run. Isolate mismatches with the
existing synthetic fixtures. Report both outcomes and incomplete gates. Never change expectations, pins
or release status to make this comparison pass. A file handoff, a rebuilt tag and a signed NuGet archive
each answer different questions.

The consumers' `--blattkern` argument is for unsigned local builds. For a signed NuGet package use
the normal version range and `dotnet nuget verify --all` on the downloaded file. Match the NuGet content
hash to the restore metadata and record the full archive digest separately.
