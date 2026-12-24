---
name: benchmark
description: Compare Raitung cold and warm invoice processing, managed allocation and parallel stability with a specified baseline.
---

Verify correctness first. Use benchmarks/README.md. In separate clean checkouts of the baseline and
candidate, on the same quiet host, run `just stress`, then `just benchmark` sequentially. Record each SHA,
SDK/runtime, CPU, OS, GC, rule versions and engine pin. Save artifacts/benchmarks/samples.csv from
each run before repeating. The tracked benchmarks/samples.csv records a historical environment.

Group by operation and line count. Compare median elapsed_ns/documents and allocated_bytes/documents
per batch, separating cold and warm samples. Report deltas, variability, retained memory and any failed
validations. Treat mismatched configurations or a busy host as inconclusive. Keep original XML and
financial results intact. An optimization needs equivalent reference results.
