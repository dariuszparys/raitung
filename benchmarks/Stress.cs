using System.Text;
using Raitung.Cii;
using Raitung.Pdf;
using Raitung.Ubl;
using Raitung.Validation;

namespace Raitung.Benchmarks;

internal static class Stress
{
    private const int Workers = 8;
    private const int DocumentsPerWorker = 32;
    private const int Batches = 4;
    private const long GrowthLimit = 1024 * 1024;

    public static void Run()
    {
        var validator = Workload.WithCen();
        // Establish serial references first, so all workers use the same already compiled schema sets.
        var cases = new[] { Reference(1, validator), Reference(Workload.TypicalLines, validator) };
        var checkCiiTotals = WrongTotals(validator, "cii-testdata", ValidationScenarios.FacturXEn16931);
        var checkUblTotals = WrongTotals(validator, "ubl-testdata", ValidationScenarios.XRechnungUblInvoice);
        Console.WriteLine($"Workers: {Workers}, documents per batch: {Workers * DocumentsPerWorker}");
        // Measure with the same workers parked between batches. No request should still be in flight.
        var live = new long[Batches + 1];
        using var barrier = new Barrier(Workers, phase =>
        {
            if (phase.CurrentPhaseNumber > 0)
            {
                live[phase.CurrentPhaseNumber - 1] = GC.GetTotalMemory(forceFullCollection: true);
            }
        });
        var tasks = Enumerable.Range(0, Workers).Select(worker => Task.Factory.StartNew(() =>
        {
            try
            {
                barrier.SignalAndWait();
                for (var batch = 0; batch <= Batches; batch++)
                {
                    for (var i = 0; i < DocumentsPerWorker; i++)
                    {
                        cases[(worker + i) % cases.Length]();
                        checkCiiTotals();
                        checkUblTotals();
                    }

                    barrier.SignalAndWait();
                }
            }
            finally
            {
                // A failed assertion must not strand the other workers at the next barrier.
                barrier.RemoveParticipant();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(tasks);

        Console.WriteLine($"After warm-up: {live[0]} live managed bytes");
        for (var batch = 1; batch <= Batches; batch++)
        {
            var delta = live[batch] - live[0];
            Console.WriteLine($"After {batch * Workers * DocumentsPerWorker} more documents: {live[batch]} live managed bytes ({delta:+0;-0;0})");
        }

        if (live.Max() > live[0] + GrowthLimit)
        {
            throw new InvalidOperationException($"Retained managed memory grew by more than {GrowthLimit} bytes.");
        }
    }

    // Schema errors skip Schematron. These two fixtures must reach the rules and fail the four total checks.
    private static Action WrongTotals(InvoiceValidator validator, string corpus, ValidationScenario scenario)
    {
        var path = $"tests/oracle/corpora/{corpus}/04-wrong-totals.xml";
        var xml = File.ReadAllBytes(path);
        var expected = validator.Validate(xml);
        if (expected.Status != ValidationStatus.Invalid || expected.Scenario != scenario
            || expected.FormatFindings.Count != 0 || expected.RuleSets.Count != scenario.RuleSets.Count
            || expected.RuleSets.Any(r => r.State != RuleSetState.Completed)
            || !expected.Errors.Select(f => f.RuleId).Order(StringComparer.Ordinal)
                .SequenceEqual(["BR-CO-10", "BR-CO-13", "BR-CO-15", "BR-CO-16"]))
        {
            throw new InvalidDataException($"Unexpected serial validation of {path}: {expected} {expected.Findings}");
        }

        return () =>
        {
            var actual = validator.Validate(xml);
            if (actual != expected)
            {
                throw new InvalidOperationException($"Parallel validation of {path} differs from the serial reference: {actual} {actual.Findings}");
            }
        };
    }

    private static Action Reference(int lines, InvoiceValidator validator)
    {
        var draft = Workload.Draft(lines);
        var expected = Workload.Hybrid(draft, validator);
        var xr = Workload.XRechnung(expected.Invoice);
        var ubl = UblWriter.ToBytes(xr);
        var ublReport = validator.Validate(ubl);
        var badCii = RenameElement(expected.Xml, "ram:GrandTotalAmount");
        var badUbl = RenameElement(ubl, "cbc:PayableAmount");
        var ciiError = CiiSchemaValidator.Validate(badCii);
        var ublError = validator.Validate(badUbl);
        if (!expected.Report.IsValid || expected.Report.Scenario != ValidationScenarios.FacturXEn16931
            || !ublReport.IsValid || ublReport.Scenario != ValidationScenarios.XRechnungUblInvoice
            || ciiError.IsValid || ublError.Status != ValidationStatus.Invalid
            || ublError.Scenario != ublReport.Scenario || ublError.FormatFindings.Count == 0)
        {
            throw new InvalidDataException("Expected valid invoices and schema errors for both negative controls.");
        }

        return () =>
        {
            var actual = Workload.Hybrid(draft, validator);
            var actualXr = Workload.XRechnung(actual.Invoice);
            var actualUbl = UblWriter.ToBytes(actualXr);
            Require(actual.Invoice == expected.Invoice, "calculation");
            Require(actual.Xml.AsSpan().SequenceEqual(expected.Xml), "CII bytes");
            Require(actual.Pdf.AsSpan().SequenceEqual(expected.Pdf), "hybrid PDF bytes");
            Require(actual.Report == expected.Report, "hybrid validation report");
            Require(HybridPdf.Extract(actual.Pdf)?.Xml.Span.SequenceEqual(expected.Xml) == true, "attachment");
            Require(CiiReader.Read(actual.Xml) == expected.Invoice, "CII round trip");
            Require(actualUbl.AsSpan().SequenceEqual(ubl), "UBL bytes");
            Require(UblReader.Read(actualUbl) == xr, "UBL round trip");
            Require(validator.Validate(actualUbl) == ublReport, "UBL validation report");
            Require(CiiSchemaValidator.Validate(badCii) == ciiError, "CII schema errors");
            Require(validator.Validate(badUbl) == ublError, "UBL schema errors");
        };

        void Require(bool matches, string step)
        {
            if (!matches)
            {
                throw new InvalidOperationException($"{draft.Number}: parallel {step} differs from the serial reference.");
            }
        }
    }

    // Keep the XML well-formed and BT-24 intact so both checks reach the same XSDs as the valid invoices.
    private static byte[] RenameElement(byte[] xml, string name) =>
        Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(xml).Replace(name, name + "Unexpected", StringComparison.Ordinal));
}
