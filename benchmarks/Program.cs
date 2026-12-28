using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using Raitung.Calculation;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Benchmarks;

internal static class Program
{
    private static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        switch (args)
        {
            case ["cold", var scenario]:
                Cold(scenario);
                break;
            case ["warm"]:
                Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}, " +
                    $"{Environment.ProcessorCount} logical CPUs, server GC = {GCSettings.IsServerGC}");
                Warm();
                break;
            case ["stress"]:
                Stress.Run();
                break;
            default:
                throw new ArgumentException("Run just benchmark or just stress from the repository root.");
        }
    }

    // One first validation per process. Preparing XML must not touch the validator or its static caches.
    private static void Cold(string scenario)
    {
        var invoice = InvoiceCalculator.Calculate(Workload.Draft(Workload.TypicalLines));
        var xml = scenario switch
        {
            "factur-x" => CiiWriter.ToBytes(invoice),
            "xrechnung-cii" => CiiWriter.ToBytes(Workload.XRechnung(invoice)),
            "xrechnung-ubl" => UblWriter.ToBytes(Workload.XRechnung(invoice)),
            _ => throw new ArgumentException("Unknown scenario.", nameof(scenario)),
        };

        Measure($"validate-{scenario}-cold", Workload.TypicalLines, 1, () =>
        {
            var validator = scenario switch
            {
                "factur-x" => new InvoiceValidator(new InvoiceValidatorOptions { FacturXRelease = FacturXRelease.V1092 }),
                "xrechnung-cii" => Workload.WithCen("cii"),
                _ => Workload.WithCen("ubl"),
            };
            return validator.Validate(xml);
        });
    }

    private static void Warm()
    {
        var validator = Workload.WithCen();
        foreach (var lines in new[] { 1, Workload.TypicalLines, 100 })
        {
            var draft = Workload.Draft(lines);
            var (invoice, xml, pdf, report) = Workload.Hybrid(draft, validator);
            var xr = Workload.XRechnung(invoice);
            var cii = CiiWriter.ToBytes(xr);
            var ubl = UblWriter.ToBytes(xr);
            if (report.Scenario != ValidationScenarios.FacturXEn16931
                || validator.Validate(cii).Scenario != ValidationScenarios.XRechnungCii
                || validator.Validate(ubl).Scenario != ValidationScenarios.XRechnungUblInvoice)
            {
                throw new InvalidDataException("Unexpected validation scenario.");
            }

            Console.Error.WriteLine($"Lines = {lines}, Factur-X {xml.Length} bytes, PDF {pdf.Length}, XR CII {cii.Length}, XR UBL {ubl.Length}");
            Run("calculate", () => InvoiceCalculator.Calculate(draft));
            Run("write-cii", () => CiiWriter.ToBytes(invoice));
            Run("write-ubl", () => UblWriter.ToBytes(xr));
            Run("create-pdf", () => HybridPdf.Create(Workload.Carrier, xml, Workload.Options));
            Run("validate-factur-x", () => validator.Validate(xml));
            Run("validate-xrechnung-cii", () => validator.Validate(cii));
            Run("validate-xrechnung-ubl", () => validator.Validate(ubl));
            Run("validate-pdf", () => validator.ValidatePdf(pdf));
            Run("whole-hybrid", () => Workload.Hybrid(draft, validator).Report);

            void Run(string name, Func<object> operation)
            {
                // Give tiered compilation time to settle before sizing a roughly 100 ms batch.
                Prime(operation, 2000);
                var documents = Prime(operation, 300) / 3;

                for (var i = 0; i < 9; i++)
                {
                    Measure(name, lines, documents, operation);
                }
            }
        }
    }

    private static int Prime(Func<object> operation, int milliseconds)
    {
        var start = Stopwatch.GetTimestamp();
        var count = 0;
        do
        {
            Check(operation());
            count++;
        }
        while (count < 3 || Stopwatch.GetElapsedTime(start).TotalMilliseconds < milliseconds);

        return count;
    }

    private static void Measure(string name, int lines, int documents, Func<object> operation)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < documents; i++)
        {
            Check(operation());
        }

        var elapsed = Stopwatch.GetElapsedTime(start);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"{name},{lines},{documents},{elapsed.Ticks * 100},{bytes}");
    }

    private static void Check(object output)
    {
        if (output is InvoiceValidationReport { IsValid: false } report)
        {
            throw new InvalidDataException($"Invalid benchmark input: {report} {report.Findings}");
        }
    }
}
