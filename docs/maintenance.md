# Optional maintenance prompts

These are proposals. No schedule is installed. Use **one** private weekly Codex task with a
read-only triage pass, then run only the relevant prompts below. If a controlled benchmark host
is available, run that prompt there separately. Prefer the existing GitHub review integration
for PRs. Skip equivalent evidence already available at the same SHA, including Dependabot,
Blattkern's fixed reader fuzz run and its weekly historical invoice handoff.

Use a single worker per checkout and a hard timeout for each prompt. Stop on missing access or
budget exhaustion and report partial coverage. Include repository, SHA, host, command, exit status
and evidence location in the private task result. Keep sensitive reproductions private under the
owning SECURITY.md. Do not post comments, dispatch CI, change expectations, merge or publish.

## Flaky tests · weekly · 15 minutes total

> Inspect the last seven days of Actions, at most 20 runs per repository. Group failures by
> job, test and SHA. Separate setup and network outages from tests that pass and fail at the
> same revision. Select one recurring failure, replay the smallest existing command at most
> three times on a matching host and stop. Return run links, attempt counts, first differing
> assertion and any seed. If no candidate exists, report that and stop.

This distinguishes intermittent test behavior from runner problems without rerunning whole workflows.

## Synthetic parser checks · weekly · 10 minutes per repository

> If the parser changed, set `WEEK=$(date -u +%G%V)` as the decimal seed. In Blattkern use the
> Release build and the command below with a fresh ignored artifact directory. In Raitung use
> `write_all` from `eng/oracle/generators/random_cii.py` and `random_ubl.py` in separate ignored
> directories with that seed and 100 documents each. In a disposable caller following the local
> verify skill, exercise `InvoiceReader.Open`, check the original XML bytes and call
> `ReadInvoice()` on each input and one truncated copy. Bound each file to 1 MiB and the
> process to the task budget. Expected validation failures and documented refusals are ordinary
> results. Stop on the first unexpected exception, changed XML or timeout. Replay once, record the
> seed, case, input hash, documented expectation and private reproducer. Never regenerate oracle tables.

```bash
dotnet run --project tests/ReaderFuzz -c Release --no-build -- fixtures/reader \
  --seed "$WEEK" --cases 10000 --time-limit 10 --artifacts "artifacts/fuzz-$WEEK"
```

This checks new cases without repeating the fixed CI seed or using customer data.

## Performance · weekly · 45 minutes total

> Pick one changed hot path and the last accepted baseline SHA. If the baseline, a quiet matched
> worker or reference checks are unavailable, stop and say why. Use the owning benchmark skill.
> Run one baseline and candidate pair sequentially. Compare medians, allocations, output sizes,
> samples and reference results. Repeat once only for a suspected regression within budget.
> Return raw result paths, deltas and variability. Stop on a correctness difference. Never update
> the baseline automatically.

This separates repeatable regressions from hosted runner noise.

## API examples · weekly · 15 minutes total

> Select up to three changed public examples or examples of changed APIs. Reuse passing CI
> evidence for covered cases. For Raitung run the relevant ReadmeExampleTests classes. For
> uncovered samples use the owning verify skill's file-based caller in an ignored directory.
> For Blattkern also check the documented CLI or FlowReport workflow when relevant. Compare
> compilation, observed output and stated limits. Stop after three examples or the first mismatch.
> Return document links, commands, observed results and the smallest correction.

This finds examples that compile but promise the wrong behavior.

## Independent review · relevant PR heads · 20 minutes per head

> Review one new head affecting public behavior, input handling, versions or verification.
> Use the owning review skill. Reuse existing CI and Codex review evidence. If a supported
> cross-repository case is implicated, identify the affected operation and the precise artifacts
> needed. Use existing comparisons first. Leave a new full qualification for a dedicated task
> when required. Return findings and missing coverage to the private review task. Stop if the
> head changes or the diff is already independently covered.

This gives maintainers a second assessment without duplicating CI or linking release cycles.
