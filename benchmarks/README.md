# Invoice throughput and allocations

On an Apple M4 Pro, a ten-line Factur-X invoice took **4.14 ms** from draft to validated hybrid PDF
after warm-up, or about **242 documents/s** on one thread. The path allocated **13.8 MB** per document.
Validation accounted for most of the work. Validating the XML alone took 97.87 ms on the first
call and 3.81 ms when reusing the validator.

## Results

Median time and managed bytes per document. The cold rows include loading the rules for the first
request. The warm rows use the same compiled rules across requests.

### First validation

| Operation | 10 lines, ms | 10 lines, bytes |
| --- | ---: | ---: |
| Validate Factur-X CII | 97.87 | 23,704,152 |
| Validate XRechnung CII | 95.19 | 20,716,952 |
| Validate XRechnung UBL | 124.88 | 35,317,432 |

### Warm operations

| Operation | 1 line, ms | Bytes | 10 lines, ms | Bytes | 100 lines, ms | Bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculate totals | 0.00044 | 1,960 | 0.00162 | 6,208 | 0.01262 | 48,688 |
| Write CII | 0.00888 | 29,632 | 0.02318 | 95,720 | 0.30543 | 726,288 |
| Write UBL | 0.00708 | 26,088 | 0.01935 | 62,216 | 0.17618 | 452,768 |
| Create hybrid PDF | 0.04498 | 148,981 | 0.08201 | 202,639 | 0.48713 | 577,269 |
| Validate Factur-X CII | 1.024 | 3,445,568 | 3.808 | 13,446,184 | 29.832 | 112,247,600 |
| Validate XRechnung CII | 1.042 | 3,593,264 | 3.250 | 11,208,376 | 33.005 | 118,976,760 |
| Validate XRechnung UBL | 1.477 | 5,256,288 | 3.864 | 14,725,880 | 26.350 | 94,926,504 |
| Validate PDF attachment | 1.099 | 3,477,231 | 4.072 | 13,499,568 | 30.843 | 112,515,416 |
| **Whole hybrid path** | 1.102 | 3,658,835 | 4.141 | 13,806,424 | 33.472 | 113,869,813 |

The whole path was timed directly. Its serial throughput was 908, 242 and 30 documents/s respectively.
The stages have independent samples, so adding their medians can give a different result.

## Reproduce the measurements

