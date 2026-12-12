"""Run from the repository root after a Release build. Each cold sample needs a fresh process."""
import csv
import statistics
import subprocess
from collections import defaultdict
from pathlib import Path


def run(*args):
    command = ["dotnet", "benchmarks/bin/Release/net10.0/Raitung.Benchmarks.dll", *args]
    output = subprocess.check_output(command, text=True)
    for name, lines, count, nanos, allocated in csv.reader(output.splitlines()):
        yield name, int(lines), int(count), int(nanos), int(allocated)


def main():
    samples = defaultdict(list)
    for _ in range(7):
        for scenario in ("factur-x", "xrechnung-cii", "xrechnung-ubl"):
            for name, lines, *sample in run("cold", scenario):
                samples[name, lines].append(sample)
    for name, lines, *sample in run("warm"):
        samples[name, lines].append(sample)

    directory = Path("artifacts/benchmarks")
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / "samples.csv"
    with path.open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output, lineterminator="\n")
        writer.writerow(["operation", "lines", "sample", "documents", "elapsed_ns", "allocated_bytes"])
        print("| Operation | Lines | ms/doc | Bytes/doc | Docs/s |")
        print("| --- | ---: | ---: | ---: | ---: |")
        for (name, lines), batch in samples.items():
            for index, sample in enumerate(batch, 1):
                writer.writerow([name, lines, index, *sample])
            ms = statistics.median(ns / count / 1e6 for count, ns, _ in batch)
            allocated = statistics.median(size / count for count, _, size in batch)
            rate = "-" if name.endswith("-cold") else f"{1000 / ms:.1f}"
            print(f"| {name} | {lines} | {ms:.5f} | {allocated:.0f} | {rate} |")
    print(f"Raw batch totals: {path}")


if __name__ == "__main__":
    main()
