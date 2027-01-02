---
name: benchmark
description: Compare Raitung cold and warm invoice processing, managed allocation and parallel stability with a specified baseline.
---

Verify correctness first. Use benchmarks/README.md. In separate clean checkouts of the baseline and
candidate, on the same quiet host, run `just stress`, then `just benchmark`, one at a time. Run the
benchmark at least twice per checkout and alternate the order: baseline, candidate, candidate, baseline.
A slow drift of the host then affects both. Record each SHA, SDK/runtime, CPU, OS, GC, rule versions and
engine version. Save artifacts/benchmarks/samples.csv from each run before repeating. The tracked
benchmarks/samples.csv records a historical environment.

Group by operation and line count. Compare median elapsed_ns/documents and allocated_bytes/documents
per batch, separating cold and warm samples. The difference between two runs of the same checkout is the
noise. Call a smaller delta inconclusive. Report deltas, noise, variability, retained memory and any failed
validations. Treat mismatched configurations or a busy host as inconclusive. Keep original XML and
financial results intact. An optimization needs equivalent reference results.