Run `just benchmark` at the repository root with .NET SDK 10, Python 3, a POSIX shell, curl and unzip.
The recipe fetches the [pinned CEN 1.3.16 archives](https://github.com/dariuszparys/raitung/blob/main/eng/fetch-cen-rules.sh) into the ignored
`.tools/` directory, builds in Release, prints the medians and writes
`artifacts/benchmarks/samples.csv`. It leaves the [recorded samples](https://github.com/dariuszparys/raitung/blob/main/benchmarks/samples.csv) untouched.
A missing or mismatched rule file, an unexpected scenario or a failed validation stops the run.

These measurements used Raitung 1.5.0 (library revision `cb90b2c1bcea`), Blattkern 0.5.1,
.NET SDK 10.0.403 and .NET 10.0.14 with workstation GC on macOS 27.2 (arm64, Apple M4 Pro,
14 logical CPUs, 48 GiB RAM). The runner uses invariant culture and the default Release JIT settings.

### Inputs

[Workload.cs](https://github.com/dariuszparys/raitung/blob/main/benchmarks/Workload.cs) starts with the repository's [synthetic invoice](https://github.com/dariuszparys/raitung/blob/main/tests/oracle/corpora/cii-generated/simple.xml).
It clears the totals, VAT breakdown and line amounts, repeats the line with IDs and quantities
from 1 through the line count, and sets a distinct invoice number per size. The sizes are examples
for comparison. Real line counts, taxes, attachments and PDF content vary by service.

| Case | Lines | Factur-X CII bytes | Hybrid PDF bytes | XRechnung CII bytes | XRechnung UBL bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Small | 1 | 5,546 | 10,792 | 5,843 | 4,110 |
| Typical | 10 | 16,251 | 21,499 | 16,548 | 9,595 |
| Long | 100 | 123,457 | 128,708 | 123,754 | 64,601 |

- The CII writer uses Factur-X EN 16931. The UBL writer uses XRechnung 3.0.2 with a synthetic
  Leitweg-ID. Both writer measurements start with calculated invoices.
- Factur-X validation selects the bundled FeRD 1.09.2 rules, so that results stay comparable. XRechnung validation uses CEN 1.3.16
  and XRechnung 2.6.0 in the indicated syntax.
- `create-pdf` embeds ready-made Factur-X XML into the [352-byte blank carrier](https://github.com/dariuszparys/raitung/blob/main/samples/Raitung.Samples.Aot/carrier.pdf)
  with the timestamp fixed at 2026-12-03 12:00 UTC. `validate-pdf` extracts and validates the attachment.
  `whole-hybrid` times `InvoiceCalculator.Calculate`, `CiiWriter.ToBytes`, `HybridPdf.Create` and
  `InvoiceValidator.ValidatePdf` together. Rendering and PDF/A conformance checks are outside the workload.

### Reading the samples

[The driver](https://github.com/dariuszparys/raitung/blob/main/eng/benchmark.py) launches a fresh process for each of seven cold samples per scenario.
The XML is ready before timing starts. Each cold interval includes constructing the validator,
loading and compiling the relevant CEN file for XRechnung, and the first `Validate` call, including
XSD and embedded rule compilation. Process startup and downloading rules are excluded.

[The warm runner](https://github.com/dariuszparys/raitung/blob/main/benchmarks/Program.cs) reuses one validator. It primes each operation for at least two seconds,
calibrates for at least 300 ms, then measures nine equal-size batches of roughly 100 ms each.
All calls are synchronous on one thread. Each CSV row records the batch size, elapsed nanoseconds
from `Stopwatch` and the change in
[`GC.GetAllocatedBytesForCurrentThread`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.getallocatedbytesforcurrentthread?view=net-10.0).
Divide each total by the batch size, then take the median of each column independently.
Docs/s is the reciprocal of warm seconds per document. It describes serial throughput on this host.
Use your own carrier, process limits and request mix before sizing a deployment. Allocation includes
short-lived objects and excludes native memory. The parallel check below measures retained managed memory separately.

## Thread safety and throughput

For a web service, load the rules once at startup and reuse the configured validator across requests.

| Type | What can run concurrently |
| --- | --- |
| `CiiWriter`, `UblWriter` | Call the static methods on the same immutable invoice. Give each write its own output stream. |
| `CiiReader`, `UblReader` | Call the static methods on the same read-only bytes. Each call creates its own reader. |
| `HybridPdf` | Call the static methods with shared read-only carrier and XML bytes. Shared options need a thread-safe `FontResolver` if supplied. Set `Timestamp` for repeatable output. |
| `InvoiceValidator` | Share one instance, including its options, for concurrent `Validate` and `ValidatePdf` calls. |
| `CenRules` | Share one loaded instance across threads and validators. Loading a new instance compiles the rules again. |
| `CiiSchemaValidator` | Call the static methods concurrently, including for the same profile. Each call keeps its own reader and findings. |

Keep streams private to a call, since even reading advances their position. Leave input buffers
unchanged while in use, including attachment and font bytes.

Run `just benchmark` for timings and allocations on your target machine. The
[parallel check](https://github.com/dariuszparys/raitung/blob/main/benchmarks/README.md#parallel-check)
runs in CI and locally with `just stress`.

## Parallel check

Run `just stress`. [The CI workflow](https://github.com/dariuszparys/raitung/blob/main/.github/workflows/ci.yml) runs the same Release executable on
Linux and Windows using the downloaded rules. The check has no timing threshold.

[Stress.cs](https://github.com/dariuszparys/raitung/blob/main/benchmarks/Stress.cs) computes serial references for one- and ten-line invoices, then starts eight
workers sharing the validator, CEN rules, compiled schemas, input models, carrier and PDF options.
Each worker alternates sizes for 32 requests per batch. Every request recalculates the invoice,
compares CII, PDF and XRechnung UBL bytes against the references, checks the extracted XML and
both reader round trips, and compares the full hybrid and UBL validation reports. Renaming one
total element in each syntax also exercises both compiled schema sets with well-formed invalid
documents. Their errors must match the serial errors, including positions and messages.

Schema errors stop validation before Schematron. Each request also validates the existing
[CII](https://github.com/dariuszparys/raitung/blob/main/tests/oracle/corpora/cii-testdata/04-wrong-totals.xml)
and [UBL](https://github.com/dariuszparys/raitung/blob/main/tests/oracle/corpora/ubl-testdata/04-wrong-totals.xml)
invoices with incorrect totals. The serial check requires both to pass XSD validation, complete
all rule sets and fail with exactly four business-rule errors (`BR-CO-10`, `BR-CO-13`, `BR-CO-15`
and `BR-CO-16`). Each parallel report must match its serial reference, including warnings,
rule IDs, locations and messages.

The same workers pause at a barrier after each batch. The first 256 requests warm the caches.
The next four batches add 1,024 requests. A mismatch or a rise of more than 1 MiB above the
post-warm-up baseline at **any** checkpoint fails the run. The fixed allowance accommodates
runtime and buffer pool variation while catching sustained retention of even one XML output
per request. [`GC.GetTotalMemory(true)`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory?view=net-10.0)
estimates live managed memory after collection. This bounded test cannot exclude smaller leaks,
native memory growth or races outside the exercised paths.

The local run passed all 1,280 comparisons per output and report on the host above.

```text
Workers: 8, documents per batch: 256
After warm-up: 31682168 live managed bytes
After 256 more documents: 31673688 live managed bytes (-8480)
After 512 more documents: 31667344 live managed bytes (-14824)
After 768 more documents: 31716872 live managed bytes (+34704)
After 1024 more documents: 31713352 live managed bytes (+31184)
```
